using System.IO.Compression;
using System.Security;
using System.Text;
using System.Xml.Linq;
using EmailAutomationStudio.Core.Models;

namespace EmailAutomationStudio.Infrastructure.ImportExport;

/// <summary>
/// Dependency-free OpenXML (.xlsx) reader and writer using ZipArchive + XDocument.
/// </summary>
public static class XlsxSpreadsheetCodec
{
    private static readonly XNamespace MainNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private static readonly XNamespace RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";

    public static IReadOnlyList<ImportSheetData> ReadWorkbook(string filePath)
    {
        using var stream = File.Open(filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);

        var sharedStrings = ReadSharedStrings(archive);
        var relMap = ReadWorkbookRelationships(archive);
        var sheets = ReadSheetEntries(archive, relMap);

        var result = new List<ImportSheetData>();
        foreach (var (sheetName, targetPath) in sheets)
        {
            var entry = archive.GetEntry(targetPath) ?? archive.GetEntry(targetPath.TrimStart('/'));
            if (entry is null)
            {
                continue;
            }

            using var sheetStream = entry.Open();
            var doc = XDocument.Load(sheetStream);
            var rowList = new List<List<string>>();
            var maxCols = 0;

            foreach (var rowEl in doc.Descendants(MainNs + "row"))
            {
                var rowCells = new List<string>();
                foreach (var cellEl in rowEl.Elements(MainNs + "c"))
                {
                    var cellRef = (string?)cellEl.Attribute("r");
                    var colIdx = string.IsNullOrEmpty(cellRef) ? rowCells.Count : ParseColumnIndex(cellRef);
                    while (rowCells.Count <= colIdx)
                    {
                        rowCells.Add(string.Empty);
                    }

                    rowCells[colIdx] = ReadCellValue(cellEl, sharedStrings);
                }

                maxCols = Math.Max(maxCols, rowCells.Count);
                rowList.Add(rowCells);
            }

            foreach (var r in rowList)
            {
                while (r.Count < maxCols)
                {
                    r.Add(string.Empty);
                }
            }

            var headers = rowList.Count > 0 ? rowList[0].ToArray() : Array.Empty<string>();
            result.Add(new ImportSheetData
            {
                SheetName = sheetName,
                Headers = headers,
                Rows = rowList.Select(r => (IReadOnlyList<string>)r).ToList(),
                HasHeaderRow = true
            });
        }

        return result;
    }

