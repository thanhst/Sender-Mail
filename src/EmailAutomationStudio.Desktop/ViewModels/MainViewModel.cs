using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EmailAutomationStudio.Core.Abstractions;
using EmailAutomationStudio.Core.Models;
using EmailAutomationStudio.Core.Services;
using EmailAutomationStudio.Desktop.Services;

namespace EmailAutomationStudio.Desktop.ViewModels;

public sealed partial class MainViewModel : ObservableObject
{
    private readonly IRecipientRepository _recipientRepo;
    private readonly ITemplateRepository _templateRepo;
    private readonly IProfileRepository _profileRepo;
    private readonly ICampaignQueueStore _queueStore;
    private readonly IRecipientImporter _importer;
    private readonly IRecipientExporter _exporter;
    private readonly IEmailProviderFactory _providerFactory;
    private readonly IGmailOAuthService _gmailOAuth;
    private readonly ISecretStore _secretStore;
    private readonly SendingEngine _sendingEngine;
    private readonly TemplateRenderer _templateRenderer;
    private readonly AttachmentValidator _attachmentValidator;
    private readonly ThemeService _themeService;

    private readonly Stack<List<Recipient>> _undoDeleteStack = new();
    private List<RecipientRowViewModel> _allRecipientRows = new();
    private CancellationTokenSource? _activeSendCts;

    public MainViewModel(
        IRecipientRepository recipientRepo,
        ITemplateRepository templateRepo,
        IProfileRepository profileRepo,
        ICampaignQueueStore queueStore,
        IRecipientImporter importer,
        IRecipientExporter exporter,
        IEmailProviderFactory providerFactory,
        IGmailOAuthService gmailOAuth,
        ISecretStore secretStore,
        SendingEngine sendingEngine,
        TemplateRenderer templateRenderer,
        AttachmentValidator attachmentValidator,
        ThemeService themeService)
    {
        _recipientRepo = recipientRepo;
        _templateRepo = templateRepo;
        _profileRepo = profileRepo;
        _queueStore = queueStore;
        _importer = importer;
        _exporter = exporter;
        _providerFactory = providerFactory;
        _gmailOAuth = gmailOAuth;
        _secretStore = secretStore;
        _sendingEngine = sendingEngine;
        _templateRenderer = templateRenderer;
        _attachmentValidator = attachmentValidator;
        _themeService = themeService;
        _isDarkTheme = themeService.IsDarkTheme;
    }

    // Navigation & Theme
    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private bool _isDarkTheme;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _busyMessage = string.Empty;
    [ObservableProperty] private string _statusBarText = "Ready";

    // Dashboard & Sending Metrics
    [ObservableProperty] private int _totalRecipientsCount;
    [ObservableProperty] private int _acceptedCount;
    [ObservableProperty] private int _failedCount;
    [ObservableProperty] private int _pendingCount;
    [ObservableProperty] private int _skippedCount;
    [ObservableProperty] private int _cancelledCount;
    [ObservableProperty] private int _unknownCount;
    [ObservableProperty] private double _progressPercentage;
    [ObservableProperty] private string _elapsedText = "00:00:00";
    [ObservableProperty] private string _remainingText = "--:--:--";
    [ObservableProperty] private string _connectionStatusText = "Not tested";
    [ObservableProperty] private string _campaignStatusText = "Idle";
    [ObservableProperty] private string? _circuitBreakerBanner;
    [ObservableProperty] private bool _isSendingActive;
    [ObservableProperty] private bool _isPausedState;
    [ObservableProperty] private Campaign? _interruptedCampaign;
    [ObservableProperty] private string? _interruptedCampaignBanner;

    // Recipients Filtering
    [ObservableProperty] private string _searchText = string.Empty;
    [ObservableProperty] private string _filterDomain = "All";
    [ObservableProperty] private string _filterCompany = "All";
    [ObservableProperty] private string _filterCountry = "All";
    [ObservableProperty] private string _filterGroup = "All";
    [ObservableProperty] private string _filterStatus = "All";
    [ObservableProperty] private bool _canUndoDelete;
    [ObservableProperty] private RecipientRowViewModel? _selectedRecipient;

