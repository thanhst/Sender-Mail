using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using EmailAutomationStudio.Core.Abstractions;
using EmailAutomationStudio.Desktop.Services;
using EmailAutomationStudio.Desktop.ViewModels;
using EmailAutomationStudio.Desktop.Views;
using Microsoft.Win32;

namespace EmailAutomationStudio.Desktop;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly IRecipientImporter _importer;
    private readonly ThemeService _themeService;

    public MainWindow(MainViewModel vm, IRecipientImporter importer, ThemeService themeService)
    {
        InitializeComponent();
        _vm = vm;
        _importer = importer;
        _themeService = themeService;
        DataContext = _vm;

        _vm.PropertyChanged += OnViewModelPropertyChanged;
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.PreviewRenderedBodyHtml))
        {
            NavigatePreview(_vm.PreviewRenderedBodyHtml);
        }
    }

    private void NavigatePreview(string html)
    {
        try
        {
            var doc = $"<!DOCTYPE html><html><head><meta charset='utf-8'><style>body{{font-family:Segoe UI,sans-serif;font-size:14px;padding:12px;margin:0;}}</style></head><body>{html}</body></html>";
            PreviewBrowser.NavigateToString(doc);
        }
        catch
        {
            // Ignore WebBrowser transient navigation errors during rapid edits
        }
    }

    private void NavChecked(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton rb && int.TryParse(rb.Tag?.ToString(), out var idx))
        {
            _vm.SelectedTabIndex = idx;
        }
    }

    private async void ImportRecipientsClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Filter = "Recipient Lists (*.xlsx;*.xls;*.csv;*.txt)|*.xlsx;*.xls;*.csv;*.txt|All files (*.*)|*.*",
            Title = "Import Recipients"
        };

        if (dialog.ShowDialog(this) != true) return;

        var previewWin = new ImportPreviewWindow(_importer, dialog.FileName) { Owner = this };
        if (previewWin.ShowDialog() == true && previewWin.ConfirmedRecipients.Count > 0)
        {
            await _vm.CommitImportedRecipientsAsync(previewWin.ConfirmedRecipients);
        }
    }

    private async void ExportXlsxClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "Excel Workbook (*.xlsx)|*.xlsx",
            FileName = $"recipients_{DateTime.Now:yyyyMMdd_HHmm}.xlsx"
        };
        if (dialog.ShowDialog(this) == true)
        {
            await _vm.ExportRecipientsAsync(dialog.FileName, isXlsx: true);
        }
    }

    private async void ExportCsvClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "CSV File (*.csv)|*.csv",
            FileName = $"recipients_{DateTime.Now:yyyyMMdd_HHmm}.csv"
        };
        if (dialog.ShowDialog(this) == true)
        {
            await _vm.ExportRecipientsAsync(dialog.FileName, isXlsx: false);
        }
    }

    private async void ExportReportClick(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Filter = "CSV Report (*.csv)|*.csv",
            FileName = $"campaign_report_{DateTime.Now:yyyyMMdd_HHmm}.csv"
        };
        if (dialog.ShowDialog(this) == true)
        {
            await _vm.ExportSelectedCampaignReportAsync(dialog.FileName);
        }
    }

    private void OpenSuppressionClick(object sender, RoutedEventArgs e)
    {
        var win = new SuppressionWindow(_vm) { Owner = this };
        win.ShowDialog();
    }

    private void OpenWizardClick(object sender, RoutedEventArgs e)
    {
        var win = new SetupWizardWindow(_vm, _themeService) { Owner = this };
        win.ShowDialog();
    }

    private void InsertVariableClick(object sender, RoutedEventArgs e)
    {
        if (sender is not Button btn || btn.Tag is not string token) return;
        var caret = BodySourceBox.CaretIndex;
        var current = _vm.BodyHtml ?? string.Empty;
        _vm.BodyHtml = current.Insert(Math.Clamp(caret, 0, current.Length), token);
        BodySourceBox.CaretIndex = Math.Clamp(caret + token.Length, 0, _vm.BodyHtml.Length);
    }

    private void SyncRichToHtmlClick(object sender, RoutedEventArgs e)
    {
        var range = new TextRange(BodyRichEditor.Document.ContentStart, BodyRichEditor.Document.ContentEnd);
        var lines = range.Text
            .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
            .Select(line => $"<p>{System.Net.WebUtility.HtmlEncode(line)}</p>");
        _vm.BodyHtml = string.Join(Environment.NewLine, lines);
        _vm.BodyText = range.Text.Trim();
    }

    private void AddAttachmentClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Multiselect = true,
            Title = "Select Email Attachments"
        };
        if (dialog.ShowDialog(this) == true)
        {
            _vm.AddGlobalAttachments(dialog.FileNames);
        }
    }

    private void AttachmentDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void AttachmentDrop(object sender, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            _vm.AddGlobalAttachments(files.Where(File.Exists));
        }
    }

    private void SmtpPasswordChanged(object sender, RoutedEventArgs e)
    {
        if (sender is PasswordBox pb)
        {
            _vm.SmtpPasswordInput = pb.Password;
        }
    }
}
