using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using EmailAutomationStudio.Core.Models;
using EmailAutomationStudio.Core.Services;

namespace EmailAutomationStudio.Desktop.ViewModels;

public sealed partial class RecipientRowViewModel : ObservableObject
{
    public RecipientRowViewModel(Recipient model)
    {
        Model = model;
        _isSelected = false;
    }

    public Recipient Model { get; }

    [ObservableProperty]
    private bool _isSelected;

    public string Id => Model.Id;

    public string EmailAddress
    {
        get => Model.EmailAddress;
        set
        {
            if (Model.EmailAddress != value)
            {
                Model.EmailAddress = value;
                Model.NormalizedEmail = EmailValidator.Normalize(value);
                OnPropertyChanged();
                OnPropertyChanged(nameof(Domain));
            }
        }
    }

    public string? CustomerName
    {
        get => Model.CustomerName;
        set { if (Model.CustomerName != value) { Model.CustomerName = value; OnPropertyChanged(); } }
    }

    public string? CompanyName
    {
        get => Model.CompanyName;
        set { if (Model.CompanyName != value) { Model.CompanyName = value; OnPropertyChanged(); } }
    }

    public string? Department
    {
        get => Model.Department;
        set { if (Model.Department != value) { Model.Department = value; OnPropertyChanged(); } }
    }

    public string? Position
    {
        get => Model.Position;
        set { if (Model.Position != value) { Model.Position = value; OnPropertyChanged(); } }
    }

    public string? PhoneNumber
    {
        get => Model.PhoneNumber;
        set { if (Model.PhoneNumber != value) { Model.PhoneNumber = value; OnPropertyChanged(); } }
    }

    public string? Country
    {
        get => Model.Country;
        set { if (Model.Country != value) { Model.Country = value; OnPropertyChanged(); } }
    }

    public string? GroupName
    {
        get => Model.GroupName;
        set { if (Model.GroupName != value) { Model.GroupName = value; OnPropertyChanged(); } }
    }

    public string? Notes
    {
        get => Model.Notes;
        set { if (Model.Notes != value) { Model.Notes = value; OnPropertyChanged(); } }
    }

    public string? OverrideSubject
    {
        get => Model.OverrideSubject;
        set { if (Model.OverrideSubject != value) { Model.OverrideSubject = value; OnPropertyChanged(); } }
    }

    public string? OverrideBody
    {
        get => Model.OverrideBody;
        set { if (Model.OverrideBody != value) { Model.OverrideBody = value; OnPropertyChanged(); } }
    }

    public string Domain => Model.Domain;
    public string SourceLocation => string.IsNullOrWhiteSpace(Model.SourceWorksheet)
        ? "Manual"
        : $"{Model.SourceWorksheet}!{Model.SourceColumn}{Model.SourceRow}";

    public string AttachmentsDisplay => Model.AttachmentPaths.Count == 0
        ? string.Empty
        : string.Join("; ", Model.AttachmentPaths.Select(Path.GetFileName));

    public string CustomFieldsDisplay => Model.CustomFields.Count == 0
        ? string.Empty
        : string.Join("; ", Model.CustomFields.Select(k => $"{k.Key}={k.Value}"));

    public bool IsSuppressed
    {
        get => Model.IsSuppressed;
        set { if (Model.IsSuppressed != value) { Model.IsSuppressed = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusLabel)); } }
    }

    public CampaignItemStatus? LastSendStatus
    {
        get => Model.LastSendStatus;
        set { if (Model.LastSendStatus != value) { Model.LastSendStatus = value; OnPropertyChanged(); OnPropertyChanged(nameof(StatusLabel)); } }
    }

    public string StatusLabel => IsSuppressed
        ? "Suppressed"
        : LastSendStatus?.ToString() ?? "Ready";
}
