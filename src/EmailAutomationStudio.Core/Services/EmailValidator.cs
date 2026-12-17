using System.Net.Mail;
using System.Text.RegularExpressions;

namespace EmailAutomationStudio.Core.Services;

public static partial class EmailValidator
{
    // Matches email-like tokens inside unstructured cells (e.g. "Alice <alice@acme.com>; bob@acme.com")
    [GeneratedRegex(@"[A-Za-z0-9.!#$%&'*+/=?^_`{|}~-]+@[A-Za-z0-9-]+(?:\.[A-Za-z0-9-]+)+", RegexOptions.Compiled)]
    private static partial Regex EmailExtractionRegex();

    // Matches tokens containing '@' so obviously malformed addresses in a cell can still be surfaced as Invalid in import preview
    [GeneratedRegex(@"[^\s,;<>""'()\[\]]+@[^\s,;<>""'()\[\]]*", RegexOptions.Compiled)]
    private static partial Regex CandidateWithAtRegex();

    public static string Normalize(string? email) =>
        string.IsNullOrWhiteSpace(email) ? string.Empty : email.Trim().ToLowerInvariant();

    public static bool IsValidEmail(string? email)
    {
        if (string.IsNullOrWhiteSpace(email))
        {
            return false;
        }

        var trimmed = email.Trim();
        if (trimmed.Length > 254 || trimmed.Contains(' ') || trimmed.Contains(".."))
        {
            return false;
        }

        var atIndex = trimmed.IndexOf('@');
        if (atIndex <= 0 || atIndex != trimmed.LastIndexOf('@') || atIndex == trimmed.Length - 1)
        {
            return false;
        }

        var localPart = trimmed[..atIndex];
        var domainPart = trimmed[(atIndex + 1)..];
        if (localPart.Length > 64 || localPart.StartsWith('.') || localPart.EndsWith('.'))
        {
            return false;
        }

        if (!domainPart.Contains('.') || domainPart.StartsWith('.') || domainPart.EndsWith('.') || domainPart.StartsWith('-') || domainPart.EndsWith('-'))
        {
            return false;
        }

        var tld = domainPart[(domainPart.LastIndexOf('.') + 1)..];
        if (tld.Length < 2)
        {
            return false;
        }

        try
        {
            var parsed = new MailAddress(trimmed);
            return string.Equals(parsed.Address, trimmed, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Extracts all valid and invalid email-like tokens from an unstructured cell value.
    /// </summary>
    public static IReadOnlyList<(string RawToken, bool IsValid)> ExtractEmailsFromCell(string? cellValue)
    {
        if (string.IsNullOrWhiteSpace(cellValue))
        {
            return Array.Empty<(string, bool)>();
        }

        var results = new List<(string RawToken, bool IsValid)>();
        var seenInCell = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (Match match in CandidateWithAtRegex().Matches(cellValue))
        {
            var candidate = match.Value.Trim().Trim('.', ',', ';', ':', '"', '\'');
            if (string.IsNullOrEmpty(candidate) || !seenInCell.Add(candidate))
            {
                continue;
            }

            if (IsValidEmail(candidate))
            {
                results.Add((candidate, true));
            }
            else
            {
                // Also inspect if valid regex matches a clean sub-part (e.g. punctuation attached)
                var strictMatches = EmailExtractionRegex().Matches(candidate);
                if (strictMatches.Count > 0 && strictMatches.All(m => IsValidEmail(m.Value)))
                {
                    foreach (Match sub in strictMatches)
                    {
                        results.Add((sub.Value, true));
                    }
                }
                else
                {
                    results.Add((candidate, false));
                }
            }
        }

        return results;
    }
}
