using EmailAutomationStudio.Core.Abstractions;
using EmailAutomationStudio.Core.Models;
using EmailAutomationStudio.Core.Services;

namespace EmailAutomationStudio.Infrastructure.ImportExport;

/// <summary>
/// Imports recipients from .xlsx, .xls, .csv, and .txt with headerless cell-scanning,
/// multi-email cell splitting, column mapping, deduplication, and source coordinate tracking.
/// </summary>
public sealed class RecipientImporter : IRecipientImporter
{
    private readonly IRecipientRepository _recipientRepository;

    public RecipientImporter(IRecipientRepository recipientRepository)
    {
        _recipientRepository = recipientRepository;
    }

    public Task<IReadOnlyList<string>> GetWorksheetsAsync(string filePath, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (format, sheets) = LoadSheets(filePath);
        _ = format;
        return Task.FromResult<IReadOnlyList<string>>(sheets.Select(s => s.SheetName).ToList());
    }

    public async Task<ImportPreviewResult> PreviewImportAsync(string filePath, ImportOptions options, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (format, allSheets) = LoadSheets(filePath);
        var availableSheets = allSheets.Select(s => s.SheetName).ToList();

        var targetSheets = options.ScanAllWorksheets || string.IsNullOrWhiteSpace(options.SelectedWorksheet)
            ? allSheets
            : allSheets.Where(s => string.Equals(s.SheetName, options.SelectedWorksheet, StringComparison.OrdinalIgnoreCase)).ToList();

        var suppressedSet = (await _recipientRepository.GetSuppressionListAsync(cancellationToken).ConfigureAwait(false))
            .Select(s => s.NormalizedEmail)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var suggestedMappings = BuildSuggestedMappings(targetSheets.FirstOrDefault(), options.HasHeaderRow);
        var activeMappings = options.ColumnMappings.Count > 0 ? options.ColumnMappings : suggestedMappings;

        var seenEmails = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var validRecipients = new List<Recipient>();
        var previewRows = new List<ImportPreviewRow>();
        int totalDetected = 0, validCount = 0, duplicateCount = 0, invalidCount = 0, suppressedCount = 0;

        foreach (var sheet in targetSheets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (sheet.Rows.Count == 0)
            {
                continue;
            }

            // Detect whether row 0 is actually data (headerless sheet containing emails in row 0)
            bool firstRowHasEmails = sheet.Rows[0].Any(cell => EmailValidator.ExtractEmailsFromCell(cell).Count > 0);
            int startRowIdx = (options.HasHeaderRow && !firstRowHasEmails && sheet.Rows.Count > 1) ? 1 : 0;

            for (int r = startRowIdx; r < sheet.Rows.Count; r++)
            {
                var row = sheet.Rows[r];
                int excelRowNumber = r + 1;

                // Scan every cell in the row so unstructured / headerless workbooks work out of the box
                for (int c = 0; c < row.Count; c++)
                {
                    var cellValue = row[c];
                    var extracted = EmailValidator.ExtractEmailsFromCell(cellValue);
                    if (extracted.Count == 0)
                    {
                        continue;
                    }

                    var colName = XlsxSpreadsheetCodec.GetColumnLetters(c);
                    foreach (var (rawToken, isValid) in extracted)
                    {
                        totalDetected++;
                        if (!isValid)
                        {
                            invalidCount++;
                            previewRows.Add(new ImportPreviewRow
                            {
                                RawEmail = rawToken,
                                SourceWorksheet = sheet.SheetName,
                                SourceRow = excelRowNumber,
                                SourceColumn = colName,
                                Status = "Invalid",
                                Reason = "Invalid email syntax"
                            });
                            continue;
                        }

                        var normalized = EmailValidator.Normalize(rawToken);
                        if (!seenEmails.Add(normalized))
                        {
                            duplicateCount++;
                            previewRows.Add(new ImportPreviewRow
                            {
                                RawEmail = rawToken,
                                SourceWorksheet = sheet.SheetName,
                                SourceRow = excelRowNumber,
                                SourceColumn = colName,
                                Status = "Duplicate",
                                Reason = "Duplicate address in import"
                            });
                            continue;
                        }

                        var recipient = BuildRecipientFromRow(
                            rawToken,
                            normalized,
                            row,
                            sheet.Headers,
                            activeMappings,
                            sheet.SheetName,
                            excelRowNumber,
                            colName);

                        if (suppressedSet.Contains(normalized))
                        {
                            suppressedCount++;
                            recipient.IsSuppressed = true;
                            previewRows.Add(new ImportPreviewRow
                            {
                                Recipient = recipient,
                                RawEmail = rawToken,
                                SourceWorksheet = sheet.SheetName,
                                SourceRow = excelRowNumber,
                                SourceColumn = colName,
                                Status = "Suppressed",
                                Reason = "Address is on suppression / opt-out list"
                            });
                            continue;
                        }

                        validCount++;
                        validRecipients.Add(recipient);
                        previewRows.Add(new ImportPreviewRow
                        {
                            Recipient = recipient,
                            RawEmail = rawToken,
                            SourceWorksheet = sheet.SheetName,
                            SourceRow = excelRowNumber,
                            SourceColumn = colName,
                            Status = "Valid"
                        });
                    }
                }
            }
        }

        return new ImportPreviewResult
        {
            Format = format,
            AvailableWorksheets = availableSheets,
            SuggestedMappings = suggestedMappings,
            ValidRecipients = validRecipients,
            PreviewRows = previewRows,
            TotalDetectedEmails = totalDetected,
            ValidCount = validCount,
            DuplicateCount = duplicateCount,
            InvalidCount = invalidCount,
            SuppressedCount = suppressedCount
        };
    }

