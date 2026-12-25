using System.Windows.Controls;
using System.Windows.Input;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.Startup;
using DevServer.App.ViewModels;
using DevServer.App.Views;
using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The entries of the menu, those at its foot, the tabs behind one of them, and that every way to a page leads there.</summary>
[Collection(WpfApplicationCollection.Name)]
public sealed class MenuTests(WpfApplication wpf)
{
    [Fact]
    public void Home_comes_first_downloads_and_settings_last_and_mail_only_where_something_catches_it()
    {
        ScreensTests.Open(wpf, AppLanguage.English, filled: true, async (_, window) =>
        {
            var shell = (ShellViewModel)window.DataContext;
            await shell.LookingForMail;

            Assert.Equal(
                [
                    Strings.Nav_Home, Strings.Nav_Projects, Strings.Nav_Databases, Strings.Nav_Mail, Strings.Nav_Packages, Strings.Nav_Services,
                    Strings.Nav_Environments, Strings.Nav_Problems, Strings.Nav_Downloads, Strings.Nav_Settings,
                ],
                shell.NavigationItems.Select(item => item.Title));
            Assert.Equal([.. Enumerable.Range(1, 9).Select(place => $"Ctrl+{place}"), null], shell.NavigationItems.Select(item => item.Keys));
            Assert.IsType<HomeViewModel>(shell.CurrentViewModel);
        });

        ScreensTests.Open(wpf, AppLanguage.English, filled: false, async (_, window) =>
        {
            var shell = (ShellViewModel)window.DataContext;
            await shell.LookingForMail;

            Assert.Equal(
                [
                    Strings.Nav_Home, Strings.Nav_Projects, Strings.Nav_Databases, Strings.Nav_Packages, Strings.Nav_Services,
                    Strings.Nav_Problems, Strings.Nav_Downloads, Strings.Nav_Settings,
                ],
                shell.NavigationItems.Select(item => item.Title));
            Assert.Equal([Strings.Nav_Downloads, Strings.Nav_Settings], shell.NavigationItems.Where(item => item.IsAtFoot).Select(item => item.Title));
        });
    }

    /// <remarks>At the least height of the window, where all ten are there, and in a higher one.</remarks>
    [Fact]
    public void The_foot_of_the_menu_stands_at_its_lower_end_and_nothing_covers_anything() => ScreensTests.Open(wpf, AppLanguage.English, filled: true, async (_, window) =>
    {
        await ((ShellViewModel)window.DataContext).LookingForMail;

        foreach (var height in new[] { window.MinHeight, 1000 })
        {
            window.Height = height;
            await WpfApplication.SettleAsync();
            var menu = ScreensTests.Under(window).OfType<ListBox>().First(list => list.Items.OfType<NavigationItem>().Any());
            var rows = ScreensTests.Under(menu).OfType<ListBoxItem>().Select(row =>
                (Item: (NavigationItem)row.DataContext, Top: row.TranslatePoint(default, menu).Y, row.ActualHeight)).ToArray();

            Assert.Equal(10, rows.Length);
            Assert.All(rows.Zip(rows.Skip(1)), pair => Assert.True(pair.Second.Top >= pair.First.Top + pair.First.ActualHeight, $"{pair.Second.Item.Title} at {height}"));
            Assert.InRange(rows[^1].Top + rows[^1].ActualHeight, menu.ActualHeight - 12, menu.ActualHeight);
            Assert.True(height < 1000 || rows[^2].Top - rows[^3].Top > 100, "Downloads does not stand apart.");
        }
    });

