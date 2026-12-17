using System.Diagnostics;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using DnsClient;
using EmailAutomationStudio.Core.Abstractions;
using EmailAutomationStudio.Core.Models;
using EmailAutomationStudio.Core.Services;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;

namespace EmailAutomationStudio.Infrastructure.Providers;

/// <summary>
/// MailKit-based SMTP email provider with 4-stage connection diagnostics,
/// strict TLS certificate validation, connection reuse, and post-DATA disconnect detection.
/// </summary>
public sealed class SmtpEmailProvider : IEmailProvider
{
    private readonly ISecretStore _secretStore;
    private readonly ILogger<SmtpEmailProvider> _logger;
    private readonly SemaphoreSlim _sendLock = new(1, 1);

    private SmtpClient? _client;
    private string? _connectedProfileKey;

    public SmtpEmailProvider(ISecretStore secretStore, ILogger<SmtpEmailProvider> logger)
    {
        _secretStore = secretStore;
        _logger = logger;
    }

    public ProviderType ProviderType => ProviderType.Smtp;

    public async Task<ConnectionTestResult> TestConnectionAsync(ProviderProfile profile, CancellationToken cancellationToken = default)
    {
        ConnectionStageResult dnsStage;
        ConnectionStageResult tcpStage = new() { StageName = "TCP Connection", Passed = false, Details = "Skipped due to DNS failure." };
        ConnectionStageResult tlsStage = new() { StageName = "TLS Handshake", Passed = false, Details = "Skipped." };
        ConnectionStageResult authStage = new() { StageName = "Authentication", Passed = false, Details = "Skipped." };

        var sw = Stopwatch.StartNew();
        IPAddress[] addresses = Array.Empty<IPAddress>();

        // Stage 1: DNS Resolution
        try
        {
            var lookup = new LookupClient();
            var dnsResult = await lookup.QueryAsync(profile.Host, QueryType.A, cancellationToken: cancellationToken).ConfigureAwait(false);
            addresses = dnsResult.Answers.ARecords().Select(a => a.Address).ToArray();
            if (addresses.Length == 0)
            {
                addresses = await Dns.GetHostAddressesAsync(profile.Host, cancellationToken).ConfigureAwait(false);
            }

            dnsStage = new ConnectionStageResult
            {
                StageName = "DNS Resolution",
                Passed = addresses.Length > 0,
                Details = addresses.Length > 0
                    ? $"Resolved {profile.Host} -> {string.Join(", ", addresses.Take(3).Select(a => a.ToString()))}"
                    : $"No IP records found for {profile.Host}.",
                DurationMs = sw.ElapsedMilliseconds
            };
        }
        catch (Exception ex)
        {
            dnsStage = new ConnectionStageResult
            {
                StageName = "DNS Resolution",
                Passed = false,
                Details = $"DNS lookup failed: {ex.Message}",
                DurationMs = sw.ElapsedMilliseconds
            };
            return new ConnectionTestResult
            {
                OverallSuccess = false,
                Summary = "DNS resolution failed.",
                DnsResolution = dnsStage,
                TcpConnection = tcpStage,
                TlsHandshake = tlsStage,
                Authentication = authStage
            };
        }

        // Stage 2: TCP Connection
        sw.Restart();
        try
        {
            using var tcp = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(Math.Clamp(profile.TimeoutSeconds, 5, 120)));
            await tcp.ConnectAsync(profile.Host, profile.Port, timeoutCts.Token).ConfigureAwait(false);
            tcpStage = new ConnectionStageResult
            {
                StageName = "TCP Connection",
                Passed = tcp.Connected,
                Details = $"TCP connected to {profile.Host}:{profile.Port}.",
                DurationMs = sw.ElapsedMilliseconds
            };
        }
        catch (Exception ex)
        {
            tcpStage = new ConnectionStageResult
            {
                StageName = "TCP Connection",
                Passed = false,
                Details = $"TCP connection to {profile.Host}:{profile.Port} failed: {ex.Message}",
                DurationMs = sw.ElapsedMilliseconds
            };
            return new ConnectionTestResult
            {
                OverallSuccess = false,
                Summary = "TCP connection failed.",
                DnsResolution = dnsStage,
                TcpConnection = tcpStage,
                TlsHandshake = tlsStage,
                Authentication = authStage
            };
        }

        // Stage 3 & 4: TLS Handshake + Authentication via MailKit (never sends an email!)
        using var testClient = new SmtpClient
        {
            Timeout = Math.Clamp(profile.TimeoutSeconds, 5, 120) * 1000,
            CheckCertificateRevocation = true
        };