    private static (ImportFileFormat Format, IReadOnlyList<ImportSheetData> Sheets) LoadSheets(string filePath)
    {
        if (!File.Exists(filePath))
        {
            throw new FileNotFoundException("Import file was not found.", filePath);
        }

        var ext = Path.GetExtension(filePath).ToLowerInvariant();
        return ext switch
        {
            ".xlsx" => (ImportFileFormat.Xlsx, XlsxSpreadsheetCodec.ReadWorkbook(filePath)),
            ".xls" => (ImportFileFormat.Xls, XlsBiff8Reader.ReadWorkbook(filePath)),
            ".csv" => (ImportFileFormat.Csv, new[] { CsvTxtReader.ReadFile(filePath) }),
            ".txt" => (ImportFileFormat.Txt, new[] { CsvTxtReader.ReadFile(filePath) }),
            _ => throw new NotSupportedException($"Unsupported recipient import extension '{ext}'. Supported: .xlsx, .xls, .csv, .txt")
        };
    }

    public static IReadOnlyList<ColumnMappingRule> BuildSuggestedMappings(ImportSheetData? sheet, bool hasHeaderRow)
    {
        if (sheet is null || sheet.Headers.Count == 0)
        {
            return Array.Empty<ColumnMappingRule>();
        }

        var rules = new List<ColumnMappingRule>();
        for (int i = 0; i < sheet.Headers.Count; i++)
        {
            var rawHeader = hasHeaderRow ? sheet.Headers[i]?.Trim() ?? string.Empty : $"Col{XlsxSpreadsheetCodec.GetColumnLetters(i)}";
            var h = rawHeader.ToLowerInvariant();
            var target = RecipientFieldTarget.Ignore;
            string? customName = null;

            if (h.Contains("email") || h.Contains("e-mail") || h.Contains("mail"))
                target = RecipientFieldTarget.EmailAddress;
            else if (h.Contains("customer") || h.Contains("full name") || h == "name" || h.Contains("contact"))
                target = RecipientFieldTarget.CustomerName;
            else if (h.Contains("company") || h.Contains("org") || h.Contains("business"))
                target = RecipientFieldTarget.CompanyName;
            else if (h.Contains("dept") || h.Contains("department"))
                target = RecipientFieldTarget.Department;
            else if (h.Contains("position") || h.Contains("title") || h.Contains("role"))
                target = RecipientFieldTarget.Position;
            else if (h.Contains("phone") || h.Contains("mobile") || h.Contains("tel"))
                target = RecipientFieldTarget.PhoneNumber;
            else if (h.Contains("country") || h.Contains("region"))
                target = RecipientFieldTarget.Country;
            else if (h.Contains("group") || h.Contains("segment") || h.Contains("tag"))
                target = RecipientFieldTarget.GroupName;
            else if (h.Contains("note") || h.Contains("remark"))
                target = RecipientFieldTarget.Notes;
            else if (h.Contains("attach") || h.Contains("file"))
                target = RecipientFieldTarget.AttachmentPath;
            else if (hasHeaderRow && !string.IsNullOrWhiteSpace(rawHeader) && EmailValidator.ExtractEmailsFromCell(rawHeader).Count == 0)
            {
                target = RecipientFieldTarget.CustomField;
                customName = rawHeader;
            }

            rules.Add(new ColumnMappingRule
            {
                ColumnIndex = i,
                ColumnHeader = string.IsNullOrWhiteSpace(rawHeader) ? XlsxSpreadsheetCodec.GetColumnLetters(i) : rawHeader,
                TargetField = target,
                CustomFieldName = customName
            });
        }

        return rules;
    }