    [Fact]
    public void Every_page_that_is_asked_for_by_name_is_under_its_entry_and_behind_its_tab() => ScreensTests.Open(wpf, AppLanguage.English, filled: true, async (services, window) =>
    {
        var shell = (ShellViewModel)window.DataContext;
        await shell.LookingForMail;
        var navigation = services.GetRequiredService<INavigationService>();

        (Type Page, string Entry, string? Tab)[] places =
        [
            (typeof(LogsViewModel), Strings.Nav_Problems, Strings.Nav_Errors),
            (typeof(DumpsViewModel), Strings.Nav_Problems, Strings.Nav_Dumps),
            (typeof(DiagnosticsViewModel), Strings.Nav_Problems, Strings.Nav_Check),
            (typeof(HomeViewModel), Strings.Nav_Home, null),
            (typeof(PackagesViewModel), Strings.Nav_Packages, null),
            (typeof(PackageBrowserViewModel), Strings.Nav_Packages, null),
            (typeof(ServicesViewModel), Strings.Nav_Services, null),
            (typeof(DownloadsViewModel), Strings.Nav_Downloads, null),
            (typeof(EnvironmentsViewModel), Strings.Nav_Environments, null),
            (typeof(ProjectsViewModel), Strings.Nav_Projects, null),
            (typeof(MailViewModel), Strings.Nav_Mail, null),
            (typeof(SettingsViewModel), Strings.Nav_Settings, null),
        ];

        foreach (var (page, entry, tab) in places)
        {
            navigation.NavigateTo(page);
            Assert.Equal((page, entry, tab), (shell.CurrentViewModel?.GetType(), shell.SelectedItem?.Title, shell.SelectedItem?.Tabs.SingleOrDefault(item => item.IsCurrent)?.Title));
            Assert.Equal(tab is not null, shell.HasTabs);
            await WpfApplication.SettleAsync();
        }
    });

    /// <remarks>With the focus on the window, where it goes when the card that was pressed leaves the screen.</remarks>
    [Fact]
    public void Alt_and_the_left_arrow_lead_back_from_a_project_wherever_the_focus_is() => ScreensTests.Open(wpf, AppLanguage.English, filled: true, async (_, window) =>
    {
        var shell = (ShellViewModel)window.DataContext;
        shell.SelectedItem = Entry(shell, Strings.Nav_Projects);
        var projects = Assert.IsType<ProjectsViewModel>(shell.CurrentViewModel);
        await ScreensTests.ReadAsync(projects, filled: true);
        projects.OpenCommand.Execute(projects.Projects[0]);
        await WpfApplication.SettleAsync();
        Assert.Equal(ProjectsMode.Project, projects.Mode);

        var back = Assert.Single(window.InputBindings.OfType<KeyBinding>(), keys => keys is { Key: Key.Left, Modifiers: ModifierKeys.Alt });
        back.Command.Execute(null);
        Assert.Equal(ProjectsMode.List, projects.Mode);
    });

    /// <remarks>Going down the menu with the arrow keys chooses every entry on the way.</remarks>
    [Fact]
    public void Mail_opens_for_whoever_stays_and_not_for_whoever_comes_past() => ScreensTests.Open(wpf, AppLanguage.English, filled: true, async (services, window) =>
    {
        var shell = (ShellViewModel)window.DataContext;
        await shell.LookingForMail;
        var dialogs = (FakeDialogService)services.GetRequiredService<IDialogService>();

        shell.SelectedItem = Entry(shell, Strings.Nav_Mail);
        await WpfApplication.SettleAsync();
        shell.SelectedItem = Entry(shell, Strings.Nav_Problems);
        await Task.Delay(MailView.Passing + TimeSpan.FromMilliseconds(200));
        Assert.Empty(dialogs.OpenedPages);

        shell.SelectedItem = Entry(shell, Strings.Nav_Mail);

        for (var look = 0; look < 50 && dialogs.OpenedPages.Count == 0; look++)
        {
            await Task.Delay(100);
        }

        Assert.Single(dialogs.OpenedPages);
    });

    /// <remarks>As after a change of the language, which is made in Settings and used to lead away from there.</remarks>
    [Fact]
    public void A_window_that_takes_the_place_of_another_goes_on_where_that_one_was() => ScreensTests.Open(wpf, AppLanguage.English, filled: true, async (services, window) =>
    {
        var before = (ShellViewModel)window.DataContext;
        services.GetRequiredService<INavigationService>().NavigateTo(typeof(SettingsViewModel));
        var left = before.CurrentViewModel;
        await WpfApplication.SettleAsync();

        var next = App.App.InPlaceOf(window, services.GetRequiredService<ShellWindow>);
        var after = (ShellViewModel)next.DataContext;

        try
        {
            Assert.IsType<SettingsViewModel>(after.CurrentViewModel);
            Assert.Equal(Strings.Nav_Settings, after.SelectedItem?.Title);

            // The page of the new window is not shown in the old one as well.
            Assert.NotSame(left, after.CurrentViewModel);
            Assert.Same(left, before.CurrentViewModel);
        }
        finally
        {
            next.Close();
        }
    });

