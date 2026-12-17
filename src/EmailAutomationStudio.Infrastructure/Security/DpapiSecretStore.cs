using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using EmailAutomationStudio.Core.Abstractions;

namespace EmailAutomationStudio.Infrastructure.Security;

/// <summary>
/// Encrypts secrets using Windows DPAPI scoped to the current Windows user.
/// Never stores plaintext or bare Base64 credentials.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class DpapiSecretStore : ISecretStore
{
    private const string Prefix = "dpapi:v1:";
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("EmailAutomationStudio::Secrets::v1");

    public string Protect(string plainText)
    {
        if (string.IsNullOrEmpty(plainText))
        {
            return string.Empty;
        }

        if (IsProtectedPayload(plainText))
        {
            return plainText;
        }

        var rawBytes = Encoding.UTF8.GetBytes(plainText);
        var protectedBytes = ProtectedData.Protect(rawBytes, Entropy, DataProtectionScope.CurrentUser);
        Array.Clear(rawBytes, 0, rawBytes.Length);
        return Prefix + Convert.ToBase64String(protectedBytes);
    }

    public string Unprotect(string protectedPayload)
    {
        if (string.IsNullOrEmpty(protectedPayload))
        {
            return string.Empty;
        }

        if (!IsProtectedPayload(protectedPayload))
        {
            throw new InvalidOperationException("Secret payload is not DPAPI-protected.");
        }

        var payloadBase64 = protectedPayload[Prefix.Length..];
        var protectedBytes = Convert.FromBase64String(payloadBase64);
        var plainBytes = ProtectedData.Unprotect(protectedBytes, Entropy, DataProtectionScope.CurrentUser);
        try
        {
            return Encoding.UTF8.GetString(plainBytes);
        }
        finally
        {
            Array.Clear(plainBytes, 0, plainBytes.Length);
        }
    }

    public bool IsProtectedPayload(string payload) =>
        !string.IsNullOrEmpty(payload) && payload.StartsWith(Prefix, StringComparison.Ordinal);
}
