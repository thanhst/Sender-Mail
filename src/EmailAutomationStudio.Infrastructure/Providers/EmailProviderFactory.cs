using EmailAutomationStudio.Core.Abstractions;
using EmailAutomationStudio.Core.Models;
using Microsoft.Extensions.DependencyInjection;

namespace EmailAutomationStudio.Infrastructure.Providers;

public sealed class EmailProviderFactory : IEmailProviderFactory
{
    private readonly IServiceProvider _services;

    public EmailProviderFactory(IServiceProvider services)
    {
        _services = services;
    }

    public IEmailProvider CreateProvider(ProviderType providerType) => providerType switch
    {
        ProviderType.Smtp => _services.GetRequiredService<SmtpEmailProvider>(),
        ProviderType.GmailApi => _services.GetRequiredService<GmailApiEmailProvider>(),
        ProviderType.Mock => _services.GetRequiredService<MockEmailProvider>(),
        ProviderType.AmazonSes => throw new NotImplementedException("Amazon SES provider interface is reserved for future extension."),
        ProviderType.MicrosoftGraph => throw new NotImplementedException("Microsoft Graph provider interface is reserved for future extension."),
        _ => throw new NotSupportedException($"Provider '{providerType}' is not supported.")
    };
}
