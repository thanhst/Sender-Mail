namespace EmailAutomationStudio.Core.Models;

public enum RecipientFieldTarget
{
    Ignore = 0,
    EmailAddress = 1,
    CustomerName = 2,
    CompanyName = 3,
    Department = 4,
    Position = 5,
    PhoneNumber = 6,
    Country = 7,
    GroupName = 8,
    Notes = 9,
    AttachmentPath = 10,
    CustomField = 11
}

public sealed class ColumnMappingRule
{
    public int ColumnIndex { get; set; }
    public string ColumnHeader { get; set; } = string.Empty;
    public RecipientFieldTarget TargetField { get; set; } = RecipientFieldTarget.Ignore;
    public string? CustomFieldName { get; set; }
}

public sealed class ImportSheetData
{
    public string SheetName { get; set; } = "Sheet1";
    public IReadOnlyList<string> Headers { get; set; } = Array.Empty<string>();
    public IReadOnlyList<IReadOnlyList<string>> Rows { get; set; } = Array.Empty<IReadOnlyList<string>>();
    public bool HasHeaderRow { get; set; }
}

public sealed class ImportOptions
{
    public string? SelectedWorksheet { get; set; }
    public bool ScanAllWorksheets { get; set; } = true;
    public bool HasHeaderRow { get; set; } = true;
    public IReadOnlyList<ColumnMappingRule> ColumnMappings { get; set; } = Array.Empty<ColumnMappingRule>();
}

public sealed class ImportPreviewRow
{
    public Recipient? Recipient { get; init; }
    public string RawEmail { get; init; } = string.Empty;
    public string SourceWorksheet { get; init; } = string.Empty;
    public int SourceRow { get; init; }
    public string SourceColumn { get; init; } = string.Empty;
    public string Status { get; init; } = "Valid"; // Valid | Duplicate | Invalid | Suppressed
    public string? Reason { get; init; }
}

public sealed class ImportPreviewResult
{
    public ImportFileFormat Format { get; init; }
    public IReadOnlyList<string> AvailableWorksheets { get; init; } = Array.Empty<string>();
    public IReadOnlyList<ColumnMappingRule> SuggestedMappings { get; init; } = Array.Empty<ColumnMappingRule>();
    public IReadOnlyList<Recipient> ValidRecipients { get; init; } = Array.Empty<Recipient>();
    public IReadOnlyList<ImportPreviewRow> PreviewRows { get; init; } = Array.Empty<ImportPreviewRow>();
    public int TotalDetectedEmails { get; init; }
    public int ValidCount { get; init; }
    public int DuplicateCount { get; init; }
    public int InvalidCount { get; init; }
    public int SuppressedCount { get; init; }
}
