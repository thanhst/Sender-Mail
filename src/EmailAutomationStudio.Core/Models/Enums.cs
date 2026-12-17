namespace EmailAutomationStudio.Core.Models;

/// <summary>
/// Supported email delivery provider types. Designed for extensibility (e.g., Amazon SES, Microsoft Graph).
/// </summary>
public enum ProviderType
{
    Smtp = 0,
    GmailApi = 1,
    Mock = 2,
    AmazonSes = 3,
    MicrosoftGraph = 4
}

public enum SmtpSecurityMode
{
    SslTls = 0,
    StartTls = 1,
    None = 2
}

public enum SmtpAuthType
{
    BasicPassword = 0,
    XOAuth2 = 1,
    None = 2
}

public enum CampaignStatus
{
    Draft = 0,
    Running = 1,
    Paused = 2,
    Stopped = 3,
    Completed = 4,
    HaltedByCircuitBreaker = 5
}

public enum CampaignItemStatus
{
    Pending = 0,
    Sending = 1,
    Accepted = 2,
    Failed = 3,
    Skipped = 4,
    Cancelled = 5,
    Unknown = 6
}

public enum SendErrorCategory
{
    None = 0,
    QuotaExceeded = 1,
    AuthenticationFailure = 2,
    RateLimited = 3,
    TransientNetwork = 4,
    AmbiguousPostData = 5,
    RecipientRejected = 6,
    InvalidConfiguration = 7,
    AttachmentMissing = 8,
    Suppressed = 9,
    Cancelled = 10
}

public enum ImportFileFormat
{
    Xlsx = 0,
    Xls = 1,
    Csv = 2,
    Txt = 3
}
