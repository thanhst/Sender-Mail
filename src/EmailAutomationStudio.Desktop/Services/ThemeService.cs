using System.IO;
using System.Text.Json;
using System.Windows;

namespace EmailAutomationStudio.Desktop.Services;

public sealed class AppSettings
{
    public bool IsDarkTheme { get; set; }
    public bool HasCompletedSetupWizard { get; set; }
}

public sealed class ThemeService
{
    private readonly string _settingsPath;

    public ThemeService(string settingsPath)
    {
        _settingsPath = settingsPath;
    }

    public bool IsDarkTheme { get; private set; }

    public AppSettings LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                var json = File.ReadAllText(_settingsPath);
                return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch
        {
            // Fall back to defaults on corrupt settings file
        }

        return new AppSettings();
    }

    public void SaveSettings(AppSettings settings)
    {
        var dir = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(_settingsPath, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true }));
    }

    public void ApplyTheme(bool isDark)
    {
        IsDarkTheme = isDark;
        if (Application.Current is null)
        {
            return;
        }

        var uri = new Uri(isDark ? "Themes/DarkTheme.xaml" : "Themes/LightTheme.xaml", UriKind.Relative);
        var dict = new ResourceDictionary { Source = uri };

        var merged = Application.Current.Resources.MergedDictionaries;
        var existing = merged.FirstOrDefault(d => d.Source?.OriginalString.Contains("Theme.xaml", StringComparison.OrdinalIgnoreCase) == true);
        if (existing is not null)
        {
            merged.Remove(existing);
        }

        merged.Insert(0, dict);

        var settings = LoadSettings();
        settings.IsDarkTheme = isDark;
        SaveSettings(settings);
    }
}