    [Fact]
    public void A_tab_and_an_entry_are_found_as_they_were_left() => ScreensTests.Open(wpf, AppLanguage.English, filled: true, async (services, window) =>
    {
        var shell = (ShellViewModel)window.DataContext;
        var (problems, programs) = (Entry(shell, Strings.Nav_Problems), Entry(shell, Strings.Nav_Packages));

        shell.SelectedItem = problems;
        var logs = Assert.IsType<LogsViewModel>(shell.CurrentViewModel);
        await ScreensTests.ReadAsync(logs, filled: true);
        var chosen = logs.Selected = logs.Sources[3];
        logs.Search = "port";

        shell.ShowTabCommand.Execute(problems.Tabs[1]);
        Assert.IsType<DumpsViewModel>(shell.CurrentViewModel);
        await WpfApplication.SettleAsync();
        shell.ShowTabCommand.Execute(problems.Tabs[0]);
        await ScreensTests.ReadAsync(logs, filled: true);
        Assert.Same(logs, shell.CurrentViewModel);
        Assert.Equal((chosen, "port"), (logs.Selected, logs.Search));

        // Packages is left on a page inside it, and with something chosen in the list.
        shell.SelectedItem = programs;
        var packages = Assert.IsType<PackagesViewModel>(shell.CurrentViewModel);
        await ScreensTests.ReadAsync(packages, filled: true);
        packages.SearchTerm = "my";
        packages.SelectedPackage = packages.Packages.Single(row => row.Name == "MySQL");
        services.GetRequiredService<INavigationService>().NavigateTo(typeof(PackageBrowserViewModel));
        await WpfApplication.SettleAsync();
        shell.SelectedItem = problems;
        Assert.Same(logs, shell.CurrentViewModel);
        shell.SelectedItem = programs;
        Assert.IsType<PackageBrowserViewModel>(shell.CurrentViewModel);

        // The catalog itself leads back out of it.
        ((PackageBrowserViewModel)shell.CurrentViewModel).GoBackCommand.Execute(null);
        await ScreensTests.ReadAsync(packages, filled: true);
        Assert.Same(packages, shell.CurrentViewModel);
        Assert.Equal(("my", "MySQL"), (packages.SearchTerm, packages.SelectedPackage?.Name));

        // What was checked is not checked again only because somebody came back.
        shell.ShowTabCommand.Execute(problems.Tabs[2]);
        var check = Assert.IsType<DiagnosticsViewModel>(shell.CurrentViewModel);
        await WpfApplication.SettleAsync();
        await check.RunCommand.ExecutionTask!;
        var found = check.Findings.ToArray();
        shell.SelectedItem = programs;
        await WpfApplication.SettleAsync();
        shell.SelectedItem = problems;
        await WpfApplication.SettleAsync();
        Assert.Same(check, shell.CurrentViewModel);
        Assert.Equal(found, check.Findings);

        // Another language makes them anew.
        services.GetRequiredService<INavigationService>().Forget();
        services.GetRequiredService<INavigationService>().NavigateTo(typeof(LogsViewModel));
        Assert.NotSame(logs, shell.CurrentViewModel);
    });

