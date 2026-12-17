using System.Net;
using System.Text.RegularExpressions;
using EmailAutomationStudio.Core.Models;

namespace EmailAutomationStudio.Core.Services;

public sealed partial class TemplateRenderer
{
    [GeneratedRegex(@"\{\{\s*([A-Za-z0-9_ .-]+?)\s*\}\}", RegexOptions.Compiled)]
    private static partial Regex PlaceholderRegex();

    public EmailMessageSpec RenderMessage(
        Campaign campaign,
        Recipient recipient,
        IReadOnlyList<string> resolvedAttachments,
        DateTimeOffset? now = null)
    {
        var timestamp = now ?? DateTimeOffset.Now;
        var variables = BuildVariableMap(campaign, recipient, timestamp);

        var rawSubject = !string.IsNullOrWhiteSpace(recipient.OverrideSubject)
            ? recipient.OverrideSubject
            : campaign.SubjectSnapshot;

        var hasOverrideBody = !string.IsNullOrWhiteSpace(recipient.OverrideBody);
        var rawBodyHtml = hasOverrideBody ? recipient.OverrideBody! : campaign.BodyHtmlSnapshot;
        var rawBodyText = hasOverrideBody ? StripHtmlTags(recipient.OverrideBody!) : campaign.BodyTextSnapshot;

        var renderedSubject = RenderText(rawSubject, variables, campaign.FallbackValues, htmlEncodeValues: false);

        string renderedHtml;
        string renderedText;

        if (campaign.IsHtml)
        {
            var bodyWithSigHtml = AppendSignatureHtml(rawBodyHtml, campaign.SignatureSnapshot);
            renderedHtml = RenderText(bodyWithSigHtml, variables, campaign.FallbackValues, htmlEncodeValues: true);

            var baseText = string.IsNullOrWhiteSpace(rawBodyText) ? StripHtmlTags(rawBodyHtml) : rawBodyText;
            var bodyWithSigText = AppendSignatureText(baseText, StripHtmlTags(campaign.SignatureSnapshot));
            renderedText = RenderText(bodyWithSigText, variables, campaign.FallbackValues, htmlEncodeValues: false);
        }
        else
        {
            var plainBase = string.IsNullOrWhiteSpace(rawBodyText) ? StripHtmlTags(rawBodyHtml) : rawBodyText;
            var bodyWithSigText = AppendSignatureText(plainBase, campaign.SignatureSnapshot);
            renderedText = RenderText(bodyWithSigText, variables, campaign.FallbackValues, htmlEncodeValues: false);
            renderedHtml = string.Empty;
        }

        return new EmailMessageSpec
        {
            CampaignId = campaign.Id,
            RecipientId = recipient.Id,
            SenderName = campaign.SenderName,
            SenderEmail = campaign.SenderEmail,
            ReplyTo = string.IsNullOrWhiteSpace(campaign.ReplyTo) ? null : campaign.ReplyTo,
            RecipientEmail = recipient.EmailAddress,
            RecipientName = variables.TryGetValue("CustomerName", out var cn) && !string.IsNullOrWhiteSpace(cn) ? cn : null,
            Subject = renderedSubject,
            BodyHtml = renderedHtml,
            BodyText = renderedText,
            IsHtml = campaign.IsHtml,
            AttachmentPaths = resolvedAttachments
        };
    }

    public string RenderText(
        string template,
        IReadOnlyDictionary<string, string> variables,
        IReadOnlyDictionary<string, string>? fallbacks = null,
        bool htmlEncodeValues = false)
    {
        if (string.IsNullOrEmpty(template))
        {
            return string.Empty;
        }

        return PlaceholderRegex().Replace(template, match =>
        {
            var key = match.Groups[1].Value.Trim();
            string? resolved = null;

            if (variables.TryGetValue(key, out var val) && !string.IsNullOrWhiteSpace(val))
            {
                resolved = val;
            }
            else if (fallbacks is not null && fallbacks.TryGetValue(key, out var fb) && !string.IsNullOrWhiteSpace(fb))
            {
                resolved = fb;
            }
            else
            {
                resolved = string.Empty;
            }

            return htmlEncodeValues ? WebUtility.HtmlEncode(resolved) : resolved;
        });
    }

    public static Dictionary<string, string> BuildVariableMap(Campaign campaign, Recipient recipient, DateTimeOffset timestamp)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["CustomerName"] = recipient.CustomerName ?? string.Empty,
            ["CompanyName"] = recipient.CompanyName ?? string.Empty,
            ["Department"] = recipient.Department ?? string.Empty,
            ["Position"] = recipient.Position ?? string.Empty,
            ["PhoneNumber"] = recipient.PhoneNumber ?? string.Empty,
            ["Country"] = recipient.Country ?? string.Empty,
            ["Group"] = recipient.GroupName ?? string.Empty,
            ["GroupName"] = recipient.GroupName ?? string.Empty,
            ["Email"] = recipient.EmailAddress,
            ["SenderName"] = campaign.SenderName,
            ["SenderEmail"] = campaign.SenderEmail,
            ["Date"] = timestamp.ToString("yyyy-MM-dd")
        };

        foreach (var kvp in recipient.CustomFields)
        {
            if (!string.IsNullOrWhiteSpace(kvp.Key))
            {
                map[kvp.Key] = kvp.Value ?? string.Empty;
            }
        }

        return map;
    }

    private static string AppendSignatureHtml(string bodyHtml, string signature)
    {
        if (string.IsNullOrWhiteSpace(signature))
        {
            return bodyHtml;
        }

        var normalizedSig = signature.Contains('<') ? signature : $"<p>{WebUtility.HtmlEncode(signature).Replace("\n", "<br/>")}</p>";
        return string.IsNullOrWhiteSpace(bodyHtml)
            ? normalizedSig
            : $"{bodyHtml}\n<div class=\"email-signature\">{normalizedSig}</div>";
    }

    private static string AppendSignatureText(string bodyText, string signature)
    {
        if (string.IsNullOrWhiteSpace(signature))
        {
            return bodyText;
        }

        return string.IsNullOrWhiteSpace(bodyText)
            ? signature.Trim()
            : $"{bodyText.TrimEnd()}\n\n{signature.Trim()}";
    }

    public static string StripHtmlTags(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        var withNewlines = Regex.Replace(html, @"<(br|p|div|li|tr)\b[^>]*>", "\n", RegexOptions.IgnoreCase);
        var stripped = Regex.Replace(withNewlines, @"<[^>]+>", string.Empty);
        return WebUtility.HtmlDecode(stripped).Trim();
    }
}