        sw.Restart();
        try
        {
            await testClient.ConnectAsync(profile.Host, profile.Port, MapSecureSocketOptions(profile.SecurityMode), cancellationToken).ConfigureAwait(false);
            tlsStage = new ConnectionStageResult
            {
                StageName = "TLS Handshake",
                Passed = profile.SecurityMode == SmtpSecurityMode.None || testClient.IsSecure,
                Details = profile.SecurityMode == SmtpSecurityMode.None
                    ? "Plain connection configured (TLS disabled)."
                    : $"TLS handshake succeeded ({testClient.SslProtocol}, cipher {testClient.SslCipherAlgorithm}).",
                DurationMs = sw.ElapsedMilliseconds
            };
        }
        catch (Exception ex)
        {
            tlsStage = new ConnectionStageResult
            {
                StageName = "TLS Handshake",
                Passed = false,
                Details = $"TLS negotiation failed: {ex.Message}",
                DurationMs = sw.ElapsedMilliseconds
            };
            return new ConnectionTestResult
            {
                OverallSuccess = false,
                Summary = "TLS handshake failed.",
                DnsResolution = dnsStage,
                TcpConnection = tcpStage,
                TlsHandshake = tlsStage,
                Authentication = authStage
            };
        }

        sw.Restart();
        try
        {
            if (profile.AuthType != SmtpAuthType.None)
            {
                var secret = UnprotectSecret(profile.EncryptedSecret);
                var username = string.IsNullOrWhiteSpace(profile.Username) ? profile.EmailAddress : profile.Username;
                if (profile.AuthType == SmtpAuthType.XOAuth2)
                {
                    await testClient.AuthenticateAsync(new SaslMechanismOAuth2(username, secret), cancellationToken).ConfigureAwait(false);
                }
                else
                {
                    await testClient.AuthenticateAsync(username, secret, cancellationToken).ConfigureAwait(false);
                }

                authStage = new ConnectionStageResult
                {
                    StageName = "Authentication",
                    Passed = true,
                    Details = $"Authenticated as {username} ({profile.AuthType}).",
                    DurationMs = sw.ElapsedMilliseconds
                };
            }
            else
            {
                authStage = new ConnectionStageResult
                {
                    StageName = "Authentication",
                    Passed = true,
                    Details = "No authentication configured.",
                    DurationMs = sw.ElapsedMilliseconds
                };
            }

            await testClient.DisconnectAsync(true, cancellationToken).ConfigureAwait(false);
            return new ConnectionTestResult
            {
                OverallSuccess = true,
                Summary = "All 4 stages passed (DNS, TCP, TLS, Authentication). No email was sent.",
                DnsResolution = dnsStage,
                TcpConnection = tcpStage,
                TlsHandshake = tlsStage,
                Authentication = authStage
            };
        }
        catch (Exception ex)
        {
            authStage = new ConnectionStageResult
            {
                StageName = "Authentication",
                Passed = false,
                Details = $"Authentication failed: {ex.Message}",
                DurationMs = sw.ElapsedMilliseconds
            };
            return new ConnectionTestResult
            {
                OverallSuccess = false,
                Summary = "SMTP authentication failed.",
                DnsResolution = dnsStage,
                TcpConnection = tcpStage,
                TlsHandshake = tlsStage,
                Authentication = authStage
            };
        }
    }

    public async Task<SendResult> SendAsync(ProviderProfile profile, EmailMessageSpec message, CancellationToken cancellationToken = default)
    {
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        var dataTransferStarted = false;

        try
        {
            var client = await EnsureConnectedClientAsync(profile, cancellationToken).ConfigureAwait(false);
            var mime = MimeMessageBuilder.Build(message);

            using var progressTracker = new DataStageProgress(() => dataTransferStarted = true);
            var serverResponse = await client.SendAsync(mime, cancellationToken, progressTracker).ConfigureAwait(false);

            if (!profile.ReuseConnection)
            {
                await ResetClientUnsafeAsync(cancellationToken).ConfigureAwait(false);
            }

            return SendResult.Ok(mime.MessageId, "250");
        }
        catch (SmtpCommandException ex)
        {
            var code = ((int)ex.StatusCode).ToString();
            var enhanced = ex.Message;
            var category = ErrorClassifier.ClassifySmtpFailure((int)ex.StatusCode, null, ex.Message, disconnectedAfterData: false);

            if (category is SendErrorCategory.QuotaExceeded or SendErrorCategory.AuthenticationFailure)
            {
                await ResetClientUnsafeAsync(CancellationToken.None).ConfigureAwait(false);
            }

            return SendResult.Fail(category, ex.Message, code, enhanced, ErrorClassifier.ExtractRetryAfter(ex.Message));
        }
        catch (SmtpProtocolException ex)
        {
            await ResetClientUnsafeAsync(CancellationToken.None).ConfigureAwait(false);
            if (dataTransferStarted)
            {
                return SendResult.Ambiguous($"SMTP protocol interrupted after DATA transfer began: {ex.Message}");
            }

            return SendResult.Fail(SendErrorCategory.TransientNetwork, ex.Message);
        }
        catch (IOException ex)
        {
            await ResetClientUnsafeAsync(CancellationToken.None).ConfigureAwait(false);
            if (dataTransferStarted)
            {
                return SendResult.Ambiguous($"Network connection dropped after DATA transfer began: {ex.Message}");
            }

            return SendResult.Fail(SendErrorCategory.TransientNetwork, ex.Message);
        }
        catch (SocketException ex)
        {
            await ResetClientUnsafeAsync(CancellationToken.None).ConfigureAwait(false);
            return dataTransferStarted
                ? SendResult.Ambiguous($"Socket error after DATA transfer began: {ex.Message}")
                : SendResult.Fail(SendErrorCategory.TransientNetwork, ex.Message);
        }
        catch (MailKit.Security.AuthenticationException ex)
        {
            await ResetClientUnsafeAsync(CancellationToken.None).ConfigureAwait(false);
            return SendResult.Fail(SendErrorCategory.AuthenticationFailure, ex.Message, "535");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unexpected SMTP send failure for {Email}", message.RecipientEmail);
            await ResetClientUnsafeAsync(CancellationToken.None).ConfigureAwait(false);
            return SendResult.Fail(SendErrorCategory.TransientNetwork, ex.Message);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async Task ResetSessionAsync(CancellationToken cancellationToken = default)
    {
        await _sendLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await ResetClientUnsafeAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sendLock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await ResetSessionAsync().ConfigureAwait(false);
        _sendLock.Dispose();
    }

    private async Task<SmtpClient> EnsureConnectedClientAsync(ProviderProfile profile, CancellationToken cancellationToken)
    {
        var key = $"{profile.Id}:{profile.Host}:{profile.Port}:{profile.Username}:{(int)profile.SecurityMode}";
        if (_client is { IsConnected: true } &&
            (profile.AuthType == SmtpAuthType.None || _client.IsAuthenticated) &&
            string.Equals(_connectedProfileKey, key, StringComparison.Ordinal))
        {
            return _client;
        }

        await ResetClientUnsafeAsync(cancellationToken).ConfigureAwait(false);

        var client = new SmtpClient
        {
            Timeout = Math.Clamp(profile.TimeoutSeconds, 5, 120) * 1000,
            CheckCertificateRevocation = true
        };

        await client.ConnectAsync(profile.Host, profile.Port, MapSecureSocketOptions(profile.SecurityMode), cancellationToken).ConfigureAwait(false);

        if (profile.AuthType != SmtpAuthType.None)
        {
            var secret = UnprotectSecret(profile.EncryptedSecret);
            var username = string.IsNullOrWhiteSpace(profile.Username) ? profile.EmailAddress : profile.Username;
            if (profile.AuthType == SmtpAuthType.XOAuth2)
            {
                await client.AuthenticateAsync(new SaslMechanismOAuth2(username, secret), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await client.AuthenticateAsync(username, secret, cancellationToken).ConfigureAwait(false);
            }
        }

        _client = client;
        _connectedProfileKey = key;
        return client;
    }

    private async Task ResetClientUnsafeAsync(CancellationToken cancellationToken)
    {
        if (_client is null)
        {
            return;
        }

        try
        {
            if (_client.IsConnected)
            {
                await _client.DisconnectAsync(true, cancellationToken).ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignore cleanup errors on dead sockets
        }
        finally
        {
            _client.Dispose();
            _client = null;
            _connectedProfileKey = null;
        }
    }

    private string UnprotectSecret(string encrypted) =>
        string.IsNullOrEmpty(encrypted)
            ? string.Empty
            : _secretStore.IsProtectedPayload(encrypted)
                ? _secretStore.Unprotect(encrypted)
                : encrypted;

    private static SecureSocketOptions MapSecureSocketOptions(SmtpSecurityMode mode) => mode switch
    {
        SmtpSecurityMode.SslTls => SecureSocketOptions.SslOnConnect,
        SmtpSecurityMode.StartTls => SecureSocketOptions.StartTls,
        _ => SecureSocketOptions.None
    };

    private sealed class DataStageProgress : ITransferProgress, IDisposable
    {
        private readonly Action _onTransferStarted;
        private bool _notified;

        public DataStageProgress(Action onTransferStarted) => _onTransferStarted = onTransferStarted;

        public void Report(long bytesTransferred, long totalSize)
        {
            if (!_notified && bytesTransferred > 0)
            {
                _notified = true;
                _onTransferStarted();
            }
        }

        public void Report(long bytesTransferred)
        {
            if (!_notified && bytesTransferred > 0)
            {
                _notified = true;
                _onTransferStarted();
            }
        }

        public void Dispose() { }
    }
}
