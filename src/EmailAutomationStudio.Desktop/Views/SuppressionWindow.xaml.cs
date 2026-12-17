using System.Windows;
using EmailAutomationStudio.Core.Models;
using EmailAutomationStudio.Desktop.ViewModels;

namespace EmailAutomationStudio.Desktop.Views;

public partial class SuppressionWindow : Window
{
    private readonly MainViewModel _vm;

    public SuppressionWindow(MainViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        SuppressionGrid.ItemsSource = _vm.SuppressionEntries;
    }

    private async void AddClick(object sender, RoutedEventArgs e)
    {
        await _vm.AddSuppressionAsync(EmailBox.Text, ReasonBox.Text);
        EmailBox.Text = string.Empty;
    }

    private async void RemoveClick(object sender, RoutedEventArgs e)
    {
        if (SuppressionGrid.SelectedItem is SuppressionEntry entry)
        {
            await _vm.RemoveSuppressionAsync(entry.NormalizedEmail);
        }
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
