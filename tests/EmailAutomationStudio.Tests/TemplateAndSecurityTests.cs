using System.Text;
using EmailAutomationStudio.Core.Models;
using EmailAutomationStudio.Core.Services;
using EmailAutomationStudio.Infrastructure.Security;

namespace EmailAutomationStudio.Tests;

public sealed class TemplateAndSecurityTests
{
    [Fact]
    public void TemplateRenderer_AppliesVariables_Fallbacks_CustomFields_AndOverrides()
    {
        var renderer = new TemplateRenderer();
        var campaign = new Campaign
        {
            SenderName = "Sales Team",
            SenderEmail = "sales@studio.local",
            SubjectSnapshot = "Product Introduction for {{CompanyName}} ({{Tier}})",
            BodyHtmlSnapshot = "<p>Dear {{CustomerName}},</p><p>Welcome from {{Department}}.</p>",
            BodyTextSnapshot = "Dear {{CustomerName}}, Welcome from {{Department}}.",
            SignatureSnapshot = "Best regards,\n{{SenderName}}",
            IsHtml = true,
            FallbackValues = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["CustomerName"] = "Customer",
                ["Department"] = "your team"
            }
        };

        var missingNameRecipient = new Recipient
        {
            EmailAddress = "info@acme.com",
            CustomerName = "", // missing -> should fall back to "Customer"
            CompanyName = "Acme & Co",
            CustomFields = new Dictionary<string, string> { ["Tier"] = "Enterprise" }
        };

        var rendered = renderer.RenderMessage(campaign, missingNameRecipient, Array.Empty<string>());
        Assert.Equal("Product Introduction for Acme & Co (Enterprise)", rendered.Subject);
        Assert.Contains("Dear Customer,", rendered.BodyHtml);
        Assert.Contains("Welcome from your team.", rendered.BodyHtml);
        Assert.Contains("Sales Team", rendered.BodyHtml);

        // Per-recipient override takes precedence
        missingNameRecipient.OverrideSubject = "Custom Subject for {{CompanyName}}";
        missingNameRecipient.OverrideBody = "<p>VIP note for {{CustomerName}}</p>";
        var overridden = renderer.RenderMessage(campaign, missingNameRecipient, Array.Empty<string>());
        Assert.Equal("Custom Subject for Acme & Co", overridden.Subject);
        Assert.Contains("VIP note for Customer", overridden.BodyHtml);
    }

    [Fact]
    public void AttachmentValidator_ChecksExistence_TotalsSize_AndFlagsProviderLimit()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "AttTests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var globalFile = Path.Combine(tempDir, "catalogue.bin");
            var recipientFile = Path.Combine(tempDir, "quote.bin");
            File.WriteAllBytes(globalFile, new byte[600_000]);
            File.WriteAllBytes(recipientFile, new byte[600_000]);

            var validator = new AttachmentValidator();
            var ok = validator.Inspect(new[] { globalFile }, new[] { recipientFile }, providerLimitMb: 2);
            Assert.True(ok.AllExist);
            Assert.Equal(1_200_000, ok.TotalBytes);
            Assert.False(ok.ExceedsProviderLimit);

            var overLimit = validator.Inspect(new[] { globalFile }, new[] { recipientFile }, providerLimitMb: 1);
            Assert.True(overLimit.ExceedsProviderLimit);

            var missing = validator.Inspect(new[] { globalFile, Path.Combine(tempDir, "missing.pdf") }, Array.Empty<string>());
            Assert.False(missing.AllExist);
            Assert.Single(missing.MissingPaths);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void Security_DpapiProtectsSecrets_AndRedactorStripsCredentialsFromLogs()
    {
        var store = new DpapiSecretStore();
        const string secret = "super-secret-app-password-123";

        var protectedBlob = store.Protect(secret);
        Assert.True(store.IsProtectedPayload(protectedBlob));
        Assert.DoesNotContain(secret, protectedBlob);
        Assert.NotEqual(Convert.ToBase64String(Encoding.UTF8.GetBytes(secret)), protectedBlob);
        Assert.Equal(secret, store.Unprotect(protectedBlob));

        var logLine = $"Connecting with password={secret} Authorization: Bearer ya29.abc123token {protectedBlob}";
        var redacted = SecretRedactor.Redact(logLine);
        Assert.DoesNotContain(secret, redacted);
        Assert.DoesNotContain("ya29.abc123token", redacted);
        Assert.DoesNotContain(protectedBlob, redacted);
    }
}
