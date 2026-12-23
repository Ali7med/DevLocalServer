using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Modules.ServiceManager;
using Microsoft.Extensions.Logging;

namespace DevServer.App.ViewModels;

/// <summary>
/// What is going on, apart from what is merely installed (CR-82).
/// </summary>
/// <remarks>
/// Several versions side by side are what this application is for, and most of them rest. Listed
/// together, the three that run are hard to find among the nine that do not.
/// </remarks>
public sealed partial class HomeViewModel
{
    /// <summary>What runs, what stopped by itself, and what was pressed here.</summary>
    public ObservableCollection<HomeServiceItem> ActiveServices { get; } = [];

    /// <summary>The rest of <see cref="Services"/>, one press away.</summary>
    public ObservableCollection<HomeServiceItem> RestingServices { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(RestingText))]
    private bool isRestingOpen;

    /// <summary>How many run, beside the heading. Empty when none does.</summary>
    [ObservableProperty]
    private string runningText = string.Empty;

    /// <summary>That nothing runs, and what did the last time. Empty while something does.</summary>
    [ObservableProperty]
    private string restingNotice = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartAgainCommand))]
    private bool hasLastSet;

    public bool HasResting => RestingServices.Count > 0;

    public string RestingText => IsRestingOpen
        ? Strings.Home_Services_HideResting
        : Strings.Format(nameof(Strings.Home_Services_ShowResting), RestingServices.Count);

    [RelayCommand]
    private void ToggleResting() => IsRestingOpen = !IsRestingOpen;

    private bool CanStartAgain => IsIdle && HasLastSet;

    /// <summary>Starts what ran before everything was stopped, or before the computer was turned off.</summary>
    [RelayCommand(CanExecute = nameof(CanStartAgain))]
    private async Task StartAgainAsync()
    {
        var set = LastSet();
        IsBusy = true;

        try
        {
            foreach (var item in set)
            {
                item.WasPressed = true;
            }

            Arrange();

            // One after the other: each is seen to answer, and two never reach for one port.
            foreach (var item in set)
            {
                await item.ControlAsync(
                    Strings.Services_Starting,
                    shouldRun: true,
                    () => _services.StartAsync(new ServiceStartRequest { Subject = item.Subject, RequestedBy = ServiceRequester.Person }),
                    _log).ConfigureAwait(true);
            }
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshServiceStatesAsync().ConfigureAwait(true);
        await RememberAsync().ConfigureAwait(true);
        await ReadProjectsAsync().ConfigureAwait(true);
    }

    private bool CanOpenTool(HomeServiceTool? choice) => IsIdle && choice is not null;

    /// <summary>Opens a page on the service it was pressed on, starting what the page needs.</summary>
    [RelayCommand(CanExecute = nameof(CanOpenTool))]
    private async Task OpenToolAsync(HomeServiceTool choice)
    {
        IsBusy = true;
        StatusMessage = string.Empty;

        try
        {
            var opened = await _tools.OpenAsync(choice.Tool.PackageId, choice.Service.Subject).ConfigureAwait(true);

            if (opened.Value is { } page)
            {
                _dialogs.OpenPage(page);
            }
            else if (opened.Problems.Count > 0)
            {
                StatusMessage = ProblemText.Describe(opened.Problems[0]);
            }
        }
        catch (Exception ex)
        {
            _log.LogError(ex, "{Tool} could not be opened", choice.Tool.PackageId.Value);
            StatusMessage = Strings.Services_ControlFailed;
        }
        finally
        {
            IsBusy = false;
        }

        await RefreshServiceStatesAsync().ConfigureAwait(true);
    }

    /// <summary>
    /// Asks the machine again while the page is open, and draws only what changed: a service that
    /// crashed, or one a Project or another window started.
    /// </summary>
    internal async Task LookAgainAsync()
    {
        if (!IsIdle || !HasLoaded || ProjectList.IsBusy || Services.Count == 0)
        {
            return;
        }

        try
        {
            var shown = Services.ToArray();
            var subjects = shown.Select(service => service.Subject).ToArray();
            var reports = await Task.Run(() => _services.StatusAsync(subjects, CancellationToken.None)).ConfigureAwait(true);

            // Something was pressed, or the page was read again, while the machine was asked.
            if (IsIdle && !ProjectList.IsBusy && Services.SequenceEqual(shown) &&
                reports.Zip(shown).Any(pair => pair.Second.IsNews(pair.First)))
            {
                await RefreshServiceStatesAsync().ConfigureAwait(true);
            }
        }
        catch (Exception ex)
        {
            // Nobody asked for this look, so nobody is told that it failed.
            _log.LogWarning(ex, "The service states could not be looked at");
        }
    }

    /// <summary>What a page that has just been read adds to its rows.</summary>
    private async Task DescribeServicesAsync(CancellationToken cancellationToken)
    {
        var uses = await _uses.ProjectsAsync(cancellationToken).ConfigureAwait(true);

        foreach (var item in Services)
        {
            var installation = item.Subject.Installation;
            var version = new SuppliedPackage { PackageId = installation.PackageId, Version = installation.Version };
            item.Uses([.. uses[version]], uses.Count > 0);
            item.Offer(await _tools.ForAsync(installation.PackageId, cancellationToken).ConfigureAwait(true));
        }

        await RememberAsync(cancellationToken).ConfigureAwait(true);
        IsRestingOpen = ActiveServices.Count == 0 && !HasLastSet;
    }

    /// <summary>
    /// Keeps what runs. Not when something was only stopped: whoever stops three one by one wants
    /// the three back.
    /// </summary>
    private async Task RememberAsync(CancellationToken cancellationToken = default)
    {
        await _uses.RememberAsync(
            [.. Services.Where(service => service.IsRunning).Select(service => service.ServiceName)], cancellationToken).ConfigureAwait(true);
        Arrange();
    }

    /// <summary>A Project was started or stopped, and that is done to its servers.</summary>
    private async Task FollowProjectsAsync()
    {
        await RefreshServiceStatesAsync().ConfigureAwait(true);

        if (Services.Any(service => service.IsRunning && !_uses.Last.Contains(service.ServiceName)))
        {
            await RememberAsync().ConfigureAwait(true);
        }
    }

    private HomeServiceItem[] LastSet() =>
        [.. Services.Where(service => service is { IsRegistered: true, IsRunning: false } && _uses.Last.Contains(service.ServiceName))];

    /// <summary>Puts every row where its state belongs. A row that stays where it is, is not touched.</summary>
    private void Arrange()
    {
        foreach (var item in Services)
        {
            item.ShowUses();
        }

        Show(ActiveServices, [.. Services.Where(service => service.IsActive)]);
        Show(RestingServices, [.. Services.Where(service => !service.IsActive)]);

        var running = Services.Count(service => service.IsRunning);
        var last = running == 0 ? LastSet() : [];

        HasLastSet = last.Length > 0;
        RunningText = running > 0 ? Strings.Format(nameof(Strings.Home_Services_Running), running) : string.Empty;
        RestingNotice = running > 0 || Services.Count == 0 ? string.Empty
            : last.Length > 0 ? Strings.Format(
                nameof(Strings.Home_Services_Last), string.Join(", ", last.Select(item => $"{item.PackageName} {item.Version}")))
            : Strings.Home_Services_NoneRunning;

        OnPropertyChanged(nameof(HasResting));
        OnPropertyChanged(nameof(RestingText));
    }

    private static void Show(ObservableCollection<HomeServiceItem> shown, List<HomeServiceItem> wanted)
    {
        foreach (var gone in shown.Except(wanted).ToArray())
        {
            shown.Remove(gone);
        }

        for (var index = 0; index < wanted.Count; index++)
        {
            if (index >= shown.Count || !ReferenceEquals(shown[index], wanted[index]))
            {
                shown.Insert(index, wanted[index]);
            }
        }
    }
}
