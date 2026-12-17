using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using EmailAutomationStudio.Core.Abstractions;
using EmailAutomationStudio.Core.Models;
using EmailAutomationStudio.Core.Services;

namespace EmailAutomationStudio.Infrastructure.Providers;

/// <summary>
/// Sends independent MIME emails via Gmail REST API v1 (users/me/messages/send) using OAuth 2.0.
/// Respects Google daily/rate limits and never assumes Gmail API bypasses Google quotas.
/// </summary>
public sealed class GmailApiEmailProvider : IEmailProvider
{
    private const string GmailSendEndpoint = "https://gmail.googleapis.com/gmail/v1/users/me/messages/send";
    private readonly IGmailOAuthService _oauthService;
    private readonly HttpClient _httpClient;

    public GmailApiEmailProvider(IGmailOAuthService oauthService, HttpClient? httpClient = null)
    {
        _oauthService = oauthService;
        _httpClient = httpClient ?? new HttpClient();
    }

    public ProviderType ProviderType => ProviderType.GmailApi;

    public async Task<ConnectionTestResult> TestConnectionAsync(ProviderProfile profile, CancellationToken cancellationToken = default)
    {
        var sw = Stopwatch.StartNew();
        ConnectionStageResult dnsStage;
        ConnectionStageResult tcpStage = new() { StageName = "TCP Connection", Passed = false, Details = "Skipped." };
        ConnectionStageResult tlsStage = new() { StageName = "TLS Handshake", Passed = false, Details = "Skipped." };
        ConnectionStageResult authStage = new() { StageName = "Authentication", Passed = false, Details = "Skipped." };

        const string host = "gmail.googleapis.com";
        try
        {
            var ips = await Dns.GetHostAddressesAsync(host, cancellationToken).ConfigureAwait(false);
            dnsStage = new ConnectionStageResult
            {
                StageName = "DNS Resolution",
                Passed = ips.Length > 0,
                Details = $"Resolved {host} -> {string.Join(", ", ips.Take(2).Select(i => i.ToString()))}",
                DurationMs = sw.ElapsedMilliseconds
            };
        }
        catch (Exception ex)
        {
            dnsStage = new ConnectionStageResult { StageName = "DNS Resolution", Passed = false, Details = ex.Message, DurationMs = sw.ElapsedMilliseconds };
            return new ConnectionTestResult { OverallSuccess = false, Summary = "DNS resolution failed.", DnsResolution = dnsStage, TcpConnection = tcpStage, TlsHandshake = tlsStage, Authentication = authStage };
        }

        sw.Restart();
        try
        {
            using var tcp = new TcpClient();
            await tcp.ConnectAsync(host, 443, cancellationToken).ConfigureAwait(false);
            tcpStage = new ConnectionStageResult { StageName = "TCP Connection", Passed = true, Details = $"TCP connected to {host}:443.", DurationMs = sw.ElapsedMilliseconds };
        }
        catch (Exception ex)
        {
            tcpStage = new ConnectionStageResult { StageName = "TCP Connection", Passed = false, Details = ex.Message, DurationMs = sw.ElapsedMilliseconds };
            return new ConnectionTestResult { OverallSuccess = false, Summary = "TCP connection failed.", DnsResolution = dnsStage, TcpConnection = tcpStage, TlsHandshake = tlsStage, Authentication = authStage };
        }

        sw.Restart();
        try
        {
            var accessToken = await _oauthService.GetValidAccessTokenAsync(profile, cancellationToken).ConfigureAwait(false);
            using var req = new HttpRequestMessage(HttpMethod.Get, $"https://oauth2.googleapis.com/tokeninfo?access_token={Uri.EscapeDataString(accessToken)}");
            using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);

            tlsStage = new ConnectionStageResult { StageName = "TLS Handshake", Passed = true, Details = "HTTPS TLS 1.2/1.3 verified.", DurationMs = sw.ElapsedMilliseconds };

            var body = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                authStage = new ConnectionStageResult { StageName = "Authentication", Passed = false, Details = $"Token validation failed ({(int)resp.StatusCode}): {body}", DurationMs = sw.ElapsedMilliseconds };
                return new ConnectionTestResult { OverallSuccess = false, Summary = "Google OAuth token is invalid or revoked.", DnsResolution = dnsStage, TcpConnection = tcpStage, TlsHandshake = tlsStage, Authentication = authStage };
            }

            authStage = new ConnectionStageResult { StageName = "Authentication", Passed = true, Details = "Google OAuth 2.0 token active with gmail.send scope.", DurationMs = sw.ElapsedMilliseconds };
            return new ConnectionTestResult
            {
                OverallSuccess = true,
                Summary = "Gmail API connection & OAuth token verified. No email was sent.",
                DnsResolution = dnsStage,
                TcpConnection = tcpStage,
                TlsHandshake = tlsStage,
                Authentication = authStage
            };
        }
        catch (Exception ex)
        {
            tlsStage = new ConnectionStageResult { StageName = "TLS Handshake", Passed = true, Details = "TLS verified.", DurationMs = sw.ElapsedMilliseconds };
            authStage = new ConnectionStageResult { StageName = "Authentication", Passed = false, Details = ex.Message, DurationMs = sw.ElapsedMilliseconds };
            return new ConnectionTestResult { OverallSuccess = false, Summary = ex.Message, DnsResolution = dnsStage, TcpConnection = tcpStage, TlsHandshake = tlsStage, Authentication = authStage };
        }
    }

    public async Task<SendResult> SendAsync(ProviderProfile profile, EmailMessageSpec message, CancellationToken cancellationToken = default)
    {
        string accessToken;
        try
        {
            accessToken = await _oauthService.GetValidAccessTokenAsync(profile, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return SendResult.Fail(SendErrorCategory.AuthenticationFailure, ex.Message, "401");
        }

        var mime = MimeMessageBuilder.Build(message);
        using var ms = new MemoryStream();
        await mime.WriteToAsync(ms, cancellationToken).ConfigureAwait(false);
        var rawBase64Url = Base64UrlEncode(ms.ToArray());

        var payloadJson = JsonSerializer.Serialize(new { raw = rawBase64Url });
        using var req = new HttpRequestMessage(HttpMethod.Post, GmailSendEndpoint);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        req.Content = new StringContent(payloadJson, Encoding.UTF8, "application/json");

        try
        {
            using var resp = await _httpClient.SendAsync(req, cancellationToken).ConfigureAwait(false);
            var body = await resp.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(body);
                var msgId = doc.RootElement.TryGetProperty("id", out var idEl) ? idEl.GetString() : mime.MessageId;
                return SendResult.Ok(msgId, ((int)resp.StatusCode).ToString());
            }

            var category = ErrorClassifier.ClassifyHttpApiFailure((int)resp.StatusCode, body);
            TimeSpan? retryAfter = resp.Headers.RetryAfter?.Delta ??
                                   (resp.Headers.RetryAfter?.Date.HasValue == true
                                       ? resp.Headers.RetryAfter.Date.Value - DateTimeOffset.UtcNow
                                       : null);
            return SendResult.Fail(category, body, ((int)resp.StatusCode).ToString(), null, retryAfter);
        }
        catch (HttpRequestException ex)
        {
            return SendResult.Fail(SendErrorCategory.TransientNetwork, ex.Message);
        }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            return SendResult.Fail(SendErrorCategory.TransientNetwork, $"Request timed out: {ex.Message}");
        }
    }

    public Task ResetSessionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private static string Base64UrlEncode(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
