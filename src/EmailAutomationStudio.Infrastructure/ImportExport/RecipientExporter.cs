using System.Text;
using EmailAutomationStudio.Core.Abstractions;
using EmailAutomationStudio.Core.Models;

namespace EmailAutomationStudio.Infrastructure.ImportExport;

public sealed class RecipientExporter : IRecipientExporter
{
    private static readonly string[] RecipientHeaders =
    [
        "EmailAddress", "CustomerName", "CompanyName", "Department", "Position",
        "PhoneNumber", "Country", "GroupName", "Notes", "Attachments",
        "SourceWorksheet", "SourceRow", "SourceColumn", "IsSuppressed", "LastSendStatus"
    ];

    public async Task ExportCsvAsync(string filePath, IEnumerable<Recipient> recipients, CancellationToken cancellationToken = default)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", RecipientHeaders.Select(EscapeCsv)));

        foreach (var r in recipients)
        {
            cancellationToken.ThrowIfCancellationRequested();
            sb.AppendLine(string.Join(",", ToRow(r).Select(EscapeCsv)));
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), cancellationToken).ConfigureAwait(false);
    }

    public Task ExportXlsxAsync(string filePath, IEnumerable<Recipient> recipients, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var rows = recipients.Select(ToRow).ToList();
        XlsxSpreadsheetCodec.WriteSingleSheet(filePath, "Recipients", RecipientHeaders, rows);
        return Task.CompletedTask;
    }

    public async Task ExportCampaignReportCsvAsync(string filePath, Campaign campaign, IEnumerable<CampaignItem> items, CancellationToken cancellationToken = default)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        var headers = new[]
        {
            "CampaignId", "CampaignName", "RecipientEmail", "Status", "AttemptCount",
            "SmtpCode", "ErrorCategory", "ErrorMessage", "ProviderMessageId", "SentAtUtc", "UpdatedAtUtc"
        };

        var sb = new StringBuilder();
        sb.AppendLine(string.Join(",", headers.Select(EscapeCsv)));

        foreach (var item in items)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var row = new[]
            {
                campaign.Id,
                campaign.Name,
                item.RecipientEmail,
                item.Status.ToString(),
                item.AttemptCount.ToString(),
                item.LastSmtpCode ?? string.Empty,
                item.LastErrorCategory.ToString(),
                item.LastErrorMessage ?? string.Empty,
                item.ProviderMessageId ?? string.Empty,
                item.SentAt?.ToString("O") ?? string.Empty,
                item.UpdatedAt.ToString("O")
            };
            sb.AppendLine(string.Join(",", row.Select(EscapeCsv)));
        }

        await File.WriteAllTextAsync(filePath, sb.ToString(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true), cancellationToken).ConfigureAwait(false);
    }

    private static IReadOnlyList<string> ToRow(Recipient r) =>
    [
        r.EmailAddress,
        r.CustomerName ?? string.Empty,
        r.CompanyName ?? string.Empty,
        r.Department ?? string.Empty,
        r.Position ?? string.Empty,
        r.PhoneNumber ?? string.Empty,
        r.Country ?? string.Empty,
        r.GroupName ?? string.Empty,
        r.Notes ?? string.Empty,
        string.Join("; ", r.AttachmentPaths),
        r.SourceWorksheet ?? string.Empty,
        r.SourceRow?.ToString() ?? string.Empty,
        r.SourceColumn ?? string.Empty,
        r.IsSuppressed ? "Yes" : "No",
        r.LastSendStatus?.ToString() ?? string.Empty
    ];

    private static string EscapeCsv(string? value)
    {
        var v = value ?? string.Empty;
        if (v.Contains(',') || v.Contains('"') || v.Contains('\n') || v.Contains('\r'))
        {
            return $"\"{v.Replace("\"", "\"\"")}\"";
        }
        return v;
    }
}