    private static Recipient BuildRecipientFromRow(
        string rawEmail,
        string normalizedEmail,
        IReadOnlyList<string> row,
        IReadOnlyList<string> headers,
        IReadOnlyList<ColumnMappingRule> mappings,
        string worksheetName,
        int rowNumber,
        string colLetter)
    {
        var recipient = new Recipient
        {
            EmailAddress = rawEmail.Trim(),
            NormalizedEmail = normalizedEmail,
            SourceWorksheet = worksheetName,
            SourceRow = rowNumber,
            SourceColumn = colLetter
        };

        foreach (var rule in mappings)
        {
            if (rule.ColumnIndex < 0 || rule.ColumnIndex >= row.Count)
            {
                continue;
            }

            var val = row[rule.ColumnIndex]?.Trim();
            if (string.IsNullOrEmpty(val))
            {
                continue;
            }

            switch (rule.TargetField)
            {
                case RecipientFieldTarget.CustomerName:
                    recipient.CustomerName ??= val;
                    break;
                case RecipientFieldTarget.CompanyName:
                    recipient.CompanyName ??= val;
                    break;
                case RecipientFieldTarget.Department:
                    recipient.Department ??= val;
                    break;
                case RecipientFieldTarget.Position:
                    recipient.Position ??= val;
                    break;
                case RecipientFieldTarget.PhoneNumber:
                    recipient.PhoneNumber ??= val;
                    break;
                case RecipientFieldTarget.Country:
                    recipient.Country ??= val;
                    break;
                case RecipientFieldTarget.GroupName:
                    recipient.GroupName ??= val;
                    break;
                case RecipientFieldTarget.Notes:
                    recipient.Notes ??= val;
                    break;
                case RecipientFieldTarget.AttachmentPath:
                    foreach (var p in AttachmentValidator.ParseAttachmentList(val))
                    {
                        if (!recipient.AttachmentPaths.Contains(p, StringComparer.OrdinalIgnoreCase))
                        {
                            recipient.AttachmentPaths.Add(p);
                        }
                    }
                    break;
                case RecipientFieldTarget.CustomField:
                    var key = !string.IsNullOrWhiteSpace(rule.CustomFieldName)
                        ? rule.CustomFieldName
                        : (rule.ColumnIndex < headers.Count ? headers[rule.ColumnIndex] : $"Field{rule.ColumnIndex + 1}");
                    if (!string.IsNullOrWhiteSpace(key))
                    {
                        recipient.CustomFields[key] = val;
                    }
                    break;
            }
        }

        return recipient;
    }
}
