using System.Text.RegularExpressions;

namespace EmailAutomationStudio.Infrastructure.Security;

/// <summary>
/// Redacts passwords, OAuth tokens, and DPAPI payloads before writing diagnostic logs.
/// </summary>
public static partial class SecretRedactor
{
    [GeneratedRegex(@"(?i)(password|pwd|app_?password|client_?secret|access_?token|refresh_?token|authorization)\s*[:=]\s*([^\s,;""']+)", RegexOptions.Compiled)]
    private static partial Regex KeyValueSecretRegex();

    [GeneratedRegex(@"(?i)bearer\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.Compiled)]
    private static partial Regex BearerRegex();

    [GeneratedRegex(@"dpapi:v1:[A-Za-z0-9+/=]+", RegexOptions.Compiled)]
    private static partial Regex DpapiBlobRegex();

    public static string Redact(string? input)
    {
        if (string.IsNullOrEmpty(input))
        {
            return string.Empty;
        }

        // Redact Bearer tokens and DPAPI blobs before key=value pairs so "Authorization: Bearer <token>" is stripped completely
        var redacted = BearerRegex().Replace(input, "Bearer [REDACTED]");
        redacted = DpapiBlobRegex().Replace(redacted, "[REDACTED_DPAPI]");
        redacted = KeyValueSecretRegex().Replace(redacted, m =>
        {
            var val = m.Groups[2].Value;
            return val.Equals("Bearer", StringComparison.OrdinalIgnoreCase)
                ? m.Value
                : $"{m.Groups[1].Value}=[REDACTED]";
        });
        return redacted;
    }
}
