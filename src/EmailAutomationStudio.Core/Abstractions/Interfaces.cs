using EmailAutomationStudio.Core.Models;

namespace EmailAutomationStudio.Core.Abstractions;

public interface IEmailProvider : IAsyncDisposable
{
    ProviderType ProviderType { get; }
    Task<ConnectionTestResult> TestConnectionAsync(ProviderProfile profile, CancellationToken cancellationToken = default);
    Task<SendResult> SendAsync(ProviderProfile profile, EmailMessageSpec message, CancellationToken cancellationToken = default);
    Task ResetSessionAsync(CancellationToken cancellationToken = default);
}

public interface IEmailProviderFactory
{
    IEmailProvider CreateProvider(ProviderType providerType);
}

public interface ISecretStore
{
    string Protect(string plainText);
    string Unprotect(string protectedPayload);
    bool IsProtectedPayload(string payload);
}

public interface IRecipientRepository
{
    Task<IReadOnlyList<Recipient>> GetAllAsync(CancellationToken cancellationToken = default);
    Task UpsertManyAsync(IEnumerable<Recipient> recipients, CancellationToken cancellationToken = default);
    Task UpsertAsync(Recipient recipient, CancellationToken cancellationToken = default);
    Task DeleteManyAsync(IEnumerable<string> recipientIds, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<SuppressionEntry>> GetSuppressionListAsync(CancellationToken cancellationToken = default);
    Task<bool> IsSuppressedAsync(string email, CancellationToken cancellationToken = default);
    Task AddSuppressionAsync(SuppressionEntry entry, CancellationToken cancellationToken = default);
    Task RemoveSuppressionAsync(string normalizedEmail, CancellationToken cancellationToken = default);
}

public interface ITemplateRepository
{
    Task<IReadOnlyList<EmailTemplate>> GetAllAsync(CancellationToken cancellationToken = default);
    Task UpsertAsync(EmailTemplate template, CancellationToken cancellationToken = default);
    Task DeleteAsync(string templateId, CancellationToken cancellationToken = default);
}

public interface IProfileRepository
{
    Task<IReadOnlyList<ProviderProfile>> GetAllAsync(CancellationToken cancellationToken = default);
    Task<ProviderProfile?> GetByIdAsync(string profileId, CancellationToken cancellationToken = default);
    Task UpsertAsync(ProviderProfile profile, CancellationToken cancellationToken = default);
    Task DeleteAsync(string profileId, CancellationToken cancellationToken = default);
}

public interface ICampaignQueueStore
{
    Task CreateCampaignWithItemsAsync(Campaign campaign, IEnumerable<CampaignItem> items, CancellationToken cancellationToken = default);
    Task<Campaign?> GetCampaignAsync(string campaignId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Campaign>> GetAllCampaignsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CampaignItem>> GetCampaignItemsAsync(string campaignId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CampaignItem>> GetResumableItemsAsync(string campaignId, CancellationToken cancellationToken = default);
    Task UpdateCampaignStatusAsync(string campaignId, CampaignStatus status, string? stopReason = null, DateTimeOffset? completedAt = null, CancellationToken cancellationToken = default);
    Task<bool> TryMarkItemSendingAsync(string campaignId, string itemId, CancellationToken cancellationToken = default);
    Task UpdateItemOutcomeAsync(CampaignItem item, CancellationToken cancellationToken = default);
    Task ConfirmUnknownItemsForRetryAsync(string campaignId, IEnumerable<string> itemIds, CancellationToken cancellationToken = default);
    Task<int> RecoverOrphanedSendingItemsAsync(string campaignId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Campaign>> GetInterruptedCampaignsAsync(CancellationToken cancellationToken = default);
    Task AppendLogAsync(CampaignLogEntry entry, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<CampaignLogEntry>> GetLogsAsync(string? campaignId = null, int limit = 1000, CancellationToken cancellationToken = default);
}

public interface IRecipientImporter
{
    Task<IReadOnlyList<string>> GetWorksheetsAsync(string filePath, CancellationToken cancellationToken = default);
    Task<ImportPreviewResult> PreviewImportAsync(string filePath, ImportOptions options, CancellationToken cancellationToken = default);
}

public interface IRecipientExporter
{
    Task ExportCsvAsync(string filePath, IEnumerable<Recipient> recipients, CancellationToken cancellationToken = default);
    Task ExportXlsxAsync(string filePath, IEnumerable<Recipient> recipients, CancellationToken cancellationToken = default);
    Task ExportCampaignReportCsvAsync(string filePath, Campaign campaign, IEnumerable<CampaignItem> items, CancellationToken cancellationToken = default);
}

public interface IGmailOAuthService
{
    Task<ProviderProfile> SignInAsync(ProviderProfile profile, string clientId, string clientSecret, CancellationToken cancellationToken = default);
    Task RevokeAndSignOutAsync(ProviderProfile profile, CancellationToken cancellationToken = default);
    Task<string> GetValidAccessTokenAsync(ProviderProfile profile, CancellationToken cancellationToken = default);
}
