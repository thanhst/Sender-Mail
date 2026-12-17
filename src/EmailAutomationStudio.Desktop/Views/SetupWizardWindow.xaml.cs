using System.Windows;
using EmailAutomationStudio.Desktop.Services;
using EmailAutomationStudio.Desktop.ViewModels;

namespace EmailAutomationStudio.Desktop.Views;

public partial class SetupWizardWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly ThemeService _themeService;

    public SetupWizardWindow(MainViewModel vm, ThemeService themeService)
    {
        InitializeComponent();
        _vm = vm;
        _themeService = themeService;
        DataFolderText.Text = $"Workspace Directory: {AppDataPaths.BaseDirectory}\nSQLite Database: {AppDataPaths.DatabasePath}\nLogs Directory: {AppDataPaths.LogsDirectory}";
        WizardTabs.SelectionChanged += (_, _) =>
        {
            NextFinishButton.Content = WizardTabs.SelectedIndex == WizardTabs.Items.Count - 1 ? "Finish" : "Next";
        };
    }

    private void BackClick(object sender, RoutedEventArgs e)
    {
        if (WizardTabs.SelectedIndex > 0)
        {
            WizardTabs.SelectedIndex--;
        }
    }

    private async void NextOrFinishClick(object sender, RoutedEventArgs e)
    {
        if (WizardTabs.SelectedIndex < WizardTabs.Items.Count - 1)
        {
            WizardTabs.SelectedIndex++;
            return;
        }

        if (PresetGmailSmtpRadio.IsChecked == true)
            _vm.ApplyGmailSmtpPresetCommand.Execute(null);
        else if (PresetOutlookRadio.IsChecked == true)
            _vm.ApplyOutlookSmtpPresetCommand.Execute(null);
        else if (PresetGmailApiRadio.IsChecked == true)
            _vm.ApplyGmailApiPresetCommand.Execute(null);

        if (_vm.SelectedProfile is not null)
        {
            await _vm.SaveProfileCommand.ExecuteAsync(null);
        }

        var settings = _themeService.LoadSettings();
        settings.HasCompletedSetupWizard = true;
        _themeService.SaveSettings(settings);
        Close();
    }

    private void SkipClick(object sender, RoutedEventArgs e)
    {
        var settings = _themeService.LoadSettings();
        settings.HasCompletedSetupWizard = true;
        _themeService.SaveSettings(settings);
        Close();
    }
}
