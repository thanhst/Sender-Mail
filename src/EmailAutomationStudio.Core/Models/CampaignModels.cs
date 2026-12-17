namespace EmailAutomationStudio.Core.Models;

public sealed class Campaign
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = $"Campaign {DateTime.Now:yyyy-MM-dd HH:mm}";
    public string? TemplateId { get; set; }
    public string ProfileId { get; set; } = string.Empty;
    public string SenderName { get; set; } = string.Empty;
    public string SenderEmail { get; set; } = string.Empty;
    public string ReplyTo { get; set; } = string.Empty;
    public string SubjectSnapshot { get; set; } = string.Empty;
    public string BodyHtmlSnapshot { get; set; } = string.Empty;
    public string BodyTextSnapshot { get; set; } = string.Empty;
    public bool IsHtml { get; set; } = true;
    public string SignatureSnapshot { get; set; } = string.Empty;
    public List<string> GlobalAttachments { get; set; } = new();
    public Dictionary<string, string> FallbackValues { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public CampaignStatus Status { get; set; } = CampaignStatus.Draft;
    public string? StopReason { get; set; }
    public bool IsDryRun { get; set; }
    public int SendIntervalMs { get; set; } = 1500;
    public int MaxBatchLimit { get; set; } = 500;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? StartedAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class CampaignItem
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string CampaignId { get; set; } = string.Empty;
    public string RecipientId { get; set; } = string.Empty;
    public string RecipientEmail { get; set; } = string.Empty;
    public CampaignItemStatus Status { get; set; } = CampaignItemStatus.Pending;
    public int AttemptCount { get; set; }
    public string? LastSmtpCode { get; set; }
    public SendErrorCategory LastErrorCategory { get; set; } = SendErrorCategory.None;
    public string? LastErrorMessage { get; set; }
    public string? ProviderMessageId { get; set; }
    public bool IsUnknownConfirmedForRetry { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class CampaignLogEntry
{
    public long Id { get; set; }
    public string CampaignId { get; set; } = string.Empty;
    public string? RecipientId { get; set; }
    public string? RecipientEmail { get; set; }
    public string Level { get; set; } = "Information";
    public string EventType { get; set; } = string.Empty;
    public CampaignItemStatus? Status { get; set; }
    public string? SmtpCode { get; set; }
    public string Message { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record CampaignProgressSnapshot(
    string CampaignId,
    CampaignStatus CampaignStatus,
    int TotalCount,
    int PendingCount,
    int SendingCount,
    int AcceptedCount,
    int FailedCount,
    int SkippedCount,
    int CancelledCount,
    int UnknownCount,
    TimeSpan Elapsed,
    TimeSpan? EstimatedRemaining,
    string? LastEventMessage,
    string? CircuitBreakerReason);