    // Composer & Templates
    [ObservableProperty] private EmailTemplate? _selectedTemplate;
    [ObservableProperty] private string _templateName = "Default Template";
    [ObservableProperty] private string _senderName = string.Empty;
    [ObservableProperty] private string _senderEmail = string.Empty;
    [ObservableProperty] private string _replyTo = string.Empty;
    [ObservableProperty] private string _subject = string.Empty;
    [ObservableProperty] private string _bodyHtml = string.Empty;
    [ObservableProperty] private string _bodyText = string.Empty;
    [ObservableProperty] private bool _isHtmlMode = true;
    [ObservableProperty] private string _signature = string.Empty;
    [ObservableProperty] private string _fallbackCustomerName = "Customer";
    [ObservableProperty] private string _fallbackCompanyName = "your company";
    [ObservableProperty] private string _fallbackDepartment = "your team";
    [ObservableProperty] private string _fallbackPosition = "Partner";
    [ObservableProperty] private string _attachmentSummaryText = "0 files (0 KB)";
    [ObservableProperty] private string? _attachmentWarningText;
    [ObservableProperty] private RecipientRowViewModel? _previewRecipient;
    [ObservableProperty] private string _previewRenderedSubject = string.Empty;
    [ObservableProperty] private string _previewRenderedBodyHtml = string.Empty;
    [ObservableProperty] private string _previewRenderedBodyText = string.Empty;

    // Connections & Profiles
    [ObservableProperty] private ProviderProfile? _selectedProfile;
    [ObservableProperty] private string _smtpPasswordInput = string.Empty;
    [ObservableProperty] private string _gmailClientId = string.Empty;
    [ObservableProperty] private string _gmailClientSecret = string.Empty;
    [ObservableProperty] private string _gmailAuthStatus = "Not signed in";
    [ObservableProperty] private ConnectionTestResult? _lastConnectionTest;

    // Sending Monitor & History
    [ObservableProperty] private string _campaignName = $"Campaign {DateTime.Now:yyyy-MM-dd HH:mm}";
    [ObservableProperty] private bool _isDryRun;
    [ObservableProperty] private int _sendIntervalMs = 1500;
    [ObservableProperty] private int _maxBatchLimit = 500;
    [ObservableProperty] private string _testEmailAddress = string.Empty;
    [ObservableProperty] private Campaign? _selectedHistoryCampaign;

    public ObservableCollection<RecipientRowViewModel> FilteredRecipients { get; } = new();
    public ObservableCollection<string> DomainOptions { get; } = new() { "All" };
    public ObservableCollection<string> CompanyOptions { get; } = new() { "All" };
    public ObservableCollection<string> CountryOptions { get; } = new() { "All" };
    public ObservableCollection<string> GroupOptions { get; } = new() { "All" };
    public ObservableCollection<string> StatusOptions { get; } = new() { "All", "Ready", "Suppressed", "Accepted", "Failed", "Pending", "Unknown", "Skipped", "Cancelled" };

    public ObservableCollection<EmailTemplate> Templates { get; } = new();
    public ObservableCollection<AttachmentFileInfo> GlobalAttachmentItems { get; } = new();
    public ObservableCollection<ProviderProfile> Profiles { get; } = new();
    public ObservableCollection<SuppressionEntry> SuppressionEntries { get; } = new();
    public ObservableCollection<Campaign> Campaigns { get; } = new();
    public ObservableCollection<CampaignItem> SelectedCampaignItems { get; } = new();
    public ObservableCollection<CampaignLogEntry> CampaignLogs { get; } = new();
    public ObservableCollection<string> LiveMonitorEvents { get; } = new();

    public string DatabaseFilePath => AppDataPaths.DatabasePath;

