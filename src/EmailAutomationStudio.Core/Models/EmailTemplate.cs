namespace EmailAutomationStudio.Core.Models;

/// <summary>
/// Reusable email template with variable placeholders and default fallback values.
/// </summary>
public sealed class EmailTemplate
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Default Template";
    public string Subject { get; set; } = "Product Introduction for {{CompanyName}}";
    public string BodyHtml { get; set; } = "<p>Dear {{CustomerName}},</p><p>We would like to introduce our latest products and solutions to {{CompanyName}}.</p><p>Kind regards,<br/>{{SenderName}}</p>";
    public string BodyText { get; set; } = "Dear {{CustomerName}},\n\nWe would like to introduce our latest products and solutions to {{CompanyName}}.\n\nKind regards,\n{{SenderName}}";
    public bool IsHtml { get; set; } = true;
    public string Signature { get; set; } = string.Empty;
    public Dictionary<string, string> FallbackValues { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["CustomerName"] = "Customer",
        ["CompanyName"] = "your company",
        ["Department"] = "your team",
        ["Position"] = "Partner"
    };
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;
}
