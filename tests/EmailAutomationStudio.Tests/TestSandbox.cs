using EmailAutomationStudio.Core.Abstractions;
using EmailAutomationStudio.Core.Models;
using EmailAutomationStudio.Core.Services;
using EmailAutomationStudio.Infrastructure.Persistence;
using EmailAutomationStudio.Infrastructure.Providers;
using EmailAutomationStudio.Infrastructure.Security;
using Microsoft.Extensions.Logging.Abstractions;

namespace EmailAutomationStudio.Tests;

internal sealed class TestSandbox : IAsyncDisposable
{
    public string RootDir { get; }
    public string DbPath { get; }
    public SqliteConnectionFactory ConnectionFactory { get; }
    public SqliteSchemaInitializer SchemaInitializer { get; }
    public ISecretStore SecretStore { get; }
    public SqliteRecipientRepository RecipientRepository { get; }
    public SqliteTemplateRepository TemplateRepository { get; }
    public SqliteProfileRepository ProfileRepository { get; }
    public SqliteCampaignQueueStore QueueStore { get; }
    public MockEmailProvider MockProvider { get; }
    public SendingEngine Engine { get; }

    public TestSandbox()
    {
        RootDir = Path.Combine(Path.GetTempPath(), "EmailStudioTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(RootDir);
        DbPath = Path.Combine(RootDir, "test.db");

        ConnectionFactory = new SqliteConnectionFactory(DbPath);
        SchemaInitializer = new SqliteSchemaInitializer(ConnectionFactory);
        SecretStore = new DpapiSecretStore();
        RecipientRepository = new SqliteRecipientRepository(ConnectionFactory);
        TemplateRepository = new SqliteTemplateRepository(ConnectionFactory);
        ProfileRepository = new SqliteProfileRepository(ConnectionFactory, SecretStore);
        QueueStore = new SqliteCampaignQueueStore(ConnectionFactory);
        MockProvider = new MockEmailProvider();

        Engine = new SendingEngine(
            QueueStore,
            RecipientRepository,
            new SingleMockFactory(MockProvider),
            new TemplateRenderer(),
            new AttachmentValidator(),
            NullLogger<SendingEngine>.Instance);
    }

    public async Task InitializeAsync() => await SchemaInitializer.InitializeAsync();

    public async ValueTask DisposeAsync()
    {
        await MockProvider.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(RootDir))
            {
                Directory.Delete(RootDir, recursive: true);
            }
        }
        catch
        {
            // Ignore transient file lock cleanup issues in temp
        }
    }

    private sealed class SingleMockFactory : IEmailProviderFactory
    {
        private readonly IEmailProvider _provider;
        public SingleMockFactory(IEmailProvider provider) => _provider = provider;
        public IEmailProvider CreateProvider(ProviderType providerType) => _provider;
    }
}
