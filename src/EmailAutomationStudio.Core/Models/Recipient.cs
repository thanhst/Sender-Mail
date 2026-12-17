namespace EmailAutomationStudio.Core.Models;

/// <summary>
/// Represents a single customer recipient record with source traceability and optional per-recipient overrides.
/// </summary>
public sealed class Recipient
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string EmailAddress { get; set; } = string.Empty;
    public string NormalizedEmail { get; set; } = string.Empty;
    public string? CustomerName { get; set; }
    public string? CompanyName { get; set; }
    public string? Department { get; set; }
    public string? Position { get; set; }
    public string? PhoneNumber { get; set; }
    public string? Country { get; set; }
    public string? GroupName { get; set; }
    public string? Notes { get; set; }
    public Dictionary<string, string> CustomFields { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string? OverrideSubject { get; set; }
    public string? OverrideBody { get; set; }
    public List<string> AttachmentPaths { get; set; } = new();
    public string? SourceWorksheet { get; set; }
    public int? SourceRow { get; set; }
    public string? SourceColumn { get; set; }
    public bool IsSuppressed { get; set; }
    public CampaignItemStatus? LastSendStatus { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public string Domain
    {
        get
        {
            var at = EmailAddress.IndexOf('@');
            return at > 0 && at < EmailAddress.Length - 1
                ? EmailAddress[(at + 1)..].Trim().ToLowerInvariant()
                : string.Empty;
        }
    }

    public Recipient Clone() => new()
    {
        Id = Id,
        EmailAddress = EmailAddress,
        NormalizedEmail = NormalizedEmail,
        CustomerName = CustomerName,
        CompanyName = CompanyName,
        Department = Department,
        Position = Position,
        PhoneNumber = PhoneNumber,
        Country = Country,
        GroupName = GroupName,
        Notes = Notes,
        CustomFields = new Dictionary<string, string>(CustomFields, StringComparer.OrdinalIgnoreCase),
        OverrideSubject = OverrideSubject,
        OverrideBody = OverrideBody,
        AttachmentPaths = new List<string>(AttachmentPaths),
        SourceWorksheet = SourceWorksheet,
        SourceRow = SourceRow,
        SourceColumn = SourceColumn,
        IsSuppressed = IsSuppressed,
        LastSendStatus = LastSendStatus,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt
    };
}
