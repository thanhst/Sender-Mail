namespace EmailAutomationStudio.Core.Models;

/// <summary>
/// Represents a single personalized MIME email for one recipient (never BCC bulk).
/// </summary>
public sealed class EmailMessageSpec
{
    public string CampaignId { get; set; } = string.Empty;
    public string RecipientId { get; set; } = string.Empty;
    public string SenderName { get; set; } = string.Empty;
    public string SenderEmail { get; set; } = string.Empty;
    public string? ReplyTo { get; set; }
    public string RecipientEmail { get; set; } = string.Empty;
    public string? RecipientName { get; set; }
    public string Subject { get; set; } = string.Empty;
    public string BodyHtml { get; set; } = string.Empty;
    public string BodyText { get; set; } = string.Empty;
    public bool IsHtml { get; set; } = true;
    public IReadOnlyList<string> AttachmentPaths { get; set; } = Array.Empty<string>();
}

public sealed class SendResult
{
    public bool Accepted { get; init; }
    public bool IsAmbiguousOutcome { get; init; }
    public bool IsDryRun { get; init; }
    public string? ProviderMessageId { get; init; }
    public string? SmtpResponseCode { get; init; }
    public string? EnhancedStatusCode { get; init; }
    public SendErrorCategory ErrorCategory { get; init; } = SendErrorCategory.None;
    public string? ErrorMessage { get; init; }
    public TimeSpan? RetryAfter { get; init; }

    public static SendResult Ok(string? messageId = null, string? smtpCode = "250", bool isDryRun = false) => new()
    {
        Accepted = true,
        IsDryRun = isDryRun,
        ProviderMessageId = messageId ?? Guid.NewGuid().ToString("N"),
        SmtpResponseCode = smtpCode,
        ErrorCategory = SendErrorCategory.None
    };

    public static SendResult Ambiguous(string message, string? smtpCode = null) => new()
    {
        Accepted = false,
        IsAmbiguousOutcome = true,
        SmtpResponseCode = smtpCode,
        ErrorCategory = SendErrorCategory.AmbiguousPostData,
        ErrorMessage = message
    };

    public static SendResult Fail(
        SendErrorCategory category,
        string message,
        string? smtpCode = null,
        string? enhancedCode = null,
        TimeSpan? retryAfter = null) => new()
    {
        Accepted = false,
        ErrorCategory = category,
        ErrorMessage = message,
        SmtpResponseCode = smtpCode,
        EnhancedStatusCode = enhancedCode,
        RetryAfter = retryAfter
    };
}

public sealed class ConnectionStageResult
{
    public string StageName { get; init; } = string.Empty;
    public bool Passed { get; init; }
    public string Details { get; init; } = string.Empty;
    public long DurationMs { get; init; }
}

public sealed class ConnectionTestResult
{
    public bool OverallSuccess { get; init; }
    public string Summary { get; init; } = string.Empty;
    public ConnectionStageResult DnsResolution { get; init; } = new() { StageName = "DNS Resolution" };
    public ConnectionStageResult TcpConnection { get; init; } = new() { StageName = "TCP Connection" };
    public ConnectionStageResult TlsHandshake { get; init; } = new() { StageName = "TLS Handshake" };
    public ConnectionStageResult Authentication { get; init; } = new() { StageName = "Authentication" };
}

public sealed class AttachmentInspectionResult
{
    public bool AllExist { get; init; }
    public long TotalBytes { get; init; }
    public bool ExceedsProviderLimit { get; init; }
    public long ProviderLimitBytes { get; init; }
    public IReadOnlyList<AttachmentFileInfo> Files { get; init; } = Array.Empty<AttachmentFileInfo>();
    public IReadOnlyList<string> MissingPaths { get; init; } = Array.Empty<string>();
}

public sealed class AttachmentFileInfo
{
    public string Path { get; init; } = string.Empty;
    public string FileName { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public bool Exists { get; init; }
    public bool IsGlobal { get; init; }
}
