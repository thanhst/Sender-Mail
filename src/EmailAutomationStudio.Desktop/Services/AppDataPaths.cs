using System.IO;

namespace EmailAutomationStudio.Desktop.Services;

public static class AppDataPaths
{
    public static string BaseDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "EmailAutomationStudio");

    public static string DatabasePath { get; } = Path.Combine(BaseDirectory, "studio.db");
    public static string LogsDirectory { get; } = Path.Combine(BaseDirectory, "logs");
    public static string SettingsPath { get; } = Path.Combine(BaseDirectory, "settings.json");

    public static void EnsureCreated()
    {
        Directory.CreateDirectory(BaseDirectory);
        Directory.CreateDirectory(LogsDirectory);
    }
}