    public async Task InitializeAsync()
    {
        IsBusy = true;
        BusyMessage = "Loading workspace data...";
        try
        {
            await LoadProfilesAsync();
            await LoadTemplatesAsync();
            await LoadRecipientsAsync();
            await LoadSuppressionListAsync();
            await LoadHistoryAsync();
            await CheckCrashRecoveryAsync();
            RefreshAttachmentSummary();
            RefreshPreview();
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    partial void OnIsDarkThemeChanged(bool value) => _themeService.ApplyTheme(value);
    partial void OnSearchTextChanged(string value) => ApplyRecipientFilters();
    partial void OnFilterDomainChanged(string value) => ApplyRecipientFilters();
    partial void OnFilterCompanyChanged(string value) => ApplyRecipientFilters();
    partial void OnFilterCountryChanged(string value) => ApplyRecipientFilters();
    partial void OnFilterGroupChanged(string value) => ApplyRecipientFilters();
    partial void OnFilterStatusChanged(string value) => ApplyRecipientFilters();
    partial void OnSubjectChanged(string value) => RefreshPreview();
    partial void OnBodyHtmlChanged(string value) => RefreshPreview();
    partial void OnBodyTextChanged(string value) => RefreshPreview();
    partial void OnSignatureChanged(string value) => RefreshPreview();
    partial void OnIsHtmlModeChanged(bool value) => RefreshPreview();
    partial void OnPreviewRecipientChanged(RecipientRowViewModel? value) => RefreshPreview();
    partial void OnSelectedTemplateChanged(EmailTemplate? value)
    {
        if (value is null) return;
        TemplateName = value.Name;
        Subject = value.Subject;
        BodyHtml = value.BodyHtml;
        BodyText = value.BodyText;
        IsHtmlMode = value.IsHtml;
        Signature = value.Signature;
        if (value.FallbackValues.TryGetValue("CustomerName", out var cn)) FallbackCustomerName = cn;
        if (value.FallbackValues.TryGetValue("CompanyName", out var co)) FallbackCompanyName = co;
        if (value.FallbackValues.TryGetValue("Department", out var dp)) FallbackDepartment = dp;
        if (value.FallbackValues.TryGetValue("Position", out var po)) FallbackPosition = po;
        RefreshPreview();
    }

    partial void OnSelectedProfileChanged(ProviderProfile? value)
    {
        if (value is null) return;
        SenderName = string.IsNullOrWhiteSpace(value.DisplayName) ? SenderName : value.DisplayName;
        SenderEmail = string.IsNullOrWhiteSpace(value.EmailAddress) ? SenderEmail : value.EmailAddress;
        ReplyTo = value.ReplyTo;
        SendIntervalMs = value.SendIntervalMs;
        MaxBatchLimit = value.DailyLimit;
        ConnectionStatusText = $"{value.ProfileName} ({value.ProviderType})";
        SmtpPasswordInput = string.Empty;
        GmailAuthStatus = value.ProviderType == ProviderType.GmailApi && !string.IsNullOrWhiteSpace(value.EncryptedSecret)
            ? "Encrypted OAuth credentials stored (DPAPI)"
            : "Not signed in";
        RefreshAttachmentSummary();
    }

    partial void OnSelectedHistoryCampaignChanged(Campaign? value)
    {
        if (value is not null)
        {
            _ = LoadCampaignDetailsAsync(value.Id);
        }
    }

    public async Task LoadRecipientsAsync()
    {
        var list = await Task.Run(() => _recipientRepo.GetAllAsync()).ConfigureAwait(true);
        _allRecipientRows = list.Select(r => new RecipientRowViewModel(r)).ToList();
        TotalRecipientsCount = _allRecipientRows.Count;
        RebuildFilterOptions();
        ApplyRecipientFilters();
        PreviewRecipient ??= FilteredRecipients.FirstOrDefault();
    }

    public async Task LoadTemplatesAsync()
    {
        var list = await _templateRepo.GetAllAsync();
        Templates.Clear();
        foreach (var t in list) Templates.Add(t);
        SelectedTemplate ??= Templates.FirstOrDefault();
    }

    public async Task LoadProfilesAsync()
    {
        var list = await _profileRepo.GetAllAsync();
        Profiles.Clear();
        foreach (var p in list) Profiles.Add(p);
        SelectedProfile ??= Profiles.FirstOrDefault(p => p.IsDefault) ?? Profiles.FirstOrDefault();
    }

    public async Task LoadSuppressionListAsync()
    {
        var list = await _recipientRepo.GetSuppressionListAsync();
        SuppressionEntries.Clear();
        foreach (var s in list) SuppressionEntries.Add(s);
    }

    public async Task LoadHistoryAsync()
    {
        var campaigns = await _queueStore.GetAllCampaignsAsync();
        Campaigns.Clear();
        foreach (var c in campaigns) Campaigns.Add(c);
        SelectedHistoryCampaign ??= Campaigns.FirstOrDefault();
        var logs = await _queueStore.GetLogsAsync(limit: 300);
        CampaignLogs.Clear();
        foreach (var l in logs) CampaignLogs.Add(l);
    }

    private async Task LoadCampaignDetailsAsync(string campaignId)
    {
        var items = await _queueStore.GetCampaignItemsAsync(campaignId);
        SelectedCampaignItems.Clear();
        foreach (var item in items) SelectedCampaignItems.Add(item);
        var logs = await _queueStore.GetLogsAsync(campaignId, 500);
        CampaignLogs.Clear();
        foreach (var l in logs) CampaignLogs.Add(l);
    }

    private async Task CheckCrashRecoveryAsync()
    {
        var interrupted = await _queueStore.GetInterruptedCampaignsAsync();
        var active = interrupted.FirstOrDefault(c => c.Status == CampaignStatus.Running) ?? interrupted.FirstOrDefault();
        if (active is not null)
        {
            var recovered = await _queueStore.RecoverOrphanedSendingItemsAsync(active.Id);
            InterruptedCampaign = active;
            InterruptedCampaignBanner = recovered > 0
                ? $"Crash recovery detected interrupted campaign '{active.Name}'. {recovered} in-flight item(s) marked Unknown for manual review."
                : $"Interrupted campaign '{active.Name}' ({active.Status}) can be resumed safely.";
        }
        else
        {
            InterruptedCampaign = null;
            InterruptedCampaignBanner = null;
        }
    }

    private void RebuildFilterOptions()
    {
        UpdateFilterSet(DomainOptions, _allRecipientRows.Select(r => r.Domain));
        UpdateFilterSet(CompanyOptions, _allRecipientRows.Select(r => r.CompanyName));
        UpdateFilterSet(CountryOptions, _allRecipientRows.Select(r => r.Country));
        UpdateFilterSet(GroupOptions, _allRecipientRows.Select(r => r.GroupName));
    }

    private static void UpdateFilterSet(ObservableCollection<string> target, IEnumerable<string?> values)
    {
        var distinct = values.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v).ToList();
        target.Clear();
        target.Add("All");
        foreach (var v in distinct) target.Add(v);
    }

    public void ApplyRecipientFilters()
    {
        var search = SearchText?.Trim() ?? string.Empty;
        var filtered = _allRecipientRows.Where(r =>
        {
            if (FilterDomain != "All" && !string.Equals(r.Domain, FilterDomain, StringComparison.OrdinalIgnoreCase)) return false;
            if (FilterCompany != "All" && !string.Equals(r.CompanyName, FilterCompany, StringComparison.OrdinalIgnoreCase)) return false;
            if (FilterCountry != "All" && !string.Equals(r.Country, FilterCountry, StringComparison.OrdinalIgnoreCase)) return false;
            if (FilterGroup != "All" && !string.Equals(r.GroupName, FilterGroup, StringComparison.OrdinalIgnoreCase)) return false;
            if (FilterStatus != "All" && !string.Equals(r.StatusLabel, FilterStatus, StringComparison.OrdinalIgnoreCase)) return false;

            if (!string.IsNullOrEmpty(search))
            {
                return r.EmailAddress.Contains(search, StringComparison.OrdinalIgnoreCase) ||
                       (r.CustomerName?.Contains(search, StringComparison.OrdinalIgnoreCase) == true) ||
                       (r.CompanyName?.Contains(search, StringComparison.OrdinalIgnoreCase) == true) ||
                       (r.Notes?.Contains(search, StringComparison.OrdinalIgnoreCase) == true);
            }

            return true;
        }).ToList();

        FilteredRecipients.Clear();
        foreach (var row in filtered)
        {
            FilteredRecipients.Add(row);
        }
    }

    [RelayCommand]
    private async Task AddRecipientAsync()
    {
        var recipient = new Recipient { EmailAddress = "new.customer@example.com", CustomerName = "New Customer" };
        await _recipientRepo.UpsertAsync(recipient);
        await LoadRecipientsAsync();
        SelectedRecipient = FilteredRecipients.FirstOrDefault(r => r.Id == recipient.Id);
        StatusBarText = "Added new customer row.";
    }

    [RelayCommand]
    private async Task SaveRecipientChangesAsync()
    {
        var modified = _allRecipientRows.Select(r => r.Model).ToList();
        await Task.Run(() => _recipientRepo.UpsertManyAsync(modified));
        RebuildFilterOptions();
        RefreshPreview();
        StatusBarText = $"Saved {modified.Count} recipient record(s).";
    }

    [RelayCommand]
    private async Task DeleteSelectedRecipientsAsync()
    {
        if (IsSendingActive)
        {
            StatusBarText = "Cannot delete or undo recipients while a campaign is actively sending.";
            return;
        }

        var targets = FilteredRecipients.Where(r => r.IsSelected).ToList();
        if (targets.Count == 0 && SelectedRecipient is not null)
        {
            targets.Add(SelectedRecipient);
        }

        if (targets.Count == 0)
        {
            return;
        }

        _undoDeleteStack.Push(targets.Select(t => t.Model.Clone()).ToList());
        CanUndoDelete = _undoDeleteStack.Count > 0;

        await _recipientRepo.DeleteManyAsync(targets.Select(t => t.Id));
        await LoadRecipientsAsync();
        StatusBarText = $"Deleted {targets.Count} recipient(s). Click Undo Delete to restore.";
    }

    [RelayCommand]
    private async Task UndoDeleteAsync()
    {
        if (IsSendingActive || _undoDeleteStack.Count == 0)
        {
            return;
        }

        var snapshot = _undoDeleteStack.Pop();
        CanUndoDelete = _undoDeleteStack.Count > 0;
        await _recipientRepo.UpsertManyAsync(snapshot);
        await LoadRecipientsAsync();
        StatusBarText = $"Restored {snapshot.Count} deleted recipient(s).";
    }

    public async Task CommitImportedRecipientsAsync(IReadOnlyList<Recipient> validRecipients)
    {
        if (validRecipients.Count == 0) return;
        IsBusy = true;
        BusyMessage = $"Saving {validRecipients.Count} imported recipients...";
        try
        {
            await Task.Run(() => _recipientRepo.UpsertManyAsync(validRecipients));
            await LoadRecipientsAsync();
            StatusBarText = $"Imported {validRecipients.Count} recipient(s).";
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    public async Task AddSuppressionAsync(string email, string reason)
    {
        var normalized = EmailValidator.Normalize(email);
        if (!EmailValidator.IsValidEmail(normalized)) return;
        await _recipientRepo.AddSuppressionAsync(new SuppressionEntry
        {
            NormalizedEmail = normalized,
            Reason = string.IsNullOrWhiteSpace(reason) ? "Opt-out" : reason.Trim(),
            Source = "Manual"
        });
        await LoadSuppressionListAsync();
        await LoadRecipientsAsync();
    }

    public async Task RemoveSuppressionAsync(string normalizedEmail)
    {
        await _recipientRepo.RemoveSuppressionAsync(normalizedEmail);
        await LoadSuppressionListAsync();
        await LoadRecipientsAsync();
    }

    [RelayCommand]
    private async Task SaveTemplateAsync()
    {
        var tpl = SelectedTemplate ?? new EmailTemplate();
        tpl.Name = string.IsNullOrWhiteSpace(TemplateName) ? "Untitled Template" : TemplateName.Trim();
        tpl.Subject = Subject;
        tpl.BodyHtml = BodyHtml;
        tpl.BodyText = BodyText;
        tpl.IsHtml = IsHtmlMode;
        tpl.Signature = Signature;
        tpl.FallbackValues = BuildFallbacksDictionary();

        await _templateRepo.UpsertAsync(tpl);
        await LoadTemplatesAsync();
        SelectedTemplate = Templates.FirstOrDefault(t => t.Id == tpl.Id);
        StatusBarText = $"Saved template '{tpl.Name}'.";
    }

    [RelayCommand]
    private void NewTemplate()
    {
        var tpl = new EmailTemplate { Name = $"Template {Templates.Count + 1}" };
        Templates.Add(tpl);
        SelectedTemplate = tpl;
    }

    [RelayCommand]
    private async Task DeleteTemplateAsync()
    {
        if (SelectedTemplate is null) return;
        await _templateRepo.DeleteAsync(SelectedTemplate.Id);
        await LoadTemplatesAsync();
    }

    public void AddGlobalAttachments(IEnumerable<string> paths)
    {
        foreach (var path in paths)
        {
            if (string.IsNullOrWhiteSpace(path)) continue;
            if (GlobalAttachmentItems.Any(a => string.Equals(a.Path, path, StringComparison.OrdinalIgnoreCase))) continue;

            var exists = File.Exists(path);
            GlobalAttachmentItems.Add(new AttachmentFileInfo
            {
                Path = path,
                FileName = Path.GetFileName(path),
                Exists = exists,
                SizeBytes = exists ? new FileInfo(path).Length : 0,
                IsGlobal = true
            });
        }
        RefreshAttachmentSummary();
    }

    [RelayCommand]
    private void RemoveAttachment(AttachmentFileInfo? item)
    {
        if (item is null) return;
        GlobalAttachmentItems.Remove(item);
        RefreshAttachmentSummary();
    }

    public void RefreshAttachmentSummary()
    {
        var limitMb = SelectedProfile?.MaxAttachmentSizeMb ?? 25;
        var inspection = _attachmentValidator.Inspect(
            GlobalAttachmentItems.Select(a => a.Path),
            PreviewRecipient?.Model.AttachmentPaths ?? Enumerable.Empty<string>(),
            limitMb);

        var kb = inspection.TotalBytes / 1024.0;
        var mb = kb / 1024.0;
        AttachmentSummaryText = mb >= 1.0
            ? $"{inspection.Files.Count} file(s) — {mb:0.00} MB / {limitMb} MB limit"
            : $"{inspection.Files.Count} file(s) — {kb:0.#} KB / {limitMb} MB limit";

        if (!inspection.AllExist)
        {
            AttachmentWarningText = $"Missing attachment file(s): {string.Join(", ", inspection.MissingPaths.Select(Path.GetFileName))}";
        }
        else if (inspection.ExceedsProviderLimit)
        {
            AttachmentWarningText = $"Warning: Total attachments ({mb:0.00} MB) exceed provider limit ({limitMb} MB).";
        }
        else
        {
            AttachmentWarningText = null;
        }
    }

    public void RefreshPreview()
    {
        var recipient = PreviewRecipient?.Model ?? new Recipient
        {
            EmailAddress = "customer@acme.com",
            CustomerName = "Alex Nguyen",
            CompanyName = "Acme Corp",
            Department = "Procurement",
            Position = "Director"
        };

        var campaign = BuildCampaignDraft(isDryRun: true);
        var rendered = _templateRenderer.RenderMessage(campaign, recipient, GlobalAttachmentItems.Select(a => a.Path).ToArray());
        PreviewRenderedSubject = rendered.Subject;
        PreviewRenderedBodyHtml = string.IsNullOrWhiteSpace(rendered.BodyHtml)
            ? $"<pre style='font-family:Segoe UI,sans-serif;white-space:pre-wrap'>{System.Net.WebUtility.HtmlEncode(rendered.BodyText)}</pre>"
            : rendered.BodyHtml;
        PreviewRenderedBodyText = rendered.BodyText;
    }

    [RelayCommand]
    private async Task SaveProfileAsync()
    {
        if (SelectedProfile is null) return;
        if (!string.IsNullOrEmpty(SmtpPasswordInput))
        {
            SelectedProfile.EncryptedSecret = _secretStore.Protect(SmtpPasswordInput);
            SmtpPasswordInput = string.Empty;
        }

        await _profileRepo.UpsertAsync(SelectedProfile);
        await LoadProfilesAsync();
        StatusBarText = $"Saved connection profile '{SelectedProfile.ProfileName}' (secrets DPAPI-encrypted).";
    }

    [RelayCommand]
    private void ApplyGmailSmtpPreset()
    {
        var p = ProviderProfile.CreateGmailSmtpPreset();
        Profiles.Add(p);
        SelectedProfile = p;
    }

    [RelayCommand]
    private void ApplyOutlookSmtpPreset()
    {
        var p = ProviderProfile.CreateOutlookSmtpPreset();
        Profiles.Add(p);
        SelectedProfile = p;
    }

    [RelayCommand]
    private void ApplyGmailApiPreset()
    {
        var p = ProviderProfile.CreateGmailApiPreset();
        Profiles.Add(p);
        SelectedProfile = p;
    }

    [RelayCommand]
    private void ApplyMockPreset()
    {
        var p = ProviderProfile.CreateMockPreset();
        Profiles.Add(p);
        SelectedProfile = p;
    }

    [RelayCommand]
    private async Task DeleteProfileAsync()
    {
        if (SelectedProfile is null) return;
        await _profileRepo.DeleteAsync(SelectedProfile.Id);
        await LoadProfilesAsync();
    }

    [RelayCommand]
    private async Task TestConnectionAsync()
    {
        if (SelectedProfile is null) return;
        if (!string.IsNullOrEmpty(SmtpPasswordInput))
        {
            SelectedProfile.EncryptedSecret = _secretStore.Protect(SmtpPasswordInput);
        }

        IsBusy = true;
        BusyMessage = "Testing DNS -> TCP -> TLS -> Authentication...";
        try
        {
            await using var provider = _providerFactory.CreateProvider(SelectedProfile.ProviderType);
            LastConnectionTest = await provider.TestConnectionAsync(SelectedProfile);
            ConnectionStatusText = LastConnectionTest.OverallSuccess
                ? $"Connected: {SelectedProfile.ProfileName}"
                : $"Failed: {LastConnectionTest.Summary}";
            StatusBarText = LastConnectionTest.Summary;
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    [RelayCommand]
    private async Task SignInGmailAsync()
    {
        if (SelectedProfile is null) return;
        IsBusy = true;
        BusyMessage = "Opening browser for Google OAuth 2.0 sign-in...";
        try
        {
            await _gmailOAuth.SignInAsync(SelectedProfile, GmailClientId, GmailClientSecret);
            GmailAuthStatus = "Signed in (OAuth tokens stored via DPAPI)";
            StatusBarText = "Google OAuth sign-in succeeded.";
        }
        catch (Exception ex)
        {
            GmailAuthStatus = $"Auth failed: {ex.Message}";
            StatusBarText = GmailAuthStatus;
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    [RelayCommand]
    private async Task SignOutGmailAsync()
    {
        if (SelectedProfile is null) return;
        await _gmailOAuth.RevokeAndSignOutAsync(SelectedProfile);
        GmailAuthStatus = "Signed out & token revoked";
        StatusBarText = GmailAuthStatus;
    }

    [RelayCommand]
    private async Task SendTestEmailAsync()
    {
        if (SelectedProfile is null) return;
        if (!EmailValidator.IsValidEmail(TestEmailAddress))
        {
            StatusBarText = "Enter a valid test recipient email address.";
            return;
        }

        var draft = BuildCampaignDraft(isDryRun: false);
        var testRecipient = PreviewRecipient?.Model ?? new Recipient { EmailAddress = TestEmailAddress.Trim(), CustomerName = "Test User" };
        var spec = _templateRenderer.RenderMessage(draft, testRecipient, GlobalAttachmentItems.Select(a => a.Path).ToArray());
        spec.RecipientEmail = TestEmailAddress.Trim();

        IsBusy = true;
        BusyMessage = $"Sending test email to {spec.RecipientEmail}...";
        try
        {
            var res = await _sendingEngine.SendTestEmailAsync(SelectedProfile, spec);
            StatusBarText = res.Accepted
                ? $"Test email accepted ({res.SmtpResponseCode}) — ID: {res.ProviderMessageId}"
                : $"Test email failed ({res.SmtpResponseCode ?? res.ErrorCategory.ToString()}): {res.ErrorMessage}";
        }
        finally
        {
            IsBusy = false;
            BusyMessage = string.Empty;
        }
    }

    [RelayCommand]
    private Task StartAllEligibleAsync() => StartSendingAsync(selectedOnly: false);

    [RelayCommand]
    private Task StartSelectedAsync() => StartSendingAsync(selectedOnly: true);

    private async Task StartSendingAsync(bool selectedOnly)
    {
        if (IsSendingActive || SelectedProfile is null) return;

        var targets = selectedOnly
            ? FilteredRecipients.Where(r => r.IsSelected && !r.IsSuppressed).Select(r => r.Model).ToList()
            : _allRecipientRows.Where(r => !r.IsSuppressed).Select(r => r.Model).ToList();

        if (targets.Count == 0)
        {
            StatusBarText = selectedOnly ? "No eligible selected recipients." : "No eligible recipients found.";
            return;
        }

        var campaign = BuildCampaignDraft(IsDryRun);
        await ExecuteEngineAsync(() => _sendingEngine.RunCampaignAsync(campaign, SelectedProfile, targets, CreateProgressReporter(), _activeSendCts!.Token));
    }

    [RelayCommand]
    private async Task ResumeInterruptedCampaignAsync()
    {
        if (IsSendingActive || InterruptedCampaign is null || SelectedProfile is null) return;
        var profile = await _profileRepo.GetByIdAsync(InterruptedCampaign.ProfileId) ?? SelectedProfile;
        await ExecuteEngineAsync(() => _sendingEngine.ResumeCampaignAsync(InterruptedCampaign.Id, profile, CreateProgressReporter(), _activeSendCts!.Token));
    }

    [RelayCommand]
    private void PauseSending()
    {
        if (!IsSendingActive) return;
        _sendingEngine.Pause();
        IsPausedState = true;
        CampaignStatusText = "Paused";
        StatusBarText = "Campaign paused.";
    }

    [RelayCommand]
    private void ResumeSending()
    {
        if (!IsSendingActive) return;
        _sendingEngine.ResumeFromPause();
        IsPausedState = false;
        CampaignStatusText = "Running";
        StatusBarText = "Campaign resumed.";
    }

    [RelayCommand]
    private void StopSending()
    {
        if (!IsSendingActive) return;
        _sendingEngine.RequestStop();
        _activeSendCts?.Cancel();
        IsPausedState = false;
        StatusBarText = "Stopping safely after current SMTP transaction...";
    }

    [RelayCommand]
    private async Task ConfirmUnknownAndResumeAsync()
    {
        if (IsSendingActive || SelectedHistoryCampaign is null || SelectedProfile is null) return;
        var unknownIds = SelectedCampaignItems.Where(i => i.Status == CampaignItemStatus.Unknown).Select(i => i.Id).ToList();
        if (unknownIds.Count > 0)
        {
            await _queueStore.ConfirmUnknownItemsForRetryAsync(SelectedHistoryCampaign.Id, unknownIds);
        }

        var profile = await _profileRepo.GetByIdAsync(SelectedHistoryCampaign.ProfileId) ?? SelectedProfile;
        await ExecuteEngineAsync(() => _sendingEngine.ResumeCampaignAsync(SelectedHistoryCampaign.Id, profile, CreateProgressReporter(), _activeSendCts!.Token));
    }

    private async Task ExecuteEngineAsync(Func<Task<CampaignProgressSnapshot>> action)
    {
        IsSendingActive = true;
        IsPausedState = false;
        CircuitBreakerBanner = null;
        LiveMonitorEvents.Clear();
        _activeSendCts = new CancellationTokenSource();

        try
        {
            var finalSnapshot = await Task.Run(action);
            ApplyProgressSnapshot(finalSnapshot);
            await LoadHistoryAsync();
            await LoadRecipientsAsync();
            await CheckCrashRecoveryAsync();
        }
        catch (Exception ex)
        {
            CircuitBreakerBanner = $"Sending stopped with error: {ex.Message}";
            StatusBarText = CircuitBreakerBanner;
        }
        finally
        {
            IsSendingActive = false;
            IsPausedState = false;
            _activeSendCts?.Dispose();
            _activeSendCts = null;
        }
    }

    private IProgress<CampaignProgressSnapshot> CreateProgressReporter() =>
        new Progress<CampaignProgressSnapshot>(ApplyProgressSnapshot);

    private void ApplyProgressSnapshot(CampaignProgressSnapshot snap)
    {
        AcceptedCount = snap.AcceptedCount;
        FailedCount = snap.FailedCount;
        PendingCount = snap.PendingCount;
        SkippedCount = snap.SkippedCount;
        CancelledCount = snap.CancelledCount;
        UnknownCount = snap.UnknownCount;

        var completed = snap.AcceptedCount + snap.FailedCount + snap.SkippedCount + snap.CancelledCount + snap.UnknownCount;
        ProgressPercentage = snap.TotalCount > 0 ? Math.Round(completed * 100.0 / snap.TotalCount, 1) : 0;
        ElapsedText = snap.Elapsed.ToString(@"hh\:mm\:ss");
        RemainingText = snap.EstimatedRemaining.HasValue ? snap.EstimatedRemaining.Value.ToString(@"hh\:mm\:ss") : "--:--:--";
        CampaignStatusText = snap.CampaignStatus.ToString();

        if (!string.IsNullOrWhiteSpace(snap.CircuitBreakerReason))
        {
            CircuitBreakerBanner = snap.CircuitBreakerReason;
        }

        if (!string.IsNullOrWhiteSpace(snap.LastEventMessage))
        {
            StatusBarText = snap.LastEventMessage;
            LiveMonitorEvents.Insert(0, $"[{DateTime.Now:HH:mm:ss}] {snap.LastEventMessage}");
            if (LiveMonitorEvents.Count > 250)
            {
                LiveMonitorEvents.RemoveAt(LiveMonitorEvents.Count - 1);
            }
        }
    }

    public async Task ExportRecipientsAsync(string filePath, bool isXlsx)
    {
        var items = FilteredRecipients.Select(r => r.Model).ToList();
        if (isXlsx)
        {
            await _exporter.ExportXlsxAsync(filePath, items);
        }
        else
        {
            await _exporter.ExportCsvAsync(filePath, items);
        }
        StatusBarText = $"Exported {items.Count} recipient(s) to {Path.GetFileName(filePath)}.";
    }

    public async Task ExportSelectedCampaignReportAsync(string filePath)
    {
        if (SelectedHistoryCampaign is null) return;
        var items = await _queueStore.GetCampaignItemsAsync(SelectedHistoryCampaign.Id);
        await _exporter.ExportCampaignReportCsvAsync(filePath, SelectedHistoryCampaign, items);
        StatusBarText = $"Exported campaign report to {Path.GetFileName(filePath)}.";
    }

    private Campaign BuildCampaignDraft(bool isDryRun) => new()
    {
        Name = string.IsNullOrWhiteSpace(CampaignName) ? $"Campaign {DateTime.Now:yyyy-MM-dd HH:mm}" : CampaignName.Trim(),
        TemplateId = SelectedTemplate?.Id,
        ProfileId = SelectedProfile?.Id ?? string.Empty,
        SenderName = SenderName,
        SenderEmail = SenderEmail,
        ReplyTo = ReplyTo,
        SubjectSnapshot = Subject,
        BodyHtmlSnapshot = BodyHtml,
        BodyTextSnapshot = BodyText,
        IsHtml = IsHtmlMode,
        SignatureSnapshot = Signature,
        GlobalAttachments = GlobalAttachmentItems.Select(a => a.Path).ToList(),
        FallbackValues = BuildFallbacksDictionary(),
        IsDryRun = isDryRun,
        SendIntervalMs = Math.Max(0, SendIntervalMs),
        MaxBatchLimit = Math.Max(1, MaxBatchLimit)
    };

    private Dictionary<string, string> BuildFallbacksDictionary() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["CustomerName"] = FallbackCustomerName,
        ["CompanyName"] = FallbackCompanyName,
        ["Department"] = FallbackDepartment,
        ["Position"] = FallbackPosition
    };
}
