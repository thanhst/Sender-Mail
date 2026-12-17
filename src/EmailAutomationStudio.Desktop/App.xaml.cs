using System.Windows;
using EmailAutomationStudio.Core.Abstractions;
using EmailAutomationStudio.Core.Services;
using EmailAutomationStudio.Desktop.Services;
using EmailAutomationStudio.Desktop.ViewModels;
using EmailAutomationStudio.Desktop.Views;
using EmailAutomationStudio.Infrastructure.ImportExport;
using EmailAutomationStudio.Infrastructure.Logging;
using EmailAutomationStudio.Infrastructure.Persistence;
using EmailAutomationStudio.Infrastructure.Providers;
using EmailAutomationStudio.Infrastructure.Security;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace EmailAutomationStudio.Desktop;

public partial class App : Application
{
    private ServiceProvider? _services;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        AppDataPaths.EnsureCreated();
        var themeService = new ThemeService(AppDataPaths.SettingsPath);
        var settings = themeService.LoadSettings();
        themeService.ApplyTheme(settings.IsDarkTheme);

        var services = new ServiceCollection();
        services.AddSingleton(themeService);
        services.AddLogging(builder =>
        {
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddProvider(new RollingFileLoggerProvider(AppDataPaths.LogsDirectory));
        });

        services.AddSingleton(new SqliteConnectionFactory(AppDataPaths.DatabasePath));
        services.AddSingleton<SqliteSchemaInitializer>();
        services.AddSingleton<ISecretStore, DpapiSecretStore>();

        services.AddSingleton<IRecipientRepository, SqliteRecipientRepository>();
        services.AddSingleton<ITemplateRepository, SqliteTemplateRepository>();
        services.AddSingleton<IProfileRepository, SqliteProfileRepository>();
        services.AddSingleton<ICampaignQueueStore, SqliteCampaignQueueStore>();

        services.AddSingleton<IRecipientImporter, RecipientImporter>();
        services.AddSingleton<IRecipientExporter, RecipientExporter>();

        services.AddSingleton<TemplateRenderer>();
        services.AddSingleton<AttachmentValidator>();
        services.AddSingleton<IGmailOAuthService>(sp =>
            new GmailOAuthService(sp.GetRequiredService<ISecretStore>(), sp.GetRequiredService<IProfileRepository>()));

        services.AddTransient<MockEmailProvider>();
        services.AddTransient<SmtpEmailProvider>();
        services.AddTransient<GmailApiEmailProvider>();
        services.AddSingleton<IEmailProviderFactory, EmailProviderFactory>();
        services.AddSingleton<SendingEngine>();
        services.AddSingleton<MainViewModel>();

        _services = services.BuildServiceProvider();

        var schema = _services.GetRequiredService<SqliteSchemaInitializer>();
        await schema.InitializeAsync();

        var mainVm = _services.GetRequiredService<MainViewModel>();
        var mainWindow = new MainWindow(
            mainVm,
            _services.GetRequiredService<IRecipientImporter>(),
            themeService);

        MainWindow = mainWindow;
        mainWindow.Show();
        await mainVm.InitializeAsync();

        if (!settings.HasCompletedSetupWizard)
        {
            var wizard = new SetupWizardWindow(mainVm, themeService) { Owner = mainWindow };
            wizard.ShowDialog();
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _services?.Dispose();
        base.OnExit(e);
    }
}
