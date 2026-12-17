using System.Text.Json;
using EmailAutomationStudio.Core.Abstractions;
using EmailAutomationStudio.Core.Models;
using Google.Apis.Auth.OAuth2;
using Google.Apis.Auth.OAuth2.Flows;
using Google.Apis.Auth.OAuth2.Responses;
using Google.Apis.Util.Store;

namespace EmailAutomationStudio.Infrastructure.Providers;

public sealed class GmailOAuthPayload
{
    public string ClientId { get; set; } = string.Empty;
    public string ClientSecret { get; set; } = string.Empty;
    public string? AccessToken { get; set; }
    public string? RefreshToken { get; set; }
    public DateTimeOffset? IssuedUtc { get; set; }
    public long? ExpiresInSeconds { get; set; }
}

/// <summary>
/// Manages Google Desktop OAuth 2.0 flow with minimal gmail.send scope and DPAPI token storage.
/// </summary>
public sealed class GmailOAuthService : IGmailOAuthService
{
    public const string GmailSendScope = "https://www.googleapis.com/auth/gmail.send";

    private readonly ISecretStore _secretStore;
    private readonly IProfileRepository _profileRepository;
    private readonly HttpClient _httpClient;

    public GmailOAuthService(ISecretStore secretStore, IProfileRepository profileRepository, HttpClient? httpClient = null)
    {
        _secretStore = secretStore;
        _profileRepository = profileRepository;
        _httpClient = httpClient ?? new HttpClient();
    }

    public async Task<ProviderProfile> SignInAsync(ProviderProfile profile, string clientId, string clientSecret, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(clientId) || string.IsNullOrWhiteSpace(clientSecret))
        {
            throw new ArgumentException("Google OAuth Client ID and Client Secret are required.");
        }

        var secrets = new ClientSecrets
        {
            ClientId = clientId.Trim(),
            ClientSecret = clientSecret.Trim()
        };

        var memoryStore = new InMemoryDpapiDataStore();
        var credential = await GoogleWebAuthorizationBroker.AuthorizeAsync(
            secrets,
            new[] { GmailSendScope },
            string.IsNullOrWhiteSpace(profile.EmailAddress) ? "user" : profile.EmailAddress,
            cancellationToken,
            memoryStore).ConfigureAwait(false);

        var payload = new GmailOAuthPayload
        {
            ClientId = secrets.ClientId,
            ClientSecret = secrets.ClientSecret,
            AccessToken = credential.Token.AccessToken,
            RefreshToken = credential.Token.RefreshToken,
            IssuedUtc = credential.Token.IssuedUtc,
            ExpiresInSeconds = credential.Token.ExpiresInSeconds
        };

        profile.ProviderType = ProviderType.GmailApi;
        profile.AuthType = SmtpAuthType.XOAuth2;
        profile.EncryptedSecret = _secretStore.Protect(JsonSerializer.Serialize(payload));
        await _profileRepository.UpsertAsync(profile, cancellationToken).ConfigureAwait(false);
        return profile;
    }

    public async Task RevokeAndSignOutAsync(ProviderProfile profile, CancellationToken cancellationToken = default)
    {
        var payload = ReadPayload(profile);
        var tokenToRevoke = payload?.RefreshToken ?? payload?.AccessToken;

        if (!string.IsNullOrWhiteSpace(tokenToRevoke))
        {
            try
            {
                using var content = new FormUrlEncodedContent(new Dictionary<string, string>
                {
                    ["token"] = tokenToRevoke
                });
                await _httpClient.PostAsync("https://oauth2.googleapis.com/revoke", content, cancellationToken).ConfigureAwait(false);
            }
            catch
            {
                // Still clear local encrypted credentials even if offline during sign-out
            }
        }

        if (payload is not null)
        {
            payload.AccessToken = null;
            payload.RefreshToken = null;
            profile.EncryptedSecret = _secretStore.Protect(JsonSerializer.Serialize(payload));
        }
        else
        {
            profile.EncryptedSecret = string.Empty;
        }

        await _profileRepository.UpsertAsync(profile, cancellationToken).ConfigureAwait(false);
    }

    public async Task<string> GetValidAccessTokenAsync(ProviderProfile profile, CancellationToken cancellationToken = default)
    {
        var payload = ReadPayload(profile)
            ?? throw new InvalidOperationException("Gmail OAuth credentials are not configured. Please sign in with Google first.");

        if (string.IsNullOrWhiteSpace(payload.AccessToken) && string.IsNullOrWhiteSpace(payload.RefreshToken))
        {
            throw new InvalidOperationException("No Gmail OAuth token found. Please sign in with Google.");
        }

        var issuedAt = payload.IssuedUtc ?? DateTimeOffset.UtcNow.AddHours(-2);
        var expiresIn = payload.ExpiresInSeconds ?? 3600;
        var isValid = !string.IsNullOrWhiteSpace(payload.AccessToken) &&
                      DateTimeOffset.UtcNow < issuedAt.AddSeconds(Math.Max(0, expiresIn - 60));

        if (isValid)
        {
            return payload.AccessToken!;
        }

        if (string.IsNullOrWhiteSpace(payload.RefreshToken))
        {
            throw new InvalidOperationException("Gmail OAuth access token expired and no refresh token is available. Please sign in again.");
        }

        using var flow = new GoogleAuthorizationCodeFlow(new GoogleAuthorizationCodeFlow.Initializer
        {
            ClientSecrets = new ClientSecrets
            {
                ClientId = payload.ClientId,
                ClientSecret = payload.ClientSecret
            },
            Scopes = new[] { GmailSendScope }
        });

        var refreshed = await flow.RefreshTokenAsync(
            string.IsNullOrWhiteSpace(profile.EmailAddress) ? "user" : profile.EmailAddress,
            payload.RefreshToken,
            cancellationToken).ConfigureAwait(false);

        payload.AccessToken = refreshed.AccessToken;
        if (!string.IsNullOrWhiteSpace(refreshed.RefreshToken))
        {
            payload.RefreshToken = refreshed.RefreshToken;
        }
        payload.IssuedUtc = refreshed.IssuedUtc;
        payload.ExpiresInSeconds = refreshed.ExpiresInSeconds;

        profile.EncryptedSecret = _secretStore.Protect(JsonSerializer.Serialize(payload));
        await _profileRepository.UpsertAsync(profile, cancellationToken).ConfigureAwait(false);
        return refreshed.AccessToken;
    }

    public GmailOAuthPayload? ReadPayload(ProviderProfile profile)
    {
        if (string.IsNullOrWhiteSpace(profile.EncryptedSecret))
        {
            return null;
        }

        var raw = _secretStore.IsProtectedPayload(profile.EncryptedSecret)
            ? _secretStore.Unprotect(profile.EncryptedSecret)
            : profile.EncryptedSecret;

        return JsonSerializer.Deserialize<GmailOAuthPayload>(raw);
    }

    private sealed class InMemoryDpapiDataStore : IDataStore
    {
        private readonly Dictionary<string, object> _items = new();

        public Task ClearAsync()
        {
            _items.Clear();
            return Task.CompletedTask;
        }

        public Task DeleteAsync<T>(string key)
        {
            _items.Remove(key);
            return Task.CompletedTask;
        }

        public Task<T> GetAsync<T>(string key)
        {
            if (_items.TryGetValue(key, out var val) && val is T typed)
            {
                return Task.FromResult(typed);
            }
            return Task.FromResult(default(T)!);
        }

        public Task StoreAsync<T>(string key, T value)
        {
            _items[key] = value!;
            return Task.CompletedTask;
        }
    }
}
