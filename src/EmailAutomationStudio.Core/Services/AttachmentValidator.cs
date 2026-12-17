using EmailAutomationStudio.Core.Models;

namespace EmailAutomationStudio.Core.Services;

public sealed class AttachmentValidator
{
    public AttachmentInspectionResult Inspect(
        IEnumerable<string> globalAttachments,
        IEnumerable<string> perRecipientAttachments,
        int providerLimitMb = 25)
    {
        var files = new List<AttachmentFileInfo>();
        var missing = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long totalBytes = 0;

        void AddRange(IEnumerable<string> paths, bool isGlobal)
        {
            foreach (var raw in paths)
            {
                if (string.IsNullOrWhiteSpace(raw))
                {
                    continue;
                }

                var path = raw.Trim();
                if (!seen.Add(path))
                {
                    continue;
                }

                var exists = File.Exists(path);
                long size = exists ? new FileInfo(path).Length : 0;
                totalBytes += size;

                if (!exists)
                {
                    missing.Add(path);
                }

                files.Add(new AttachmentFileInfo
                {
                    Path = path,
                    FileName = Path.GetFileName(path),
                    SizeBytes = size,
                    Exists = exists,
                    IsGlobal = isGlobal
                });
            }
        }

        AddRange(globalAttachments, isGlobal: true);
        AddRange(perRecipientAttachments, isGlobal: false);

        var limitBytes = Math.Max(1, providerLimitMb) * 1024L * 1024L;

        return new AttachmentInspectionResult
        {
            AllExist = missing.Count == 0,
            TotalBytes = totalBytes,
            ProviderLimitBytes = limitBytes,
            ExceedsProviderLimit = totalBytes > limitBytes,
            Files = files,
            MissingPaths = missing
        };
    }

    public static IReadOnlyList<string> ParseAttachmentList(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return Array.Empty<string>();
        }

        return rawValue
            .Split(new[] { ';', '|', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }
}
