using System.Text;
using EmailAutomationStudio.Core.Models;
using EmailAutomationStudio.Infrastructure.ImportExport;

namespace EmailAutomationStudio.Tests;

public sealed class RecipientImporterTests
{
    [Fact]
    public async Task Import_HeaderlessXlsx_WithMultiEmailCells_Duplicates_AndInvalid_WorksCorrectly()
    {
        await using var sandbox = new TestSandbox();
        await sandbox.InitializeAsync();
        await sandbox.RecipientRepository.AddSuppressionAsync(new SuppressionEntry
        {
            NormalizedEmail = "blocked@acme.com",
            Reason = "Opt-out"
        });

        var xlsxPath = Path.Combine(sandbox.RootDir, "headerless.xlsx");
        // Unstructured / headerless rows: emails placed across different columns, multi-email cell, duplicates, invalid, suppressed
        XlsxSpreadsheetCodec.WriteSingleSheet(
            xlsxPath,
            "Contacts",
            new[] { "Acme Corp", "alice@acme.com; Bob <bob@acme.com>", "Notes" },
            new[]
            {
                new[] { "Beta LLC", "ALICE@acme.com", "Duplicate email" },
                new[] { "Gamma Inc", "not-an-email@", "carol@gamma.com" },
                new[] { "Delta Co", "blocked@acme.com", "Valid-but-suppressed" }
            });

        var importer = new RecipientImporter(sandbox.RecipientRepository);
        var preview = await importer.PreviewImportAsync(xlsxPath, new ImportOptions
        {
            HasHeaderRow = true,
            ScanAllWorksheets = true
        });

        Assert.Equal(6, preview.TotalDetectedEmails);
        Assert.Equal(3, preview.ValidCount); // alice, bob, carol
        Assert.Equal(1, preview.DuplicateCount); // ALICE@acme.com
        Assert.Equal(1, preview.InvalidCount); // not-an-email@
        Assert.Equal(1, preview.SuppressedCount); // blocked@acme.com

        var alice = preview.ValidRecipients.Single(r => r.NormalizedEmail == "alice@acme.com");
        Assert.Equal("Contacts", alice.SourceWorksheet);
        Assert.Equal(1, alice.SourceRow);
        Assert.Equal("B", alice.SourceColumn);

        var carol = preview.ValidRecipients.Single(r => r.NormalizedEmail == "carol@gamma.com");
        Assert.Equal(3, carol.SourceRow);
        Assert.Equal("C", carol.SourceColumn);
    }

    [Fact]
    public async Task Import_Biff8Xls_ExtractsRecipients()
    {
        await using var sandbox = new TestSandbox();
        await sandbox.InitializeAsync();

        var xlsPath = Path.Combine(sandbox.RootDir, "legacy.xls");
        WriteMinimalBiff8Xls(xlsPath, "Clients", new[]
        {
            new[] { "Email", "Name" },
            new[] { "legacy1@example.com", "Legacy One" },
            new[] { "legacy2@example.com", "Legacy Two" }
        });

        var importer = new RecipientImporter(sandbox.RecipientRepository);
        var preview = await importer.PreviewImportAsync(xlsPath, new ImportOptions { ScanAllWorksheets = true, HasHeaderRow = true });

        Assert.Equal(2, preview.ValidCount);
        Assert.Contains(preview.ValidRecipients, r => r.NormalizedEmail == "legacy1@example.com" && r.CustomerName == "Legacy One");
        Assert.Contains(preview.ValidRecipients, r => r.NormalizedEmail == "legacy2@example.com" && r.CustomerName == "Legacy Two");
    }

    [Fact]
    public async Task Export_XlsxAndCsv_RoundTripsRecipients()
    {
        await using var sandbox = new TestSandbox();
        await sandbox.InitializeAsync();

        var recipients = new[]
        {
            new Recipient { EmailAddress = "one@company.com", CustomerName = "One", CompanyName = "Company A", Country = "VN" },
            new Recipient { EmailAddress = "two@company.com", CustomerName = "Two", CompanyName = "Company B", Country = "US" }
        };

        var exporter = new RecipientExporter();
        var csvPath = Path.Combine(sandbox.RootDir, "out.csv");
        var xlsxPath = Path.Combine(sandbox.RootDir, "out.xlsx");

        await exporter.ExportCsvAsync(csvPath, recipients);
        await exporter.ExportXlsxAsync(xlsxPath, recipients);

        Assert.True(File.Exists(csvPath));
        Assert.True(File.Exists(xlsxPath));

        var importer = new RecipientImporter(sandbox.RecipientRepository);
        var csvPreview = await importer.PreviewImportAsync(csvPath, new ImportOptions { HasHeaderRow = true });
        var xlsxPreview = await importer.PreviewImportAsync(xlsxPath, new ImportOptions { HasHeaderRow = true });

        Assert.Equal(2, csvPreview.ValidCount);
        Assert.Equal(2, xlsxPreview.ValidCount);
    }