    [Fact]
    public void The_page_for_advanced_users_comes_and_goes_with_the_switch() => ScreensTests.Open(wpf, AppLanguage.English, filled: false, async (services, window) =>
    {
        var shell = (ShellViewModel)window.DataContext;
        Assert.DoesNotContain(shell.NavigationItems, item => item.ViewModelType == typeof(EnvironmentsViewModel));

        shell.SelectedItem = Entry(shell, Strings.Nav_Settings);
        var settings = Assert.IsType<SettingsViewModel>(shell.CurrentViewModel);
        settings.ShowsAdvanced = true;
        await settings.Applying;
        await WpfApplication.SettleAsync();

        // Behind the services, and what follows has other keys now, which its row says too.
        var environments = Entry(shell, Strings.Nav_Environments);
        Assert.Equal(shell.NavigationItems.IndexOf(Entry(shell, Strings.Nav_Services)) + 1, shell.NavigationItems.IndexOf(environments));
        var problems = Entry(shell, Strings.Nav_Problems);
        Assert.Equal($"Ctrl+{shell.NavigationItems.IndexOf(problems) + 1}", problems.Keys);
        Assert.Equal(problems.Keys, ScreensTests.Under(window).OfType<ListBoxItem>().Single(row => row.DataContext == problems).ToolTip);

        // Whoever is on it when it goes is not left without a page.
        shell.SelectedItem = environments;
        Assert.IsType<EnvironmentsViewModel>(shell.CurrentViewModel);
        await services.GetRequiredService<IApplicationSettingsService>().UpdateAsync(now => now with { ShowAdvanced = false });
        await WpfApplication.SettleAsync();
        Assert.DoesNotContain(environments, shell.NavigationItems);
        Assert.IsType<HomeViewModel>(shell.CurrentViewModel);
        Assert.Equal(Strings.Nav_Home, shell.SelectedItem?.Title);
    });

    [Theory]
    [InlineData(null, true, true)]
    [InlineData(null, false, false)]
    [InlineData(false, true, false)]
    public async Task Whoever_made_an_environment_keeps_the_page_for_them(bool? chosen, bool hasOwn, bool expected)
    {
        var settings = new FakeApplicationSettingsService { Current = new ApplicationSettings { ShowAdvanced = chosen } };
        var environments = new FakeEnvironmentOperations();
        await environments.CreateAsync(new CreateEnvironmentRequest { Name = "PHP 8.6.1", IsAutomatic = true });

        if (hasOwn)
        {
            await environments.CreateAsync(new CreateEnvironmentRequest { Name = "Mine" });
        }

        await AdvancedDefault.DecideAsync(settings, environments);

        Assert.Equal(expected, settings.Current.ShowAdvanced);
    }

    [Fact]
    public async Task Problems_is_marked_while_something_is_wrong_and_not_longer()
    {
        var health = new Health();
        using var watch = new ProblemsWatch(health);
        using var shell = new ShellViewModel(
            new FakeNavigationService(), new UpdateViewModel(new NoUpdates(), new FakeDialogService()), LiveWorks.Quiet(), problems: watch);
        var item = Entry(shell, Strings.Nav_Problems);
        Assert.False(item.HasNews);

        health.Say(new ServiceHealthSnapshot { IsHealthy = false, ServiceDisplayName = "MySQL 8.4", Problem = ServiceHealthProblemKind.Terminated });
        Assert.True(item is { HasNews: true, IsBadNews: true });
        Assert.Contains("MySQL 8.4", item.NewsHint, StringComparison.Ordinal);
        Assert.Equal(item.NewsHint, item.Tabs[2].NewsHint);

        watch.Checked(2);
        health.Say(ServiceHealthSnapshot.Healthy);
        Assert.Equal(Strings.Format(nameof(Strings.Nav_Problems_Found), 2), item.NewsHint);
        watch.Checked(0);
        Assert.False(item.HasNews);
        await Task.CompletedTask;
    }

    private static NavigationItem Entry(ShellViewModel shell, string title) => shell.NavigationItems.Single(item => item.Title == title);

    internal sealed class Health : IServiceHealthWatcher
    {
        public event EventHandler<ServiceHealthSnapshot>? HealthChanged;

        public event EventHandler<IReadOnlyList<string>>? Ended
        {
            add { }
            remove { }
        }

        public ServiceHealthSnapshot Current { get; private set; } = ServiceHealthSnapshot.Healthy;

        public void Say(ServiceHealthSnapshot snapshot)
        {
            Current = snapshot;
            HealthChanged?.Invoke(this, snapshot);
        }

        public void Start()
        {
        }

        public void Dispose()
        {
        }
    }

    private sealed class NoUpdates : IApplicationUpdater
    {
        public Task<Core.Results.OperationResult<ApplicationUpdate?>> CheckAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Core.Results.OperationResult<ApplicationUpdate?>.Success(null));

        public Task<Core.Results.OperationResult> InstallAsync(ApplicationUpdate update, IProgress<double>? progress = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
