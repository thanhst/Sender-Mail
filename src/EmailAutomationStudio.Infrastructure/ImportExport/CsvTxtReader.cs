using System.Text;
using EmailAutomationStudio.Core.Models;

namespace EmailAutomationStudio.Infrastructure.ImportExport;

public static class CsvTxtReader
{
    public static ImportSheetData ReadFile(string filePath)
    {
        var content = File.ReadAllText(filePath, Encoding.UTF8);
        var delimiter = DetectDelimiter(content, Path.GetExtension(filePath));
        var rows = ParseDelimited(content, delimiter);

        var maxCols = rows.Count == 0 ? 0 : rows.Max(r => r.Count);
        foreach (var r in rows)
        {
            while (r.Count < maxCols)
            {
                r.Add(string.Empty);
            }
        }

        var headers = rows.Count > 0 ? rows[0].ToArray() : Array.Empty<string>();
        return new ImportSheetData
        {
            SheetName = Path.GetFileNameWithoutExtension(filePath),
            Headers = headers,
            Rows = rows.Select(r => (IReadOnlyList<string>)r).ToList(),
            HasHeaderRow = true
        };
    }

    private static char DetectDelimiter(string content, string ext)
    {
        var firstLine = content.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? string.Empty;
        int commas = firstLine.Count(c => c == ',');
        int semis = firstLine.Count(c => c == ';');
        int tabs = firstLine.Count(c => c == '\t');

        if (tabs > commas && tabs > semis) return '\t';
        if (semis > commas) return ';';
        if (commas > 0) return ',';
        return string.Equals(ext, ".txt", StringComparison.OrdinalIgnoreCase) ? '\t' : ',';
    }

    private static List<List<string>> ParseDelimited(string text, char delimiter)
    {
        var rows = new List<List<string>>();
        var currentRow = new List<string>();
        var field = new StringBuilder();
        bool inQuotes = false;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(c);
                }
            }
            else
            {
                if (c == '"')
                {
                    inQuotes = true;
                }
                else if (c == delimiter)
                {
                    currentRow.Add(field.ToString().Trim());
                    field.Clear();
                }
                else if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n')
                    {
                        i++;
                    }

                    currentRow.Add(field.ToString().Trim());
                    field.Clear();
                    if (currentRow.Any(x => !string.IsNullOrEmpty(x)))
                    {
                        rows.Add(currentRow);
                    }
                    currentRow = new List<string>();
                }
                else
                {
                    field.Append(c);
                }
            }
        }

        if (field.Length > 0 || currentRow.Count > 0)
        {
            currentRow.Add(field.ToString().Trim());
            if (currentRow.Any(x => !string.IsNullOrEmpty(x)))
            {
                rows.Add(currentRow);
            }
        }

        return rows;
    }
}
