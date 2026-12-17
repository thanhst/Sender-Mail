using System.Globalization;
using System.Text;
using EmailAutomationStudio.Core.Models;

namespace EmailAutomationStudio.Infrastructure.ImportExport;

/// <summary>
/// Pure .NET OLE2 Compound File + BIFF8 (.xls) reader supporting Workbook/SST/LABELSST/NUMBER/RK/MULRK/LABEL/STRING records.
/// </summary>
public static class XlsBiff8Reader
{
    private const uint EndOfChain = 0xFFFFFFFE;
    private const uint FreeSect = 0xFFFFFFFF;

    public static IReadOnlyList<ImportSheetData> ReadWorkbook(string filePath)
    {
        var bytes = File.ReadAllBytes(filePath);
        if (bytes.Length < 512 ||
            bytes[0] != 0xD0 || bytes[1] != 0xCF || bytes[2] != 0x11 || bytes[3] != 0xE0)
        {
            throw new InvalidDataException("File is not a valid BIFF8 OLE2 .xls workbook.");
        }

        var workbookBytes = ExtractWorkbookStream(bytes);
        return ParseBiff8Workbook(workbookBytes);
    }

    private static byte[] ExtractWorkbookStream(byte[] file)
    {
        int sectorSize = 1 << BitConverter.ToUInt16(file, 30);
        int miniSectorSize = 1 << BitConverter.ToUInt16(file, 32);
        uint firstDirSector = BitConverter.ToUInt32(file, 48);
        uint miniStreamCutoff = BitConverter.ToUInt32(file, 56);
        uint firstMiniFatSector = BitConverter.ToUInt32(file, 60);
        uint numMiniFatSectors = BitConverter.ToUInt32(file, 64);
        uint firstDifatSector = BitConverter.ToUInt32(file, 68);
        uint numDifatSectors = BitConverter.ToUInt32(file, 72);

        var fatSectors = new List<uint>();
        for (int i = 0; i < 109; i++)
        {
            var sec = BitConverter.ToUInt32(file, 76 + i * 4);
            if (sec != FreeSect && sec != EndOfChain)
            {
                fatSectors.Add(sec);
            }
        }

        uint difatSec = firstDifatSector;
        for (uint d = 0; d < numDifatSectors && difatSec != EndOfChain && difatSec != FreeSect; d++)
        {
            var offset = SectorOffset(difatSec, sectorSize);
            int entriesPerSec = (sectorSize / 4) - 1;
            for (int i = 0; i < entriesPerSec; i++)
            {
                var sec = BitConverter.ToUInt32(file, offset + i * 4);
                if (sec != FreeSect && sec != EndOfChain)
                {
                    fatSectors.Add(sec);
                }
            }
            difatSec = BitConverter.ToUInt32(file, offset + entriesPerSec * 4);
        }

        var fat = new List<uint>(fatSectors.Count * (sectorSize / 4));
        foreach (var sec in fatSectors)
        {
            var off = SectorOffset(sec, sectorSize);
            for (int i = 0; i < sectorSize; i += 4)
            {
                fat.Add(BitConverter.ToUInt32(file, off + i));
            }
        }

        byte[] ReadChain(uint startSec, int expectedLen = -1)
        {
            using var ms = new MemoryStream();
            var cur = startSec;
            var guard = 0;
            while (cur != EndOfChain && cur != FreeSect && cur < fat.Count && guard++ < fat.Count)
            {
                var off = SectorOffset(cur, sectorSize);
                if (off + sectorSize <= file.Length)
                {
                    ms.Write(file, off, sectorSize);
                }
                cur = fat[(int)cur];
            }

            var buf = ms.ToArray();
            if (expectedLen >= 0 && expectedLen < buf.Length)
            {
                return buf[..expectedLen];
            }
            return buf;
        }

        var dirBytes = ReadChain(firstDirSector);
        byte[]? rootMiniStream = null;
        List<uint>? miniFat = null;

        for (int off = 0; off + 128 <= dirBytes.Length; off += 128)
        {
            var nameLen = BitConverter.ToUInt16(dirBytes, off + 64);
            if (nameLen < 2 || nameLen > 64)
            {
                continue;
            }

            var name = Encoding.Unicode.GetString(dirBytes, off, nameLen - 2);
            var objType = dirBytes[off + 66];
            var startSec = BitConverter.ToUInt32(dirBytes, off + 116);
            var size = BitConverter.ToUInt32(dirBytes, off + 120);

            if (objType == 5) // Root Entry
            {
                rootMiniStream = ReadChain(startSec, (int)size);
                continue;
            }

            if (string.Equals(name, "Workbook", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(name, "Book", StringComparison.OrdinalIgnoreCase))
            {
                if (size >= miniStreamCutoff || rootMiniStream is null || numMiniFatSectors == 0 || firstMiniFatSector == EndOfChain)
                {
                    return ReadChain(startSec, (int)size);
                }

                if (miniFat is null && numMiniFatSectors > 0 && firstMiniFatSector != EndOfChain)
                {
                    var miniFatBytes = ReadChain(firstMiniFatSector);
                    miniFat = new List<uint>(miniFatBytes.Length / 4);
                    for (int i = 0; i < miniFatBytes.Length; i += 4)
                    {
                        miniFat.Add(BitConverter.ToUInt32(miniFatBytes, i));
                    }
                }

                if (miniFat is not null)
                {
                    using var ms = new MemoryStream();
                    var cur = startSec;
                    while (cur != EndOfChain && cur != FreeSect && cur < miniFat.Count)
                    {
                        var mOff = (int)cur * miniSectorSize;
                        if (mOff + miniSectorSize <= rootMiniStream.Length)
                        {
                            ms.Write(rootMiniStream, mOff, miniSectorSize);
                        }
                        cur = miniFat[(int)cur];
                    }
                    var res = ms.ToArray();
                    return size < res.Length ? res[..(int)size] : res;
                }
            }
        }

        throw new InvalidDataException("Workbook stream was not found in .xls file.");
    }

    private static int SectorOffset(uint sector, int sectorSize) => ((int)sector + 1) * sectorSize;

    private static List<ImportSheetData> ParseBiff8Workbook(byte[] data)
    {
        var records = ReadBiffRecords(data);
        var sharedStrings = new List<string>();
        var sheetInfos = new List<(string Name, uint Offset)>();

        for (int i = 0; i < records.Count; i++)
        {
            var (id, payload) = records[i];
            if (id == 0x0085 && payload.Length >= 8) // BOUNDSHEET
            {
                var offset = BitConverter.ToUInt32(payload, 0);
                var nameLen = payload[6];
                var flags = payload[7];
                var name = ReadBiffStringBody(payload, 8, nameLen, (flags & 0x01) != 0);
                sheetInfos.Add((name, offset));
            }
            else if (id == 0x00FC) // SST
            {
                var chunks = new List<byte[]> { payload };
                while (i + 1 < records.Count && records[i + 1].Id == 0x003C) // CONTINUE
                {
                    chunks.Add(records[++i].Payload);
                }
                sharedStrings = ParseSst(chunks);
            }
        }

        var result = new List<ImportSheetData>();
        if (sheetInfos.Count == 0)
        {
            return result;
        }

        for (int s = 0; s < sheetInfos.Count; s++)
        {
            var (sheetName, startOffset) = sheetInfos[s];
            var endOffset = s + 1 < sheetInfos.Count ? sheetInfos[s + 1].Offset : (uint)data.Length;
            var cells = new Dictionary<(int Row, int Col), string>();
            int maxRow = -1, maxCol = -1;

            int pos = (int)startOffset;
            while (pos + 4 <= endOffset && pos + 4 <= data.Length)
            {
                ushort recId = BitConverter.ToUInt16(data, pos);
                ushort recLen = BitConverter.ToUInt16(data, pos + 2);
                pos += 4;
                if (pos + recLen > data.Length)
                {
                    break;
                }

                if (recId == 0x000A) // EOF
                {
                    break;
                }

                if (recId == 0x00FD && recLen >= 10) // LABELSST
                {
                    int row = BitConverter.ToUInt16(data, pos);
                    int col = BitConverter.ToUInt16(data, pos + 2);
                    int sstIdx = BitConverter.ToInt32(data, pos + 6);
                    var val = sstIdx >= 0 && sstIdx < sharedStrings.Count ? sharedStrings[sstIdx] : string.Empty;
                    SetCell(cells, row, col, val, ref maxRow, ref maxCol);
                }
                else if (recId == 0x0204 && recLen >= 8) // LABEL
                {
                    int row = BitConverter.ToUInt16(data, pos);
                    int col = BitConverter.ToUInt16(data, pos + 2);
                    int strLen = BitConverter.ToUInt16(data, pos + 6);
                    bool isUtf16 = recLen > 8 && (data[pos + 8] & 0x01) != 0;
                    var val = ReadBiffStringBody(data, pos + 9, strLen, isUtf16);
                    SetCell(cells, row, col, val, ref maxRow, ref maxCol);
                }
                else if (recId == 0x0203 && recLen >= 14) // NUMBER
                {
                    int row = BitConverter.ToUInt16(data, pos);
                    int col = BitConverter.ToUInt16(data, pos + 2);
                    double num = BitConverter.ToDouble(data, pos + 6);
                    SetCell(cells, row, col, num.ToString(CultureInfo.InvariantCulture), ref maxRow, ref maxCol);
                }
                else if (recId == 0x027E && recLen >= 10) // RK
                {
                    int row = BitConverter.ToUInt16(data, pos);
                    int col = BitConverter.ToUInt16(data, pos + 2);
                    double num = DecodeRk(BitConverter.ToUInt32(data, pos + 6));
                    SetCell(cells, row, col, num.ToString(CultureInfo.InvariantCulture), ref maxRow, ref maxCol);
                }
                else if (recId == 0x00BD && recLen >= 6) // MULRK
                {
                    int row = BitConverter.ToUInt16(data, pos);
                    int colFirst = BitConverter.ToUInt16(data, pos + 2);
                    int colLast = BitConverter.ToUInt16(data, pos + recLen - 2);
                    int offset = pos + 4;
                    for (int col = colFirst; col <= colLast && offset + 6 <= pos + recLen - 2; col++, offset += 6)
                    {
                        double num = DecodeRk(BitConverter.ToUInt32(data, offset + 2));
                        SetCell(cells, row, col, num.ToString(CultureInfo.InvariantCulture), ref maxRow, ref maxCol);
                    }
                }

                pos += recLen;
            }

            var rows = new List<IReadOnlyList<string>>();
            for (int r = 0; r <= maxRow; r++)
            {
                var rowArr = new string[Math.Max(0, maxCol + 1)];
                for (int c = 0; c <= maxCol; c++)
                {
                    rowArr[c] = cells.TryGetValue((r, c), out var v) ? v : string.Empty;
                }
                rows.Add(rowArr);
            }

            var headers = rows.Count > 0 ? rows[0].ToArray() : Array.Empty<string>();
            result.Add(new ImportSheetData
            {
                SheetName = sheetName,
                Headers = headers,
                Rows = rows,
                HasHeaderRow = true
            });
        }

        return result;
    }

    private static void SetCell(Dictionary<(int, int), string> cells, int row, int col, string val, ref int maxRow, ref int maxCol)
    {
        cells[(row, col)] = val;
        if (row > maxRow) maxRow = row;
        if (col > maxCol) maxCol = col;
    }

    private static double DecodeRk(uint rk)
    {
        bool div100 = (rk & 0x01) != 0;
        bool isInt = (rk & 0x02) != 0;
        double val;
        if (isInt)
        {
            val = ((int)rk) >> 2;
        }
        else
        {
            ulong ieee = ((ulong)(rk & 0xFFFFFFFC)) << 32;
            val = BitConverter.Int64BitsToDouble((long)ieee);
        }
        return div100 ? val / 100.0 : val;
    }

    private static List<(ushort Id, byte[] Payload)> ReadBiffRecords(byte[] data)
    {
        var list = new List<(ushort, byte[])>();
        int pos = 0;
        while (pos + 4 <= data.Length)
        {
            ushort id = BitConverter.ToUInt16(data, pos);
            ushort len = BitConverter.ToUInt16(data, pos + 2);
            pos += 4;
            if (pos + len > data.Length)
            {
                break;
            }
            var payload = new byte[len];
            Buffer.BlockCopy(data, pos, payload, 0, len);
            list.Add((id, payload));
            pos += len;
        }
        return list;
    }

    private static List<string> ParseSst(List<byte[]> chunks)
    {
        var strings = new List<string>();
        if (chunks.Count == 0 || chunks[0].Length < 8)
        {
            return strings;
        }

        int totalUnique = BitConverter.ToInt32(chunks[0], 4);
        int chunkIdx = 0;
        int offset = 8;

        byte ReadByte()
        {
            while (offset >= chunks[chunkIdx].Length)
            {
                chunkIdx++;
                offset = 0;
            }
            return chunks[chunkIdx][offset++];
        }

        ushort ReadUInt16()
        {
            byte lo = ReadByte();
            byte hi = ReadByte();
            return (ushort)(lo | (hi << 8));
        }

        int ReadInt32()
        {
            uint b0 = ReadByte(), b1 = ReadByte(), b2 = ReadByte(), b3 = ReadByte();
            return (int)(b0 | (b1 << 8) | (b2 << 16) | (b3 << 24));
        }

        void SkipBytes(int count)
        {
            while (count > 0 && chunkIdx < chunks.Count)
            {
                int avail = chunks[chunkIdx].Length - offset;
                if (avail <= 0)
                {
                    chunkIdx++;
                    offset = 0;
                    continue;
                }
                int take = Math.Min(count, avail);
                offset += take;
                count -= take;
            }
        }

        for (int s = 0; s < totalUnique && chunkIdx < chunks.Count; s++)
        {
            int charCount = ReadUInt16();
            byte flags = ReadByte();
            bool isUtf16 = (flags & 0x01) != 0;
            bool hasExt = (flags & 0x04) != 0;
            bool hasRich = (flags & 0x08) != 0;

            int richRuns = hasRich ? ReadUInt16() : 0;
            int extSize = hasExt ? ReadInt32() : 0;

            var sb = new StringBuilder(charCount);
            int remaining = charCount;
            while (remaining > 0 && chunkIdx < chunks.Count)
            {
                if (offset >= chunks[chunkIdx].Length)
                {
                    chunkIdx++;
                    offset = 0;
                    if (chunkIdx < chunks.Count)
                    {
                        byte contFlag = ReadByte();
                        isUtf16 = (contFlag & 0x01) != 0;
                    }
                    continue;
                }

                int bytesPerChar = isUtf16 ? 2 : 1;
                int availChars = (chunks[chunkIdx].Length - offset) / bytesPerChar;
                int takeChars = Math.Min(remaining, availChars);
                if (takeChars <= 0)
                {
                    chunkIdx++;
                    offset = 0;
                    continue;
                }

                int byteLen = takeChars * bytesPerChar;
                var text = isUtf16
                    ? Encoding.Unicode.GetString(chunks[chunkIdx], offset, byteLen)
                    : Encoding.Latin1.GetString(chunks[chunkIdx], offset, byteLen);
                sb.Append(text);
                offset += byteLen;
                remaining -= takeChars;
            }

            if (richRuns > 0) SkipBytes(richRuns * 4);
            if (extSize > 0) SkipBytes(extSize);

            strings.Add(sb.ToString());
        }

        return strings;
    }

    private static string ReadBiffStringBody(byte[] buffer, int offset, int charCount, bool isUtf16)
    {
        if (offset >= buffer.Length || charCount <= 0)
        {
            return string.Empty;
        }

        int byteCount = Math.Min(buffer.Length - offset, isUtf16 ? charCount * 2 : charCount);
        return isUtf16
            ? Encoding.Unicode.GetString(buffer, offset, byteCount)
            : Encoding.Latin1.GetString(buffer, offset, byteCount);
    }
}
