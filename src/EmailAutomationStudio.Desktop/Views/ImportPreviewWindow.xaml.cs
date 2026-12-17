using System.Collections.ObjectModel;
using System.Windows;
using EmailAutomationStudio.Core.Abstractions;
using EmailAutomationStudio.Core.Models;

namespace EmailAutomationStudio.Desktop.Views;

public partial class ImportPreviewWindow : Window
{
    private readonly IRecipientImporter _importer;
    private readonly string _filePath;
    private bool _isInitializing = true;
    private ImportPreviewResult? _latestResult;

    public ObservableCollection<ColumnMappingRule> MappingRules { get; } = new();
    public IReadOnlyList<Recipient> ConfirmedRecipients { get; private set; } = Array.Empty<Recipient>();

    public ImportPreviewWindow(IRecipientImporter importer, string filePath)
    {
        InitializeComponent();
        _importer = importer;
        _filePath = filePath;
        FilePathText.Text = filePath;
        MappingGrid.ItemsSource = MappingRules;
        Loaded += OnLoadedAsync;
    }

    private async void OnLoadedAsync(object sender, RoutedEventArgs e)
    {
        try
        {
            var sheets = await _importer.GetWorksheetsAsync(_filePath);
            WorksheetCombo.ItemsSource = sheets;
            if (sheets.Count > 0)
            {
                WorksheetCombo.SelectedIndex = 0;
            }

            _isInitializing = false;
            await RunPreviewAsync(useCurrentMappings: false);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Failed to read file: {ex.Message}", "Import Error", MessageBoxButton.OK, MessageBoxImage.Error);
            DialogResult = false;
        }
    }

    private async void OptionsChanged(object sender, RoutedEventArgs e)
    {
        if (_isInitializing) return;
        WorksheetCombo.IsEnabled = ScanAllCheck.IsChecked != true;
        await RunPreviewAsync(useCurrentMappings: false);
    }

    private async void RefreshPreviewClick(object sender, RoutedEventArgs e)
    {
        await RunPreviewAsync(useCurrentMappings: true);
    }

    private async Task RunPreviewAsync(bool useCurrentMappings)
    {
        var options = new ImportOptions
        {
            ScanAllWorksheets = ScanAllCheck.IsChecked == true,
            SelectedWorksheet = WorksheetCombo.SelectedItem as string,
            HasHeaderRow = HasHeaderCheck.IsChecked == true,
            ColumnMappings = useCurrentMappings ? MappingRules.ToList() : Array.Empty<ColumnMappingRule>()
        };

        var preview = await Task.Run(() => _importer.PreviewImportAsync(_filePath, options));
        _latestResult = preview;

        if (!useCurrentMappings)
        {
            MappingRules.Clear();
            foreach (var rule in preview.SuggestedMappings)
            {
                MappingRules.Add(rule);
            }
        }

        SummaryTotalText.Text = $"Detected: {preview.TotalDetectedEmails}";
        SummaryValidText.Text = $"Valid: {preview.ValidCount}";
        SummaryDupText.Text = $"Duplicates: {preview.DuplicateCount}";
        SummaryInvalidText.Text = $"Invalid: {preview.InvalidCount}";
        SummarySuppressedText.Text = $"Suppressed: {preview.SuppressedCount}";
        PreviewGrid.ItemsSource = preview.PreviewRows.Take(2000).ToList();
        ConfirmButton.IsEnabled = preview.ValidCount > 0;
    }

    private void ConfirmClick(object sender, RoutedEventArgs e)
    {
        ConfirmedRecipients = _latestResult?.ValidRecipients ?? Array.Empty<Recipient>();
        DialogResult = true;
    }

    private void CancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
