using Dapper;
using EmailAutomationStudio.Core.Models;
using System.Text.Json;

namespace EmailAutomationStudio.Infrastructure.Persistence;

public sealed class SqliteSchemaInitializer
{
    private readonly SqliteConnectionFactory _factory;

    public SqliteSchemaInitializer(SqliteConnectionFactory factory)
    {
        _factory = factory;
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        const string ddl = """
            CREATE TABLE IF NOT EXISTS Recipients (
                Id TEXT PRIMARY KEY,
                EmailAddress TEXT NOT NULL,
                NormalizedEmail TEXT NOT NULL UNIQUE,
                CustomerName TEXT NULL,
                CompanyName TEXT NULL,
                Department TEXT NULL,
                Position TEXT NULL,
                PhoneNumber TEXT NULL,
                Country TEXT NULL,
                GroupName TEXT NULL,
                Notes TEXT NULL,
                CustomFieldsJson TEXT NOT NULL DEFAULT '{}',
                OverrideSubject TEXT NULL,
                OverrideBody TEXT NULL,
                AttachmentPathsJson TEXT NOT NULL DEFAULT '[]',
                SourceWorksheet TEXT NULL,
                SourceRow INTEGER NULL,
                SourceColumn TEXT NULL,
                CreatedAt TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_Recipients_GroupName ON Recipients(GroupName);
            CREATE INDEX IF NOT EXISTS IX_Recipients_Country ON Recipients(Country);
            CREATE INDEX IF NOT EXISTS IX_Recipients_CompanyName ON Recipients(CompanyName);

            CREATE TABLE IF NOT EXISTS SuppressionList (
                Id TEXT PRIMARY KEY,
                NormalizedEmail TEXT NOT NULL UNIQUE,
                Reason TEXT NOT NULL,
                Source TEXT NOT NULL,
                CreatedAt TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS EmailTemplates (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                Subject TEXT NOT NULL,
                BodyHtml TEXT NOT NULL,
                BodyText TEXT NOT NULL,
                IsHtml INTEGER NOT NULL,
                Signature TEXT NOT NULL,
                FallbackValuesJson TEXT NOT NULL DEFAULT '{}',
                UpdatedAt TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS ProviderProfiles (
                Id TEXT PRIMARY KEY,
                ProfileName TEXT NOT NULL,
                ProviderType INTEGER NOT NULL,
                EmailAddress TEXT NOT NULL,
                DisplayName TEXT NOT NULL,
                ReplyTo TEXT NOT NULL,
                Host TEXT NOT NULL,
                Port INTEGER NOT NULL,
                Username TEXT NOT NULL,
                EncryptedSecret TEXT NOT NULL,
                AuthType INTEGER NOT NULL,
                SecurityMode INTEGER NOT NULL,
                TimeoutSeconds INTEGER NOT NULL,
                DailyLimit INTEGER NOT NULL,
                SendIntervalMs INTEGER NOT NULL,
                MaxTransientRetries INTEGER NOT NULL,
                MaxAttachmentSizeMb INTEGER NOT NULL,
                ReuseConnection INTEGER NOT NULL,
                IsDefault INTEGER NOT NULL,
                UpdatedAt TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Campaigns (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                TemplateId TEXT NULL,
                ProfileId TEXT NOT NULL,
                SenderName TEXT NOT NULL,
                SenderEmail TEXT NOT NULL,
                ReplyTo TEXT NOT NULL,
                SubjectSnapshot TEXT NOT NULL,
                BodyHtmlSnapshot TEXT NOT NULL,
                BodyTextSnapshot TEXT NOT NULL,
                IsHtml INTEGER NOT NULL,
                SignatureSnapshot TEXT NOT NULL,
                GlobalAttachmentsJson TEXT NOT NULL DEFAULT '[]',
                FallbackValuesJson TEXT NOT NULL DEFAULT '{}',
                Status INTEGER NOT NULL,
                StopReason TEXT NULL,
                IsDryRun INTEGER NOT NULL,
                SendIntervalMs INTEGER NOT NULL,
                MaxBatchLimit INTEGER NOT NULL,
                CreatedAt TEXT NOT NULL,
                StartedAt TEXT NULL,
                CompletedAt TEXT NULL
            );

            CREATE TABLE IF NOT EXISTS CampaignItems (
                Id TEXT PRIMARY KEY,
                CampaignId TEXT NOT NULL,
                RecipientId TEXT NOT NULL,
                RecipientEmail TEXT NOT NULL,
                Status INTEGER NOT NULL,
                AttemptCount INTEGER NOT NULL DEFAULT 0,
                LastSmtpCode TEXT NULL,
                LastErrorCategory INTEGER NOT NULL DEFAULT 0,
                LastErrorMessage TEXT NULL,
                ProviderMessageId TEXT NULL,
                IsUnknownConfirmedForRetry INTEGER NOT NULL DEFAULT 0,
                SentAt TEXT NULL,
                UpdatedAt TEXT NOT NULL,
                UNIQUE(CampaignId, RecipientId),
                FOREIGN KEY(CampaignId) REFERENCES Campaigns(Id) ON DELETE CASCADE
            );

            CREATE INDEX IF NOT EXISTS IX_CampaignItems_CampaignStatus ON CampaignItems(CampaignId, Status);

            CREATE TABLE IF NOT EXISTS CampaignLogs (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                CampaignId TEXT NOT NULL,
                RecipientId TEXT NULL,
                RecipientEmail TEXT NULL,
                Level TEXT NOT NULL,
                EventType TEXT NOT NULL,
                Status INTEGER NULL,
                SmtpCode TEXT NULL,
                Message TEXT NOT NULL,
                CreatedAt TEXT NOT NULL
            );

            CREATE INDEX IF NOT EXISTS IX_CampaignLogs_CampaignId ON CampaignLogs(CampaignId);
            """;

        await conn.ExecuteAsync(new CommandDefinition(ddl, cancellationToken: cancellationToken)).ConfigureAwait(false);

        // Seed default template and safe Mock profile if empty
        var templateCount = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition("SELECT COUNT(1) FROM EmailTemplates;", cancellationToken: cancellationToken)).ConfigureAwait(false);
        if (templateCount == 0)
        {
            var defaultTpl = new EmailTemplate();
            await conn.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO EmailTemplates (Id, Name, Subject, BodyHtml, BodyText, IsHtml, Signature, FallbackValuesJson, UpdatedAt)
                VALUES (@Id, @Name, @Subject, @BodyHtml, @BodyText, @IsHtml, @Signature, @FallbackValuesJson, @UpdatedAt);
                """,
                new
                {
                    defaultTpl.Id,
                    defaultTpl.Name,
                    defaultTpl.Subject,
                    defaultTpl.BodyHtml,
                    defaultTpl.BodyText,
                    IsHtml = defaultTpl.IsHtml ? 1 : 0,
                    defaultTpl.Signature,
                    FallbackValuesJson = JsonSerializer.Serialize(defaultTpl.FallbackValues),
                    UpdatedAt = defaultTpl.UpdatedAt.ToString("O")
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        var profileCount = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition("SELECT COUNT(1) FROM ProviderProfiles;", cancellationToken: cancellationToken)).ConfigureAwait(false);
        if (profileCount == 0)
        {
            var mockProfile = ProviderProfile.CreateMockPreset();
            mockProfile.IsDefault = true;
            await conn.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO ProviderProfiles
                (Id, ProfileName, ProviderType, EmailAddress, DisplayName, ReplyTo, Host, Port, Username, EncryptedSecret, AuthType, SecurityMode, TimeoutSeconds, DailyLimit, SendIntervalMs, MaxTransientRetries, MaxAttachmentSizeMb, ReuseConnection, IsDefault, UpdatedAt)
                VALUES
                (@Id, @ProfileName, @ProviderType, @EmailAddress, @DisplayName, @ReplyTo, @Host, @Port, @Username, @EncryptedSecret, @AuthType, @SecurityMode, @TimeoutSeconds, @DailyLimit, @SendIntervalMs, @MaxTransientRetries, @MaxAttachmentSizeMb, @ReuseConnection, @IsDefault, @UpdatedAt);
                """,
                new
                {
                    mockProfile.Id,
                    mockProfile.ProfileName,
                    ProviderType = (int)mockProfile.ProviderType,
                    mockProfile.EmailAddress,
                    mockProfile.DisplayName,
                    mockProfile.ReplyTo,
                    mockProfile.Host,
                    mockProfile.Port,
                    mockProfile.Username,
                    mockProfile.EncryptedSecret,
                    AuthType = (int)mockProfile.AuthType,
                    SecurityMode = (int)mockProfile.SecurityMode,
                    mockProfile.TimeoutSeconds,
                    mockProfile.DailyLimit,
                    mockProfile.SendIntervalMs,
                    mockProfile.MaxTransientRetries,
                    mockProfile.MaxAttachmentSizeMb,
                    ReuseConnection = mockProfile.ReuseConnection ? 1 : 0,
                    IsDefault = 1,
                    UpdatedAt = mockProfile.UpdatedAt.ToString("O")
                },
                cancellationToken: cancellationToken)).ConfigureAwait(false);
        }
    }
}
