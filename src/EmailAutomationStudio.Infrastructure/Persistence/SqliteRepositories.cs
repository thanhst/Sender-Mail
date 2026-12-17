using System.Text.Json;
using Dapper;
using EmailAutomationStudio.Core.Abstractions;
using EmailAutomationStudio.Core.Models;
using EmailAutomationStudio.Core.Services;
using EmailAutomationStudio.Infrastructure.Security;

namespace EmailAutomationStudio.Infrastructure.Persistence;

public sealed class SqliteRecipientRepository : IRecipientRepository
{
    private readonly SqliteConnectionFactory _factory;

    public SqliteRecipientRepository(SqliteConnectionFactory factory)
    {
        _factory = factory;
    }

    public async Task<IReadOnlyList<Recipient>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT r.*,
                   CASE WHEN s.NormalizedEmail IS NOT NULL THEN 1 ELSE 0 END AS IsSuppressedFlag,
                   (SELECT ci.Status FROM CampaignItems ci WHERE ci.RecipientId = r.Id ORDER BY ci.UpdatedAt DESC LIMIT 1) AS LastSendStatusInt
            FROM Recipients r
            LEFT JOIN SuppressionList s ON s.NormalizedEmail = r.NormalizedEmail
            ORDER BY r.CreatedAt DESC;
            """;

        var rows = await conn.QueryAsync<RecipientRow>(new CommandDefinition(sql, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(MapRecipient).ToList();
    }

    public async Task UpsertAsync(Recipient recipient, CancellationToken cancellationToken = default) =>
        await UpsertManyAsync(new[] { recipient }, cancellationToken).ConfigureAwait(false);

    public async Task UpsertManyAsync(IEnumerable<Recipient> recipients, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        const string sql = """
            INSERT INTO Recipients
            (Id, EmailAddress, NormalizedEmail, CustomerName, CompanyName, Department, Position, PhoneNumber, Country, GroupName, Notes, CustomFieldsJson, OverrideSubject, OverrideBody, AttachmentPathsJson, SourceWorksheet, SourceRow, SourceColumn, CreatedAt, UpdatedAt)
            VALUES
            (@Id, @EmailAddress, @NormalizedEmail, @CustomerName, @CompanyName, @Department, @Position, @PhoneNumber, @Country, @GroupName, @Notes, @CustomFieldsJson, @OverrideSubject, @OverrideBody, @AttachmentPathsJson, @SourceWorksheet, @SourceRow, @SourceColumn, @CreatedAt, @UpdatedAt)
            ON CONFLICT(NormalizedEmail) DO UPDATE SET
                EmailAddress = excluded.EmailAddress,
                CustomerName = COALESCE(NULLIF(excluded.CustomerName, ''), Recipients.CustomerName),
                CompanyName = COALESCE(NULLIF(excluded.CompanyName, ''), Recipients.CompanyName),
                Department = COALESCE(NULLIF(excluded.Department, ''), Recipients.Department),
                Position = COALESCE(NULLIF(excluded.Position, ''), Recipients.Position),
                PhoneNumber = COALESCE(NULLIF(excluded.PhoneNumber, ''), Recipients.PhoneNumber),
                Country = COALESCE(NULLIF(excluded.Country, ''), Recipients.Country),
                GroupName = COALESCE(NULLIF(excluded.GroupName, ''), Recipients.GroupName),
                Notes = COALESCE(NULLIF(excluded.Notes, ''), Recipients.Notes),
                CustomFieldsJson = excluded.CustomFieldsJson,
                OverrideSubject = excluded.OverrideSubject,
                OverrideBody = excluded.OverrideBody,
                AttachmentPathsJson = excluded.AttachmentPathsJson,
                SourceWorksheet = COALESCE(excluded.SourceWorksheet, Recipients.SourceWorksheet),
                SourceRow = COALESCE(excluded.SourceRow, Recipients.SourceRow),
                SourceColumn = COALESCE(excluded.SourceColumn, Recipients.SourceColumn),
                UpdatedAt = excluded.UpdatedAt;
            """;

        foreach (var r in recipients)
        {
            var normalized = EmailValidator.Normalize(r.EmailAddress);
            if (string.IsNullOrEmpty(normalized))
            {
                continue;
            }

            r.NormalizedEmail = normalized;
            r.UpdatedAt = DateTimeOffset.UtcNow;

            await conn.ExecuteAsync(new CommandDefinition(sql, new
            {
                r.Id,
                r.EmailAddress,
                r.NormalizedEmail,
                r.CustomerName,
                r.CompanyName,
                r.Department,
                r.Position,
                r.PhoneNumber,
                r.Country,
                r.GroupName,
                r.Notes,
                CustomFieldsJson = JsonSerializer.Serialize(r.CustomFields),
                r.OverrideSubject,
                r.OverrideBody,
                AttachmentPathsJson = JsonSerializer.Serialize(r.AttachmentPaths),
                r.SourceWorksheet,
                r.SourceRow,
                r.SourceColumn,
                CreatedAt = r.CreatedAt.ToString("O"),
                UpdatedAt = r.UpdatedAt.ToString("O")
            }, transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteManyAsync(IEnumerable<string> recipientIds, CancellationToken cancellationToken = default)
    {
        var ids = recipientIds.Where(id => !string.IsNullOrWhiteSpace(id)).Distinct().ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = "DELETE FROM Recipients WHERE Id = @Id;";
        foreach (var id in ids)
        {
            await conn.ExecuteAsync(new CommandDefinition(sql, new { Id = id }, transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<SuppressionEntry>> GetSuppressionListAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<SuppressionRow>(
            new CommandDefinition("SELECT Id, NormalizedEmail, Reason, Source, CreatedAt FROM SuppressionList ORDER BY CreatedAt DESC;", cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(r => new SuppressionEntry
        {
            Id = r.Id,
            NormalizedEmail = r.NormalizedEmail,
            Reason = r.Reason,
            Source = r.Source,
            CreatedAt = DateTimeOffset.Parse(r.CreatedAt)
        }).ToList();
    }

    public async Task<bool> IsSuppressedAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalized = EmailValidator.Normalize(email);
        if (string.IsNullOrEmpty(normalized))
        {
            return false;
        }

        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var count = await conn.ExecuteScalarAsync<int>(
            new CommandDefinition("SELECT COUNT(1) FROM SuppressionList WHERE NormalizedEmail = @Email;", new { Email = normalized }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return count > 0;
    }

    public async Task AddSuppressionAsync(SuppressionEntry entry, CancellationToken cancellationToken = default)
    {
        entry.NormalizedEmail = EmailValidator.Normalize(entry.NormalizedEmail);
        if (string.IsNullOrEmpty(entry.NormalizedEmail))
        {
            return;
        }

        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO SuppressionList (Id, NormalizedEmail, Reason, Source, CreatedAt)
            VALUES (@Id, @NormalizedEmail, @Reason, @Source, @CreatedAt)
            ON CONFLICT(NormalizedEmail) DO UPDATE SET Reason = excluded.Reason, Source = excluded.Source;
            """,
            new
            {
                entry.Id,
                entry.NormalizedEmail,
                entry.Reason,
                entry.Source,
                CreatedAt = entry.CreatedAt.ToString("O")
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task RemoveSuppressionAsync(string normalizedEmail, CancellationToken cancellationToken = default)
    {
        var normalized = EmailValidator.Normalize(normalizedEmail);
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM SuppressionList WHERE NormalizedEmail = @Email;",
            new { Email = normalized },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private static Recipient MapRecipient(RecipientRow row) => new()
    {
        Id = row.Id,
        EmailAddress = row.EmailAddress,
        NormalizedEmail = row.NormalizedEmail,
        CustomerName = row.CustomerName,
        CompanyName = row.CompanyName,
        Department = row.Department,
        Position = row.Position,
        PhoneNumber = row.PhoneNumber,
        Country = row.Country,
        GroupName = row.GroupName,
        Notes = row.Notes,
        CustomFields = JsonSerializer.Deserialize<Dictionary<string, string>>(row.CustomFieldsJson) ?? new(StringComparer.OrdinalIgnoreCase),
        OverrideSubject = row.OverrideSubject,
        OverrideBody = row.OverrideBody,
        AttachmentPaths = JsonSerializer.Deserialize<List<string>>(row.AttachmentPathsJson) ?? new(),
        SourceWorksheet = row.SourceWorksheet,
        SourceRow = row.SourceRow,
        SourceColumn = row.SourceColumn,
        IsSuppressed = row.IsSuppressedFlag == 1,
        LastSendStatus = row.LastSendStatusInt.HasValue ? (CampaignItemStatus)row.LastSendStatusInt.Value : null,
        CreatedAt = DateTimeOffset.Parse(row.CreatedAt),
        UpdatedAt = DateTimeOffset.Parse(row.UpdatedAt)
    };

    private sealed class RecipientRow
    {
        public string Id { get; set; } = string.Empty;
        public string EmailAddress { get; set; } = string.Empty;
        public string NormalizedEmail { get; set; } = string.Empty;
        public string? CustomerName { get; set; }
        public string? CompanyName { get; set; }
        public string? Department { get; set; }
        public string? Position { get; set; }
        public string? PhoneNumber { get; set; }
        public string? Country { get; set; }
        public string? GroupName { get; set; }
        public string? Notes { get; set; }
        public string CustomFieldsJson { get; set; } = "{}";
        public string? OverrideSubject { get; set; }
        public string? OverrideBody { get; set; }
        public string AttachmentPathsJson { get; set; } = "[]";
        public string? SourceWorksheet { get; set; }
        public int? SourceRow { get; set; }
        public string? SourceColumn { get; set; }
        public int IsSuppressedFlag { get; set; }
        public int? LastSendStatusInt { get; set; }
        public string CreatedAt { get; set; } = string.Empty;
        public string UpdatedAt { get; set; } = string.Empty;
    }

    private sealed class SuppressionRow
    {
        public string Id { get; set; } = string.Empty;
        public string NormalizedEmail { get; set; } = string.Empty;
        public string Reason { get; set; } = string.Empty;
        public string Source { get; set; } = string.Empty;
        public string CreatedAt { get; set; } = string.Empty;
    }
}

public sealed class SqliteTemplateRepository : ITemplateRepository
{
    private readonly SqliteConnectionFactory _factory;

    public SqliteTemplateRepository(SqliteConnectionFactory factory) => _factory = factory;

    public async Task<IReadOnlyList<EmailTemplate>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<TemplateRow>(
            new CommandDefinition("SELECT * FROM EmailTemplates ORDER BY UpdatedAt DESC;", cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(r => new EmailTemplate
        {
            Id = r.Id,
            Name = r.Name,
            Subject = r.Subject,
            BodyHtml = r.BodyHtml,
            BodyText = r.BodyText,
            IsHtml = r.IsHtml == 1,
            Signature = r.Signature,
            FallbackValues = JsonSerializer.Deserialize<Dictionary<string, string>>(r.FallbackValuesJson) ?? new(StringComparer.OrdinalIgnoreCase),
            UpdatedAt = DateTimeOffset.Parse(r.UpdatedAt)
        }).ToList();
    }

    public async Task UpsertAsync(EmailTemplate template, CancellationToken cancellationToken = default)
    {
        template.UpdatedAt = DateTimeOffset.UtcNow;
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO EmailTemplates (Id, Name, Subject, BodyHtml, BodyText, IsHtml, Signature, FallbackValuesJson, UpdatedAt)
            VALUES (@Id, @Name, @Subject, @BodyHtml, @BodyText, @IsHtml, @Signature, @FallbackValuesJson, @UpdatedAt)
            ON CONFLICT(Id) DO UPDATE SET
                Name = excluded.Name,
                Subject = excluded.Subject,
                BodyHtml = excluded.BodyHtml,
                BodyText = excluded.BodyText,
                IsHtml = excluded.IsHtml,
                Signature = excluded.Signature,
                FallbackValuesJson = excluded.FallbackValuesJson,
                UpdatedAt = excluded.UpdatedAt;
            """,
            new
            {
                template.Id,
                template.Name,
                template.Subject,
                template.BodyHtml,
                template.BodyText,
                IsHtml = template.IsHtml ? 1 : 0,
                template.Signature,
                FallbackValuesJson = JsonSerializer.Serialize(template.FallbackValues),
                UpdatedAt = template.UpdatedAt.ToString("O")
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string templateId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            "DELETE FROM EmailTemplates WHERE Id = @Id;",
            new { Id = templateId },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private sealed class TemplateRow
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string Subject { get; set; } = string.Empty;
        public string BodyHtml { get; set; } = string.Empty;
        public string BodyText { get; set; } = string.Empty;
        public int IsHtml { get; set; }
        public string Signature { get; set; } = string.Empty;
        public string FallbackValuesJson { get; set; } = "{}";
        public string UpdatedAt { get; set; } = string.Empty;
    }
}

public sealed class SqliteProfileRepository : IProfileRepository
{
    private readonly SqliteConnectionFactory _factory;
    private readonly ISecretStore _secretStore;

    public SqliteProfileRepository(SqliteConnectionFactory factory, ISecretStore secretStore)
    {
        _factory = factory;
        _secretStore = secretStore;
    }

    public async Task<IReadOnlyList<ProviderProfile>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<ProfileRow>(
            new CommandDefinition("SELECT * FROM ProviderProfiles ORDER BY IsDefault DESC, UpdatedAt DESC;", cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(Map).ToList();
    }

    public async Task<ProviderProfile?> GetByIdAsync(string profileId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<ProfileRow>(
            new CommandDefinition("SELECT * FROM ProviderProfiles WHERE Id = @Id;", new { Id = profileId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return row is null ? null : Map(row);
    }

    public async Task UpsertAsync(ProviderProfile profile, CancellationToken cancellationToken = default)
    {
        profile.UpdatedAt = DateTimeOffset.UtcNow;
        if (!string.IsNullOrEmpty(profile.EncryptedSecret) && !_secretStore.IsProtectedPayload(profile.EncryptedSecret))
        {
            profile.EncryptedSecret = _secretStore.Protect(profile.EncryptedSecret);
        }

        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        if (profile.IsDefault)
        {
            await conn.ExecuteAsync(new CommandDefinition("UPDATE ProviderProfiles SET IsDefault = 0;", transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO ProviderProfiles
            (Id, ProfileName, ProviderType, EmailAddress, DisplayName, ReplyTo, Host, Port, Username, EncryptedSecret, AuthType, SecurityMode, TimeoutSeconds, DailyLimit, SendIntervalMs, MaxTransientRetries, MaxAttachmentSizeMb, ReuseConnection, IsDefault, UpdatedAt)
            VALUES
            (@Id, @ProfileName, @ProviderType, @EmailAddress, @DisplayName, @ReplyTo, @Host, @Port, @Username, @EncryptedSecret, @AuthType, @SecurityMode, @TimeoutSeconds, @DailyLimit, @SendIntervalMs, @MaxTransientRetries, @MaxAttachmentSizeMb, @ReuseConnection, @IsDefault, @UpdatedAt)
            ON CONFLICT(Id) DO UPDATE SET
                ProfileName = excluded.ProfileName,
                ProviderType = excluded.ProviderType,
                EmailAddress = excluded.EmailAddress,
                DisplayName = excluded.DisplayName,
                ReplyTo = excluded.ReplyTo,
                Host = excluded.Host,
                Port = excluded.Port,
                Username = excluded.Username,
                EncryptedSecret = excluded.EncryptedSecret,
                AuthType = excluded.AuthType,
                SecurityMode = excluded.SecurityMode,
                TimeoutSeconds = excluded.TimeoutSeconds,
                DailyLimit = excluded.DailyLimit,
                SendIntervalMs = excluded.SendIntervalMs,
                MaxTransientRetries = excluded.MaxTransientRetries,
                MaxAttachmentSizeMb = excluded.MaxAttachmentSizeMb,
                ReuseConnection = excluded.ReuseConnection,
                IsDefault = excluded.IsDefault,
                UpdatedAt = excluded.UpdatedAt;
            """,
            new
            {
                profile.Id,
                profile.ProfileName,
                ProviderType = (int)profile.ProviderType,
                profile.EmailAddress,
                profile.DisplayName,
                profile.ReplyTo,
                profile.Host,
                profile.Port,
                profile.Username,
                profile.EncryptedSecret,
                AuthType = (int)profile.AuthType,
                SecurityMode = (int)profile.SecurityMode,
                profile.TimeoutSeconds,
                profile.DailyLimit,
                profile.SendIntervalMs,
                profile.MaxTransientRetries,
                profile.MaxAttachmentSizeMb,
                ReuseConnection = profile.ReuseConnection ? 1 : 0,
                IsDefault = profile.IsDefault ? 1 : 0,
                UpdatedAt = profile.UpdatedAt.ToString("O")
            },
            transaction: tx,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task DeleteAsync(string profileId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition("DELETE FROM ProviderProfiles WHERE Id = @Id;", new { Id = profileId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    private static ProviderProfile Map(ProfileRow r) => new()
    {
        Id = r.Id,
        ProfileName = r.ProfileName,
        ProviderType = (ProviderType)r.ProviderType,
        EmailAddress = r.EmailAddress,
        DisplayName = r.DisplayName,
        ReplyTo = r.ReplyTo,
        Host = r.Host,
        Port = r.Port,
        Username = r.Username,
        EncryptedSecret = r.EncryptedSecret,
        AuthType = (SmtpAuthType)r.AuthType,
        SecurityMode = (SmtpSecurityMode)r.SecurityMode,
        TimeoutSeconds = r.TimeoutSeconds,
        DailyLimit = r.DailyLimit,
        SendIntervalMs = r.SendIntervalMs,
        MaxTransientRetries = r.MaxTransientRetries,
        MaxAttachmentSizeMb = r.MaxAttachmentSizeMb,
        ReuseConnection = r.ReuseConnection == 1,
        IsDefault = r.IsDefault == 1,
        UpdatedAt = DateTimeOffset.Parse(r.UpdatedAt)
    };

    private sealed class ProfileRow
    {
        public string Id { get; set; } = string.Empty;
        public string ProfileName { get; set; } = string.Empty;
        public int ProviderType { get; set; }
        public string EmailAddress { get; set; } = string.Empty;
        public string DisplayName { get; set; } = string.Empty;
        public string ReplyTo { get; set; } = string.Empty;
        public string Host { get; set; } = string.Empty;
        public int Port { get; set; }
        public string Username { get; set; } = string.Empty;
        public string EncryptedSecret { get; set; } = string.Empty;
        public int AuthType { get; set; }
        public int SecurityMode { get; set; }
        public int TimeoutSeconds { get; set; }
        public int DailyLimit { get; set; }
        public int SendIntervalMs { get; set; }
        public int MaxTransientRetries { get; set; }
        public int MaxAttachmentSizeMb { get; set; }
        public int ReuseConnection { get; set; }
        public int IsDefault { get; set; }
        public string UpdatedAt { get; set; } = string.Empty;
    }
}

public sealed class SqliteCampaignQueueStore : ICampaignQueueStore
{
    private readonly SqliteConnectionFactory _factory;

    public SqliteCampaignQueueStore(SqliteConnectionFactory factory) => _factory = factory;

    public async Task CreateCampaignWithItemsAsync(Campaign campaign, IEnumerable<CampaignItem> items, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);

        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO Campaigns
            (Id, Name, TemplateId, ProfileId, SenderName, SenderEmail, ReplyTo, SubjectSnapshot, BodyHtmlSnapshot, BodyTextSnapshot, IsHtml, SignatureSnapshot, GlobalAttachmentsJson, FallbackValuesJson, Status, StopReason, IsDryRun, SendIntervalMs, MaxBatchLimit, CreatedAt, StartedAt, CompletedAt)
            VALUES
            (@Id, @Name, @TemplateId, @ProfileId, @SenderName, @SenderEmail, @ReplyTo, @SubjectSnapshot, @BodyHtmlSnapshot, @BodyTextSnapshot, @IsHtml, @SignatureSnapshot, @GlobalAttachmentsJson, @FallbackValuesJson, @Status, @StopReason, @IsDryRun, @SendIntervalMs, @MaxBatchLimit, @CreatedAt, @StartedAt, @CompletedAt);
            """,
            new
            {
                campaign.Id,
                campaign.Name,
                campaign.TemplateId,
                campaign.ProfileId,
                campaign.SenderName,
                campaign.SenderEmail,
                campaign.ReplyTo,
                campaign.SubjectSnapshot,
                campaign.BodyHtmlSnapshot,
                campaign.BodyTextSnapshot,
                IsHtml = campaign.IsHtml ? 1 : 0,
                campaign.SignatureSnapshot,
                GlobalAttachmentsJson = JsonSerializer.Serialize(campaign.GlobalAttachments),
                FallbackValuesJson = JsonSerializer.Serialize(campaign.FallbackValues),
                Status = (int)campaign.Status,
                campaign.StopReason,
                IsDryRun = campaign.IsDryRun ? 1 : 0,
                campaign.SendIntervalMs,
                campaign.MaxBatchLimit,
                CreatedAt = campaign.CreatedAt.ToString("O"),
                StartedAt = campaign.StartedAt?.ToString("O"),
                CompletedAt = campaign.CompletedAt?.ToString("O")
            },
            transaction: tx,
            cancellationToken: cancellationToken)).ConfigureAwait(false);

        const string itemSql = """
            INSERT OR IGNORE INTO CampaignItems
            (Id, CampaignId, RecipientId, RecipientEmail, Status, AttemptCount, LastSmtpCode, LastErrorCategory, LastErrorMessage, ProviderMessageId, IsUnknownConfirmedForRetry, SentAt, UpdatedAt)
            VALUES
            (@Id, @CampaignId, @RecipientId, @RecipientEmail, @Status, @AttemptCount, @LastSmtpCode, @LastErrorCategory, @LastErrorMessage, @ProviderMessageId, @IsUnknownConfirmedForRetry, @SentAt, @UpdatedAt);
            """;

        foreach (var item in items)
        {
            await conn.ExecuteAsync(new CommandDefinition(itemSql, new
            {
                item.Id,
                item.CampaignId,
                item.RecipientId,
                item.RecipientEmail,
                Status = (int)item.Status,
                item.AttemptCount,
                item.LastSmtpCode,
                LastErrorCategory = (int)item.LastErrorCategory,
                item.LastErrorMessage,
                item.ProviderMessageId,
                IsUnknownConfirmedForRetry = item.IsUnknownConfirmedForRetry ? 1 : 0,
                SentAt = item.SentAt?.ToString("O"),
                UpdatedAt = item.UpdatedAt.ToString("O")
            }, transaction: tx, cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<Campaign?> GetCampaignAsync(string campaignId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var row = await conn.QuerySingleOrDefaultAsync<CampaignRow>(
            new CommandDefinition("SELECT * FROM Campaigns WHERE Id = @Id;", new { Id = campaignId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return row is null ? null : MapCampaign(row);
    }

    public async Task<IReadOnlyList<Campaign>> GetAllCampaignsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<CampaignRow>(
            new CommandDefinition("SELECT * FROM Campaigns ORDER BY CreatedAt DESC;", cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(MapCampaign).ToList();
    }

    public async Task<IReadOnlyList<CampaignItem>> GetCampaignItemsAsync(string campaignId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<CampaignItemRow>(
            new CommandDefinition("SELECT * FROM CampaignItems WHERE CampaignId = @CampaignId ORDER BY UpdatedAt ASC;", new { CampaignId = campaignId }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(MapItem).ToList();
    }

    public async Task<IReadOnlyList<CampaignItem>> GetResumableItemsAsync(string campaignId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        const string sql = """
            SELECT * FROM CampaignItems
            WHERE CampaignId = @CampaignId
              AND (Status = @Pending OR (Status = @Unknown AND IsUnknownConfirmedForRetry = 1))
            ORDER BY RowId ASC;
            """;
        var rows = await conn.QueryAsync<CampaignItemRow>(new CommandDefinition(sql, new
        {
            CampaignId = campaignId,
            Pending = (int)CampaignItemStatus.Pending,
            Unknown = (int)CampaignItemStatus.Unknown
        }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(MapItem).ToList();
    }

    public async Task UpdateCampaignStatusAsync(string campaignId, CampaignStatus status, string? stopReason = null, DateTimeOffset? completedAt = null, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            """
            UPDATE Campaigns
            SET Status = @Status,
                StopReason = @StopReason,
                CompletedAt = COALESCE(@CompletedAt, CompletedAt)
            WHERE Id = @Id;
            """,
            new
            {
                Id = campaignId,
                Status = (int)status,
                StopReason = stopReason,
                CompletedAt = completedAt?.ToString("O")
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<bool> TryMarkItemSendingAsync(string campaignId, string itemId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var affected = await conn.ExecuteAsync(new CommandDefinition(
            """
            UPDATE CampaignItems
            SET Status = @Sending,
                UpdatedAt = @Now
            WHERE Id = @Id
              AND CampaignId = @CampaignId
              AND (Status = @Pending OR (Status = @Unknown AND IsUnknownConfirmedForRetry = 1));
            """,
            new
            {
                Id = itemId,
                CampaignId = campaignId,
                Sending = (int)CampaignItemStatus.Sending,
                Pending = (int)CampaignItemStatus.Pending,
                Unknown = (int)CampaignItemStatus.Unknown,
                Now = DateTimeOffset.UtcNow.ToString("O")
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return affected == 1;
    }

    public async Task UpdateItemOutcomeAsync(CampaignItem item, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            """
            UPDATE CampaignItems
            SET Status = @Status,
                AttemptCount = @AttemptCount,
                LastSmtpCode = @LastSmtpCode,
                LastErrorCategory = @LastErrorCategory,
                LastErrorMessage = @LastErrorMessage,
                ProviderMessageId = @ProviderMessageId,
                IsUnknownConfirmedForRetry = @IsUnknownConfirmedForRetry,
                SentAt = @SentAt,
                UpdatedAt = @UpdatedAt
            WHERE Id = @Id AND CampaignId = @CampaignId;
            """,
            new
            {
                item.Id,
                item.CampaignId,
                Status = (int)item.Status,
                item.AttemptCount,
                item.LastSmtpCode,
                LastErrorCategory = (int)item.LastErrorCategory,
                item.LastErrorMessage,
                item.ProviderMessageId,
                IsUnknownConfirmedForRetry = item.IsUnknownConfirmedForRetry ? 1 : 0,
                SentAt = item.SentAt?.ToString("O"),
                UpdatedAt = item.UpdatedAt.ToString("O")
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task ConfirmUnknownItemsForRetryAsync(string campaignId, IEnumerable<string> itemIds, CancellationToken cancellationToken = default)
    {
        var ids = itemIds.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray();
        if (ids.Length == 0)
        {
            return;
        }

        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using var tx = await conn.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        foreach (var id in ids)
        {
            await conn.ExecuteAsync(new CommandDefinition(
                """
                UPDATE CampaignItems
                SET IsUnknownConfirmedForRetry = 1, UpdatedAt = @Now
                WHERE Id = @Id AND CampaignId = @CampaignId AND Status = @Unknown;
                """,
                new
                {
                    Id = id,
                    CampaignId = campaignId,
                    Unknown = (int)CampaignItemStatus.Unknown,
                    Now = DateTimeOffset.UtcNow.ToString("O")
                },
                transaction: tx,
                cancellationToken: cancellationToken)).ConfigureAwait(false);
        }

        await tx.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> RecoverOrphanedSendingItemsAsync(string campaignId, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return await conn.ExecuteAsync(new CommandDefinition(
            """
            UPDATE CampaignItems
            SET Status = @Unknown,
                LastErrorCategory = @Ambiguous,
                LastErrorMessage = 'Application terminated while item was in Sending state. Manual reconciliation required.',
                IsUnknownConfirmedForRetry = 0,
                UpdatedAt = @Now
            WHERE CampaignId = @CampaignId AND Status = @Sending;
            """,
            new
            {
                CampaignId = campaignId,
                Sending = (int)CampaignItemStatus.Sending,
                Unknown = (int)CampaignItemStatus.Unknown,
                Ambiguous = (int)SendErrorCategory.AmbiguousPostData,
                Now = DateTimeOffset.UtcNow.ToString("O")
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<Campaign>> GetInterruptedCampaignsAsync(CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var rows = await conn.QueryAsync<CampaignRow>(new CommandDefinition(
            """
            SELECT * FROM Campaigns
            WHERE Status IN (@Running, @Paused, @Stopped, @Halted)
            ORDER BY CreatedAt DESC;
            """,
            new
            {
                Running = (int)CampaignStatus.Running,
                Paused = (int)CampaignStatus.Paused,
                Stopped = (int)CampaignStatus.Stopped,
                Halted = (int)CampaignStatus.HaltedByCircuitBreaker
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(MapCampaign).ToList();
    }

    public async Task AppendLogAsync(CampaignLogEntry entry, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await conn.ExecuteAsync(new CommandDefinition(
            """
            INSERT INTO CampaignLogs (CampaignId, RecipientId, RecipientEmail, Level, EventType, Status, SmtpCode, Message, CreatedAt)
            VALUES (@CampaignId, @RecipientId, @RecipientEmail, @Level, @EventType, @Status, @SmtpCode, @Message, @CreatedAt);
            """,
            new
            {
                entry.CampaignId,
                entry.RecipientId,
                entry.RecipientEmail,
                entry.Level,
                entry.EventType,
                Status = entry.Status.HasValue ? (int?)entry.Status.Value : null,
                entry.SmtpCode,
                Message = SecretRedactor.Redact(entry.Message),
                CreatedAt = entry.CreatedAt.ToString("O")
            },
            cancellationToken: cancellationToken)).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<CampaignLogEntry>> GetLogsAsync(string? campaignId = null, int limit = 1000, CancellationToken cancellationToken = default)
    {
        await using var conn = await _factory.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        var sql = string.IsNullOrWhiteSpace(campaignId)
            ? "SELECT * FROM CampaignLogs ORDER BY Id DESC LIMIT @Limit;"
            : "SELECT * FROM CampaignLogs WHERE CampaignId = @CampaignId ORDER BY Id DESC LIMIT @Limit;";

        var rows = await conn.QueryAsync<LogRow>(
            new CommandDefinition(sql, new { CampaignId = campaignId, Limit = limit }, cancellationToken: cancellationToken)).ConfigureAwait(false);
        return rows.Select(r => new CampaignLogEntry
        {
            Id = r.Id,
            CampaignId = r.CampaignId,
            RecipientId = r.RecipientId,
            RecipientEmail = r.RecipientEmail,
            Level = r.Level,
            EventType = r.EventType,
            Status = r.Status.HasValue ? (CampaignItemStatus)r.Status.Value : null,
            SmtpCode = r.SmtpCode,
            Message = r.Message,
            CreatedAt = DateTimeOffset.Parse(r.CreatedAt)
        }).ToList();
    }

    private static Campaign MapCampaign(CampaignRow r) => new()
    {
        Id = r.Id,
        Name = r.Name,
        TemplateId = r.TemplateId,
        ProfileId = r.ProfileId,
        SenderName = r.SenderName,
        SenderEmail = r.SenderEmail,
        ReplyTo = r.ReplyTo,
        SubjectSnapshot = r.SubjectSnapshot,
        BodyHtmlSnapshot = r.BodyHtmlSnapshot,
        BodyTextSnapshot = r.BodyTextSnapshot,
        IsHtml = r.IsHtml == 1,
        SignatureSnapshot = r.SignatureSnapshot,
        GlobalAttachments = JsonSerializer.Deserialize<List<string>>(r.GlobalAttachmentsJson) ?? new(),
        FallbackValues = JsonSerializer.Deserialize<Dictionary<string, string>>(r.FallbackValuesJson) ?? new(StringComparer.OrdinalIgnoreCase),
        Status = (CampaignStatus)r.Status,
        StopReason = r.StopReason,
        IsDryRun = r.IsDryRun == 1,
        SendIntervalMs = r.SendIntervalMs,
        MaxBatchLimit = r.MaxBatchLimit,
        CreatedAt = DateTimeOffset.Parse(r.CreatedAt),
        StartedAt = string.IsNullOrWhiteSpace(r.StartedAt) ? null : DateTimeOffset.Parse(r.StartedAt),
        CompletedAt = string.IsNullOrWhiteSpace(r.CompletedAt) ? null : DateTimeOffset.Parse(r.CompletedAt)
    };

    private static CampaignItem MapItem(CampaignItemRow r) => new()
    {
        Id = r.Id,
        CampaignId = r.CampaignId,
        RecipientId = r.RecipientId,
        RecipientEmail = r.RecipientEmail,
        Status = (CampaignItemStatus)r.Status,
        AttemptCount = r.AttemptCount,
        LastSmtpCode = r.LastSmtpCode,
        LastErrorCategory = (SendErrorCategory)r.LastErrorCategory,
        LastErrorMessage = r.LastErrorMessage,
        ProviderMessageId = r.ProviderMessageId,
        IsUnknownConfirmedForRetry = r.IsUnknownConfirmedForRetry == 1,
        SentAt = string.IsNullOrWhiteSpace(r.SentAt) ? null : DateTimeOffset.Parse(r.SentAt),
        UpdatedAt = DateTimeOffset.Parse(r.UpdatedAt)
    };

    private sealed class CampaignRow
    {
        public string Id { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public string? TemplateId { get; set; }
        public string ProfileId { get; set; } = string.Empty;
        public string SenderName { get; set; } = string.Empty;
        public string SenderEmail { get; set; } = string.Empty;
        public string ReplyTo { get; set; } = string.Empty;
        public string SubjectSnapshot { get; set; } = string.Empty;
        public string BodyHtmlSnapshot { get; set; } = string.Empty;
        public string BodyTextSnapshot { get; set; } = string.Empty;
        public int IsHtml { get; set; }
        public string SignatureSnapshot { get; set; } = string.Empty;
        public string GlobalAttachmentsJson { get; set; } = "[]";
        public string FallbackValuesJson { get; set; } = "{}";
        public int Status { get; set; }
        public string? StopReason { get; set; }
        public int IsDryRun { get; set; }
        public int SendIntervalMs { get; set; }
        public int MaxBatchLimit { get; set; }
        public string CreatedAt { get; set; } = string.Empty;
        public string? StartedAt { get; set; }
        public string? CompletedAt { get; set; }
    }

    private sealed class CampaignItemRow
    {
        public string Id { get; set; } = string.Empty;
        public string CampaignId { get; set; } = string.Empty;
        public string RecipientId { get; set; } = string.Empty;
        public string RecipientEmail { get; set; } = string.Empty;
        public int Status { get; set; }
        public int AttemptCount { get; set; }
        public string? LastSmtpCode { get; set; }
        public int LastErrorCategory { get; set; }
        public string? LastErrorMessage { get; set; }
        public string? ProviderMessageId { get; set; }
        public int IsUnknownConfirmedForRetry { get; set; }
        public string? SentAt { get; set; }
        public string UpdatedAt { get; set; } = string.Empty;
    }

    private sealed class LogRow
    {
        public long Id { get; set; }
        public string CampaignId { get; set; } = string.Empty;
        public string? RecipientId { get; set; }
        public string? RecipientEmail { get; set; }
        public string Level { get; set; } = string.Empty;
        public string EventType { get; set; } = string.Empty;
        public int? Status { get; set; }
        public string? SmtpCode { get; set; }
        public string Message { get; set; } = string.Empty;
        public string CreatedAt { get; set; } = string.Empty;
    }
}