    /// <summary>
    /// Builds a valid minimal OLE2 Compound File + BIFF8 .xls workbook for testing XlsBiff8Reader.
    /// </summary>
    private static void WriteMinimalBiff8Xls(string path, string sheetName, string[][] rows)
    {
        using var wb = new MemoryStream();
        void WriteRec(ushort id, byte[] payload)
        {
            wb.Write(BitConverter.GetBytes(id));
            wb.Write(BitConverter.GetBytes((ushort)payload.Length));
            wb.Write(payload);
        }

        // Globals BOF
        WriteRec(0x0809, new byte[] { 0x00, 0x06, 0x05, 0x00, 0x00, 0x00, 0x00, 0x00 });
        int boundSheetPos = (int)wb.Position;
        var sheetNameBytes = Encoding.Latin1.GetBytes(sheetName);
        var bsPayload = new byte[8 + sheetNameBytes.Length];
        bsPayload[6] = (byte)sheetNameBytes.Length;
        bsPayload[7] = 0x00;
        Buffer.BlockCopy(sheetNameBytes, 0, bsPayload, 8, sheetNameBytes.Length);
        WriteRec(0x0085, bsPayload);
        WriteRec(0x000A, Array.Empty<byte>()); // Globals EOF

        uint sheetOffset = (uint)wb.Position;
        // Patch BOUNDSHEET offset
        var curPos = wb.Position;
        wb.Position = boundSheetPos + 4;
        wb.Write(BitConverter.GetBytes(sheetOffset));
        wb.Position = curPos;

        // Worksheet BOF
        WriteRec(0x0809, new byte[] { 0x00, 0x06, 0x10, 0x00, 0x00, 0x00, 0x00, 0x00 });
        for (int r = 0; r < rows.Length; r++)
        {
            for (int c = 0; c < rows[r].Length; c++)
            {
                var strBytes = Encoding.Latin1.GetBytes(rows[r][c]);
                var lbl = new byte[9 + strBytes.Length];
                BitConverter.GetBytes((ushort)r).CopyTo(lbl, 0);
                BitConverter.GetBytes((ushort)c).CopyTo(lbl, 2);
                BitConverter.GetBytes((ushort)strBytes.Length).CopyTo(lbl, 6);
                lbl[8] = 0x00;
                strBytes.CopyTo(lbl, 9);
                WriteRec(0x0204, lbl); // LABEL
            }
        }
        WriteRec(0x000A, Array.Empty<byte>()); // Sheet EOF

        var wbBytes = wb.ToArray();
        // Wrap in 512-byte sector OLE2 container: Sector 0 = FAT, Sector 1 = Directory, Sector 2.. = Workbook
        int wbSectors = Math.Max(8, (wbBytes.Length + 511) / 512); // >= 4096 bytes so regular stream (not miniStream)
        int totalSectors = 2 + wbSectors;
        var file = new byte[(1 + totalSectors) * 512];

        // Header (512 bytes)
        new byte[] { 0xD0, 0xCF, 0x11, 0xE0, 0xA1, 0xB1, 0x1A, 0xE1 }.CopyTo(file, 0);
        BitConverter.GetBytes((ushort)0x003E).CopyTo(file, 24);
        BitConverter.GetBytes((ushort)0x0003).CopyTo(file, 26);
        BitConverter.GetBytes((ushort)0xFFFE).CopyTo(file, 28);
        BitConverter.GetBytes((ushort)9).CopyTo(file, 30); // 512-byte sectors
        BitConverter.GetBytes((ushort)6).CopyTo(file, 32); // 64-byte mini sectors
        BitConverter.GetBytes(1).CopyTo(file, 44); // 1 FAT sector
        BitConverter.GetBytes((uint)1).CopyTo(file, 48); // First dir sector = 1
        BitConverter.GetBytes((uint)4096).CopyTo(file, 56); // Mini stream cutoff
        BitConverter.GetBytes(0xFFFFFFFE).CopyTo(file, 60);
        BitConverter.GetBytes(0).CopyTo(file, 64);
        BitConverter.GetBytes(0xFFFFFFFE).CopyTo(file, 68);
        BitConverter.GetBytes(0).CopyTo(file, 72);
        for (int i = 0; i < 109; i++)
        {
            BitConverter.GetBytes(i == 0 ? 0u : 0xFFFFFFFF).CopyTo(file, 76 + i * 4);
        }

        // Sector 0 = FAT
        int fatOff = 512;
        BitConverter.GetBytes(0xFFFFFFFD).CopyTo(file, fatOff); // FATSECT for sector 0
        BitConverter.GetBytes(0xFFFFFFFE).CopyTo(file, fatOff + 4); // ENDOFCHAIN for sector 1 (dir)
        for (int i = 0; i < wbSectors; i++)
        {
            uint next = i == wbSectors - 1 ? 0xFFFFFFFE : (uint)(2 + i + 1);
            BitConverter.GetBytes(next).CopyTo(file, fatOff + (2 + i) * 4);
        }
        for (int i = totalSectors; i < 128; i++)
        {
            BitConverter.GetBytes(0xFFFFFFFF).CopyTo(file, fatOff + i * 4);
        }

        // Sector 1 = Directory (Entry 0 = Root Entry, Entry 1 = Workbook)
        int dirOff = 1024;
        var rootName = Encoding.Unicode.GetBytes("Root Entry\0");
        rootName.CopyTo(file, dirOff);
        BitConverter.GetBytes((ushort)rootName.Length).CopyTo(file, dirOff + 64);
        file[dirOff + 66] = 5; // Root Storage
        BitConverter.GetBytes(0xFFFFFFFE).CopyTo(file, dirOff + 116);

        int wbDirOff = dirOff + 128;
        var wbName = Encoding.Unicode.GetBytes("Workbook\0");
        wbName.CopyTo(file, wbDirOff);
        BitConverter.GetBytes((ushort)wbName.Length).CopyTo(file, wbDirOff + 64);
        file[wbDirOff + 66] = 2; // Stream
        BitConverter.GetBytes((uint)2).CopyTo(file, wbDirOff + 116); // Start sector 2
        BitConverter.GetBytes((uint)Math.Max(4096, wbBytes.Length)).CopyTo(file, wbDirOff + 120);

        // Sector 2.. = Workbook data
        wbBytes.CopyTo(file, 1536);
        File.WriteAllBytes(path, file);
    }
}
