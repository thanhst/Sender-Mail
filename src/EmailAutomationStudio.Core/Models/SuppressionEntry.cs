namespace EmailAutomationStudio.Core.Models;

/// <summary>
/// Represents an address blocked from receiving emails (opt-out / do-not-send).
/// </summary>
public sealed class SuppressionEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string NormalizedEmail { get; set; } = string.Empty;
    public string Reason { get; set; } = "Opt-out";
    public string Source { get; set; } = "Manual";
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
}
