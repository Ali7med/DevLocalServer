using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>What pages show with dump() and dd(), newest first (CR-72).</summary>
public sealed partial class DumpsViewModel : ObservableObject, ITabPage
{
    private readonly IDumps _dumps;
    private readonly IFixes _fixes;
    private readonly IDialogService _dialogs;
    private readonly ILogger<DumpsViewModel> _log;
    private SynchronizationContext? _screen;
    private int _waiting;

    public DumpsViewModel(IDumps dumps, IFixes fixes, IDialogService dialogs, ILogger<DumpsViewModel> log)
    {
        _dumps = dumps;
        _fixes = fixes;
        _dialogs = dialogs;
        _log = log;
        isOn = dumps.IsOn;
    }

    public ObservableCollection<DumpItem> Items { get; } = [];

    public ObservableCollection<DumpRepairItem> Repairs { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(State))]
    [NotifyPropertyChangedFor(nameof(Hint))]
    [NotifyPropertyChangedFor(nameof(SwitchText))]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private bool isOn;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    private bool isNothingInstalled;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyText))]
    [NotifyCanExecuteChangedFor(nameof(ClearCommand))]
    private bool hasItems;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle))]
    [NotifyCanExecuteChangedFor(nameof(SwitchCommand))]
    [NotifyCanExecuteChangedFor(nameof(FixCommand))]
    private bool isBusy;

    [ObservableProperty]
    private string statusMessage = string.Empty;

    public bool IsIdle => !IsBusy;

    public string State => IsOn ? Strings.Dumps_On : Strings.Dumps_Off;

    public string Hint => IsOn ? Strings.Dumps_On_Hint : Strings.Dumps_Off_Hint;

    public string SwitchText => IsOn ? Strings.Dumps_TurnOff : Strings.Dumps_TurnOn;

    /// <summary>What to do next while there is nothing to see, or empty.</summary>
    public string EmptyText =>
        HasItems ? string.Empty
        : IsNothingInstalled ? Strings.Dumps_NoneInstalled
        : IsOn ? Strings.Dumps_Empty_On
        : Strings.Dumps_Empty_Off;

    /// <summary>While the page is on the screen. What is caught meanwhile is kept and shown then.</summary>
    public async Task AttachAsync()
    {
        _screen = SynchronizationContext.Current;
        _dumps.Changed += OnChanged;
        Show();
        await LookAsync().ConfigureAwait(true);
    }

    public void Detach() => _dumps.Changed -= OnChanged;

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task SwitchAsync()
    {
        IsBusy = true;

        try
        {
            var result = IsOn
                ? await _dumps.TurnOffAsync().ConfigureAwait(true)
                : await _dumps.TurnOnAsync().ConfigureAwait(true);

            StatusMessage = result.IsSuccess ? string.Empty : OperationText.Describe(result, Strings.Fix_Failed);
        }
        finally
        {
            IsOn = _dumps.IsOn;
            IsBusy = false;
        }

        await LookAsync().ConfigureAwait(true);
    }

    [RelayCommand(CanExecute = nameof(IsIdle))]
    private async Task FixAsync(DumpRepairItem? item)
    {
        if (item is null)
        {
            return;
        }

        IsBusy = true;
        StatusMessage = item.Fix.Doing;

        try
        {
            StatusMessage = await _fixes.ApplyAsync(item.Fix).ConfigureAwait(true) ?? string.Empty;
        }
        finally
        {
            IsBusy = false;
        }

        await LookAsync().ConfigureAwait(true);
    }

    [RelayCommand(CanExecute = nameof(HasItems))]
    private void Clear() => _dumps.Clear();

    [RelayCommand]
    private void Copy(DumpValueItem? value)
    {
        if (value is not null)
        {
            StatusMessage = _dialogs.Copy(value.All) ? string.Empty : Strings.Dumps_CopyFailed;
        }
    }

    [RelayCommand]
    private void OpenFile(DumpItem? item)
    {
        if (item is not null)
        {
            StatusMessage = _dialogs.OpenTextFile(item.File) ? string.Empty : Strings.Format(nameof(Strings.Dumps_OpenFailed), item.File);
        }
    }

    /// <summary>Which installations can send. Those installed since the last look are told where to.</summary>
    private async Task LookAsync()
    {
        try
        {
            var sources = await _dumps.RefreshAsync().ConfigureAwait(true);
            Repairs.Clear();

            foreach (var repair in sources.NeedRepair)
            {
                Repairs.Add(new DumpRepairItem(Strings.Format(nameof(Strings.Dumps_NeedsRepair), repair.Name), Fixes.Describe(repair)));
            }

            IsNothingInstalled = sources is { Ready: 0, NeedRepair.Count: 0 };
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "The installations that can send could not be read");
            StatusMessage = Strings.Dumps_LoadFailed;
        }
    }

    private void OnChanged(object? sender, EventArgs e)
    {
        // A page with a loop sends hundreds at once; they are drawn together.
        if (Interlocked.Exchange(ref _waiting, 1) == 1)
        {
            return;
        }

        if (_screen is { } screen)
        {
            screen.Post(_ => Show(), null);
        }
        else
        {
            Show();
        }
    }

    private void Show()
    {
        Interlocked.Exchange(ref _waiting, 0);
        var caught = _dumps.Caught;

        // The ones already there stay as they are, so what the user selected or scrolled to survives.
        var known = _shown.Count > 0 && caught.Count > 0 ? Index(caught, _shown[0]) : -1;

        if (known < 0)
        {
            Items.Clear();
            known = caught.Count;
        }

        for (var index = known - 1; index >= 0; index--)
        {
            Items.Insert(0, new DumpItem(caught[index]));
        }

        while (Items.Count > caught.Count)
        {
            Items.RemoveAt(Items.Count - 1);
        }

        _shown = caught;
        HasItems = Items.Count > 0;
    }

    private IReadOnlyList<CaughtDump> _shown = [];

    private static int Index(IReadOnlyList<CaughtDump> all, CaughtDump wanted)
    {
        for (var index = 0; index < all.Count; index++)
        {
            if (ReferenceEquals(all[index], wanted))
            {
                return index;
            }
        }

        return -1;
    }
}
