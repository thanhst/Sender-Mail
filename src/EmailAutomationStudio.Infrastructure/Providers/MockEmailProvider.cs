using System.Collections.Concurrent;
using EmailAutomationStudio.Core.Abstractions;
using EmailAutomationStudio.Core.Models;

namespace EmailAutomationStudio.Infrastructure.Providers;

/// <summary>
/// Safe mock email provider for automated tests and local verification. Never transmits to the Internet.
/// </summary>
public sealed class MockEmailProvider : IEmailProvider
{
    private readonly ConcurrentQueue<EmailMessageSpec> _sentMessages = new();
    private int _callCounter;

    public ProviderType ProviderType => ProviderType.Mock;

    public IReadOnlyCollection<EmailMessageSpec> SentMessages => _sentMessages.ToArray();

    /// <summary>
    /// Optional delegate to inject deterministic failures (quota, auth, post-DATA disconnect, transient) in tests.
    /// </summary>
    public Func<EmailMessageSpec, int, Task<SendResult>>? CustomSendHandler { get; set; }

    public int SimulatedDelayMs { get; set; }

    public Task<ConnectionTestResult> TestConnectionAsync(ProviderProfile profile, CancellationToken cancellationToken = default)
    {
        return Task.FromResult(new ConnectionTestResult
        {
            OverallSuccess = true,
            Summary = "Mock provider ready (no network email transmitted).",
            DnsResolution = new ConnectionStageResult { StageName = "DNS Resolution", Passed = true, Details = $"Mock host '{profile.Host}' resolved locally.", DurationMs = 1 },
            TcpConnection = new ConnectionStageResult { StageName = "TCP Connection", Passed = true, Details = "Simulated TCP loopback ready.", DurationMs = 1 },
            TlsHandshake = new ConnectionStageResult { StageName = "TLS Handshake", Passed = true, Details = "Simulated TLS verified.", DurationMs = 1 },
            Authentication = new ConnectionStageResult { StageName = "Authentication", Passed = true, Details = "Mock credentials accepted.", DurationMs = 1 }
        });
    }

    public async Task<SendResult> SendAsync(ProviderProfile profile, EmailMessageSpec message, CancellationToken cancellationToken = default)
    {
        if (SimulatedDelayMs > 0)
        {
            await Task.Delay(SimulatedDelayMs, cancellationToken).ConfigureAwait(false);
        }

        var attempt = Interlocked.Increment(ref _callCounter);
        if (CustomSendHandler is not null)
        {
            var custom = await CustomSendHandler(message, attempt).ConfigureAwait(false);
            if (custom.Accepted)
            {
                _sentMessages.Enqueue(message);
            }
            return custom;
        }

        _sentMessages.Enqueue(message);
        return SendResult.Ok($"mock-{attempt}-{Guid.NewGuid():N}", "250");
    }

    public Task ResetSessionAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
