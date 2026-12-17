namespace EmailAutomationStudio.Core.Models;

/// <summary>
/// Connection configuration for an email provider. Secrets are stored DPAPI-encrypted in EncryptedSecret.
/// </summary>
public sealed class ProviderProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string ProfileName { get; set; } = "Default Profile";
    public ProviderType ProviderType { get; set; } = ProviderType.Smtp;
    public string EmailAddress { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string ReplyTo { get; set; } = string.Empty;
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public string Username { get; set; } = string.Empty;

    /// <summary>
    /// DPAPI-encrypted secret (SMTP password / App Password or Gmail OAuth client/token payload).
    /// Never contains plaintext or bare Base64 credentials.
    /// </summary>
    public string EncryptedSecret { get; set; } = string.Empty;

    public SmtpAuthType AuthType { get; set; } = SmtpAuthType.BasicPassword;
    public SmtpSecurityMode SecurityMode { get; set; } = SmtpSecurityMode.StartTls;
    public int TimeoutSeconds { get; set; } = 30;
    public int DailyLimit { get; set; } = 500;
    public int SendIntervalMs { get; set; } = 1500;
    public int MaxTransientRetries { get; set; } = 2;
    public int MaxAttachmentSizeMb { get; set; } = 25;
    public bool ReuseConnection { get; set; } = true;
    public bool IsDefault { get; set; }
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    public static ProviderProfile CreateGmailSmtpPreset() => new()
    {
        ProfileName = "Gmail SMTP (App Password)",
        ProviderType = ProviderType.Smtp,
        Host = "smtp.gmail.com",
        Port = 587,
        SecurityMode = SmtpSecurityMode.StartTls,
        AuthType = SmtpAuthType.BasicPassword,
        TimeoutSeconds = 30,
        DailyLimit = 500,
        SendIntervalMs = 2000,
        MaxAttachmentSizeMb = 25,
        ReuseConnection = true
    };

    public static ProviderProfile CreateOutlookSmtpPreset() => new()
    {
        ProfileName = "Outlook / Microsoft 365 SMTP",
        ProviderType = ProviderType.Smtp,
        Host = "smtp.office365.com",
        Port = 587,
        SecurityMode = SmtpSecurityMode.StartTls,
        AuthType = SmtpAuthType.BasicPassword,
        TimeoutSeconds = 30,
        DailyLimit = 500,
        SendIntervalMs = 1500,
        MaxAttachmentSizeMb = 25,
        ReuseConnection = true
    };

    public static ProviderProfile CreateGmailApiPreset() => new()
    {
        ProfileName = "Gmail API (OAuth 2.0)",
        ProviderType = ProviderType.GmailApi,
        Host = "gmail.googleapis.com",
        Port = 443,
        SecurityMode = SmtpSecurityMode.SslTls,
        AuthType = SmtpAuthType.XOAuth2,
        TimeoutSeconds = 30,
        DailyLimit = 500,
        SendIntervalMs = 1500,
        MaxAttachmentSizeMb = 25,
        ReuseConnection = true
    };

    public static ProviderProfile CreateMockPreset() => new()
    {
        ProfileName = "Mock Provider (Safe Testing)",
        ProviderType = ProviderType.Mock,
        EmailAddress = "sender@example.local",
        DisplayName = "Studio Test Sender",
        Host = "mock.local",
        Port = 25,
        SecurityMode = SmtpSecurityMode.None,
        AuthType = SmtpAuthType.None,
        TimeoutSeconds = 10,
        DailyLimit = 100000,
        SendIntervalMs = 0,
        MaxAttachmentSizeMb = 25,
        ReuseConnection = true
    };
}