    public static void WriteSingleSheet(string filePath, string sheetName, IReadOnlyList<string> headers, IEnumerable<IReadOnlyList<string>> rows)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        using var stream = File.Create(filePath);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false);

        WriteEntry(archive, "[Content_Types].xml", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
              <Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
              <Default Extension="xml" ContentType="application/xml"/>
              <Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
              <Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
            </Types>
            """);

        WriteEntry(archive, "_rels/.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
            </Relationships>
            """);

        WriteEntry(archive, "xl/_rels/workbook.xml.rels", """
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
              <Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
            </Relationships>
            """);

        var safeSheetName = SecurityElement.Escape(string.IsNullOrWhiteSpace(sheetName) ? "Recipients" : sheetName[..Math.Min(31, sheetName.Length)]);
        WriteEntry(archive, "xl/workbook.xml", $"""
            <?xml version="1.0" encoding="UTF-8" standalone="yes"?>
            <workbook xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main" xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships">
              <sheets>
                <sheet name="{safeSheetName}" sheetId="1" r:id="rId1"/>
              </sheets>
            </workbook>
            """);

        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""");
        sb.Append("""<worksheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main"><sheetData>""");

        int rowNum = 1;
        AppendXmlRow(sb, rowNum++, headers);
        foreach (var row in rows)
        {
            AppendXmlRow(sb, rowNum++, row);
        }

        sb.Append("</sheetData></worksheet>");
        WriteEntry(archive, "xl/worksheets/sheet1.xml", sb.ToString());
    }

    public static string GetColumnLetters(int zeroBasedIndex)
    {
        var dividend = zeroBasedIndex + 1;
        var col = string.Empty;
        while (dividend > 0)
        {
            var mod = (dividend - 1) % 26;
            col = (char)('A' + mod) + col;
            dividend = (dividend - mod) / 26;
        }
        return col;
    }

    private static void AppendXmlRow(StringBuilder sb, int rowIndex, IReadOnlyList<string> values)
    {
        sb.Append("<row r=\"").Append(rowIndex).Append("\">");
        for (int c = 0; c < values.Count; c++)
        {
            var cellRef = $"{GetColumnLetters(c)}{rowIndex}";
            var escaped = SecurityElement.Escape(values[c] ?? string.Empty);
            sb.Append("<c r=\"").Append(cellRef).Append("\" t=\"inlineStr\"><is><t>").Append(escaped).Append("</t></is></c>");
        }
        sb.Append("</row>");
    }

    private static void WriteEntry(ZipArchive archive, string path, string content)
    {
        var entry = archive.CreateEntry(path, CompressionLevel.Optimal);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static List<string> ReadSharedStrings(ZipArchive archive)
    {
        var list = new List<string>();
        var entry = archive.GetEntry("xl/sharedStrings.xml");
        if (entry is null)
        {
            return list;
        }

        using var s = entry.Open();
        var doc = XDocument.Load(s);
        foreach (var si in doc.Descendants(MainNs + "si"))
        {
            var text = string.Concat(si.Descendants(MainNs + "t").Select(t => t.Value));
            list.Add(text);
        }
        return list;
    }

    private static Dictionary<string, string> ReadWorkbookRelationships(ZipArchive archive)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var relsEntry = archive.GetEntry("xl/_rels/workbook.xml.rels");
        if (relsEntry is null)
        {
            return map;
        }

        using var s = relsEntry.Open();
        var doc = XDocument.Load(s);
        foreach (var rel in doc.Root?.Elements() ?? Enumerable.Empty<XElement>())
        {
            var id = (string?)rel.Attribute("Id");
            var target = (string?)rel.Attribute("Target");
            if (!string.IsNullOrEmpty(id) && !string.IsNullOrEmpty(target))
            {
                var normalized = target.StartsWith('/') ? target.TrimStart('/') : $"xl/{target.TrimStart('/')}";
                map[id] = normalized;
            }
        }
        return map;
    }

    private static List<(string Name, string Path)> ReadSheetEntries(ZipArchive archive, Dictionary<string, string> relMap)
    {
        var list = new List<(string, string)>();
        var wbEntry = archive.GetEntry("xl/workbook.xml");
        if (wbEntry is null)
        {
            return list;
        }

        using var s = wbEntry.Open();
        var doc = XDocument.Load(s);
        int fallbackIdx = 1;
        foreach (var sheet in doc.Descendants(MainNs + "sheet"))
        {
            var name = (string?)sheet.Attribute("name") ?? $"Sheet{fallbackIdx}";
            var rid = (string?)sheet.Attribute(RelNs + "id");
            var path = rid is not null && relMap.TryGetValue(rid, out var mapped)
                ? mapped
                : $"xl/worksheets/sheet{fallbackIdx}.xml";
            list.Add((name, path));
            fallbackIdx++;
        }
        return list;
    }

    private static string ReadCellValue(XElement cellEl, List<string> sharedStrings)
    {
        var type = (string?)cellEl.Attribute("t");
        if (string.Equals(type, "inlineStr", StringComparison.OrdinalIgnoreCase))
        {
            return string.Concat(cellEl.Descendants(MainNs + "t").Select(t => t.Value));
        }

        var rawVal = cellEl.Element(MainNs + "v")?.Value ?? string.Empty;
        if (string.Equals(type, "s", StringComparison.OrdinalIgnoreCase) &&
            int.TryParse(rawVal, out var idx) &&
            idx >= 0 && idx < sharedStrings.Count)
        {
            return sharedStrings[idx];
        }

        return rawVal;
    }

    private static int ParseColumnIndex(string cellRef)
    {
        int col = 0;
        foreach (var ch in cellRef)
        {
            if (char.IsLetter(ch))
            {
                col = col * 26 + (char.ToUpperInvariant(ch) - 'A' + 1);
            }
            else
            {
                break;
            }
        }
        return Math.Max(0, col - 1);
    }
}
