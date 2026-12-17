using System.Diagnostics;
using EmailAutomationStudio.Core.Models;
using EmailAutomationStudio.Core.Services;
using EmailAutomationStudio.Desktop.Services;
using EmailAutomationStudio.Desktop.ViewModels;
using EmailAutomationStudio.Infrastructure.ImportExport;
using EmailAutomationStudio.Infrastructure.Providers;

namespace EmailAutomationStudio.Tests;

public sealed class ScaleAndUiTests
{
    [Theory]
    [InlineData(700)]
    [InlineData(10000)]
    public async Task ScaleBenchmark_ImportsPersistsAndDispatchesIndependentEmails(int recipientCount)
    {
        await using var sandbox = new TestSandbox();
        await sandbox.InitializeAsync();

        var csvPath = Path.Combine(sandbox.RootDir, $"dataset_{recipientCount}.csv");
        using (var writer = new StreamWriter(csvPath))
        {
            await writer.WriteLineAsync("Email,CustomerName,CompanyName,Country");
            for (int i = 1; i <= recipientCount; i++)
            {
                await writer.WriteLineAsync($"customer{i}@corp{i % 25}.com,Customer {i},Company {i % 50},VN");
            }
        }

        var importer = new RecipientImporter(sandbox.RecipientRepository);
        var preview = await importer.PreviewImportAsync(csvPath, new ImportOptions { HasHeaderRow = true });
        Assert.Equal(recipientCount, preview.ValidCount);

        await sandbox.RecipientRepository.UpsertManyAsync(preview.ValidRecipients);
        var stored = await sandbox.RecipientRepository.GetAllAsync();
        Assert.Equal(recipientCount, stored.Count);

        var profile = ProviderProfile.CreateMockPreset();
        profile.SendIntervalMs = 0;
        profile.DailyLimit = recipientCount + 100;

        var campaign = new Campaign
        {
            Name = $"Scale {recipientCount}",
            ProfileId = profile.Id,
            SenderName = "Studio",
            SenderEmail = profile.EmailAddress,
            SubjectSnapshot = "Hello {{CustomerName}}",
            BodyTextSnapshot = "Offer for {{CompanyName}}",
            IsHtml = false,
            SendIntervalMs = 0,
            MaxBatchLimit = recipientCount + 100
        };

        var sw = Stopwatch.StartNew();
        var snap = await sandbox.Engine.RunCampaignAsync(campaign, profile, stored);
        sw.Stop();

        Assert.Equal(CampaignStatus.Completed, snap.CampaignStatus);
        Assert.Equal(recipientCount, snap.AcceptedCount);
        Assert.Equal(recipientCount, sandbox.MockProvider.SentMessages.Count);
        // Verify independent per-recipient delivery (unique emails, no BCC collapse)
        Assert.Equal(recipientCount, sandbox.MockProvider.SentMessages.Select(m => m.RecipientEmail).Distinct().Count());
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(30), $"Scale run for {recipientCount} took too long: {sw.Elapsed}");
    }

    [Fact]
    public async Task ViewModel_RemainsResponsive_AndSupportsUndoDelete()
    {
        await using var sandbox = new TestSandbox();
        await sandbox.InitializeAsync();

        var recipients = Enumerable.Range(1, 700)
            .Select(i => new Recipient { EmailAddress = $"ui{i}@example.com", CustomerName = $"UI {i}", GroupName = i % 2 == 0 ? "VIP" : "Standard" })
            .ToList();
        await sandbox.RecipientRepository.UpsertManyAsync(recipients);

        var themeService = new ThemeService(Path.Combine(sandbox.RootDir, "settings.json"));
        var vm = new MainViewModel(
            sandbox.RecipientRepository,
            sandbox.TemplateRepository,
            sandbox.ProfileRepository,
            sandbox.QueueStore,
            new RecipientImporter(sandbox.RecipientRepository),
            new RecipientExporter(),
            new SingleMockFactory(sandbox.MockProvider),
            new GmailOAuthService(sandbox.SecretStore, sandbox.ProfileRepository),
            sandbox.SecretStore,
            sandbox.Engine,
            new TemplateRenderer(),
            new AttachmentValidator(),
            themeService);

        await vm.InitializeAsync();
        Assert.Equal(700, vm.TotalRecipientsCount);

        vm.FilterGroup = "VIP";
        Assert.Equal(350, vm.FilteredRecipients.Count);

        // Select and delete 2 recipients, then Undo
        vm.FilteredRecipients[0].IsSelected = true;
        vm.FilteredRecipients[1].IsSelected = true;
        await vm.DeleteSelectedRecipientsCommand.ExecuteAsync(null);
        Assert.Equal(698, vm.TotalRecipientsCount);
        Assert.True(vm.CanUndoDelete);

        await vm.UndoDeleteCommand.ExecuteAsync(null);
        Assert.Equal(700, vm.TotalRecipientsCount);
    }

    private sealed class SingleMockFactory : Core.Abstractions.IEmailProviderFactory
    {
        private readonly MockEmailProvider _mock;
        public SingleMockFactory(MockEmailProvider mock) => _mock = mock;
        public Core.Abstractions.IEmailProvider CreateProvider(ProviderType providerType) => _mock;
    }
}
