using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;

namespace DevServer.App.ViewModels;

/// <summary>One module of an installation, with a switch (CR-62).</summary>
public sealed partial class PackageModuleItem : ObservableObject
{
    private readonly PackageModule _module;

    public PackageModuleItem(PackageModule module)
    {
        _module = module;
    }

    public string Name => _module.Name;

    /// <summary>A product has a name; the others are called what the settings file calls them.</summary>
    public string Title => _module.Addition is { } addition
        ? $"{addition.Title} \u2066{_module.Version ?? addition.Version}\u2069".TrimEnd()
        : Name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Note))]
    [NotifyPropertyChangedFor(nameof(HasNote))]
    [NotifyPropertyChangedFor(nameof(FetchText))]
    [NotifyPropertyChangedFor(nameof(CanFetch))]
    private bool isOn;

    /// <summary>Whether it is on because the user wrote it into the settings file.</summary>
    public bool IsSetByUser => _module.IsSetByUser;

    public bool IsPresent => _module.IsPresent;

    private string? Newer => _module.Addition?.Version is { } newest && newest != _module.Version ? newest : null;

    public bool CanSwitch => !IsSetByUser && (IsPresent || Newer is not null);

    /// <summary>What it is for, in a sentence, or empty.</summary>
    public string Hint => _module.Addition is null ? string.Empty : PackageText.ModuleHint(Name);

    public bool HasHint => Hint.Length > 0;

    /// <summary>Why it cannot be switched, or what switching it does first.</summary>
    public string Note =>
        IsSetByUser ? Strings.Packages_Modules_ByUser
        : !CanSwitch ? Strings.Packages_Modules_NotAvailable
        : IsOn && !IsPresent ? Strings.Packages_Modules_WillDownload
        : string.Empty;

    public bool HasNote => Note.Length > 0;

    /// <summary>Whether turning it on has to download it first.</summary>
    public bool NeedsFetch => IsOn && !IsPresent && Newer is not null;

    /// <summary>Whether a newer one than the one in use is known.</summary>
    public bool CanFetch => IsPresent && IsOn && Newer is not null;

    public string FetchText => Strings.Format(nameof(Strings.Packages_Update_To), $"\u2066{Newer}\u2069");
}
