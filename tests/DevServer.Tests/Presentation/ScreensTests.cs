using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.Input;
using DevServer.App.DependencyInjection;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.App.Views;
using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using DevServer.Core.DependencyInjection;
using DevServer.Infrastructure.DependencyInjection;
using DevServer.Packages.DependencyInjection;
using DevServer.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>
/// Builds every screen of the application as it is composed, and fails on what WPF otherwise only writes to a
/// trace nobody reads: a mistyped binding, a resource that is not there, a template that cannot be made.
/// </summary>
[Collection(WpfApplicationCollection.Name)]
public sealed class ScreensTests(WpfApplication wpf)
{
    [Theory]
    [InlineData(AppLanguage.English, true)]
    [InlineData(AppLanguage.English, false)]
    [InlineData(AppLanguage.Arabic, true)]
    [InlineData(AppLanguage.Arabic, false)]
    public void Every_page_can_be_shown(AppLanguage language, bool filled) => Open(language, filled, async (services, window) =>
    {
        var shell = (ShellViewModel)window.DataContext;
        _ = shell.Update.WatchAsync();
        await shell.LookingForMail;
        var pages = Pages(shell).Append(typeof(PackageBrowserViewModel)).ToArray();
        var views = new HashSet<Type>();

        foreach (var page in pages)
        {
            // The first one is open already, and is not left by going to it.
            if (shell.CurrentViewModel?.GetType() != page)
            {
                services.GetRequiredService<INavigationService>().NavigateTo(page);
            }

            await ReadAsync(shell.CurrentViewModel!, filled);
            await LookAsync(services, window, filled ? page.Name : $"{page.Name}, nothing there");

            // One name for the page, and headings below it, for whoever hears it instead of seeing it.
            Assert.Single(HeadingsIn(window), level => level == AutomationHeadingLevel.Level1);
            views.UnionWith(ViewsIn(window));

            foreach (var (state, reach) in StatesOf(shell.CurrentViewModel!, services, window))
            {
                await reach();
                await LookAsync(services, window, $"{page.Name}, {state}");
                views.UnionWith(ViewsIn(window));
            }

            // Read once more, which takes away what the page is showing and brings it back.
            if (LoadOf(shell.CurrentViewModel!) is { } load && load.CanExecute(null))
            {
                await load.ExecuteAsync(null);
                await WpfApplication.SettleAsync();
                Assert.True(wpf.Complaints() is var found && found.Count == 0, $"{page.Name}, read again:{Environment.NewLine}{string.Join(Environment.NewLine, found)}");
            }
        }

        if (filled)
        {
            // Every view there is, or a new one would be left out without a word.
            var all = typeof(ShellWindow).Assembly.GetTypes().Where(type => type.IsSubclassOf(typeof(UserControl)) && !type.IsAbstract);
            Assert.Equal([nameof(BeginView)], all.Except(views).Select(view => view.Name));
        }
        else
        {
            // Only for whoever has nothing yet.
            Assert.Contains(typeof(BeginView), views);
        }
    });

    /// <remarks>It selects one of a group and does not click it, which WPF answers by marking it and nothing else.</remarks>
    [Fact]
    public void A_tab_that_a_screen_reader_chooses_opens_its_page() => Open(AppLanguage.English, filled: true, async (services, window) =>
    {
        var shell = (ShellViewModel)window.DataContext;
        services.GetRequiredService<INavigationService>().NavigateTo(typeof(LogsViewModel));
        await WpfApplication.SettleAsync();

        var tab = Under(window).OfType<RadioButton>().Single(option => option.DataContext is NavigationItem item && item.ViewModelType == typeof(DumpsViewModel));
        ((ISelectionItemProvider)UIElementAutomationPeer.CreatePeerForElement(tab).GetPattern(PatternInterface.SelectionItem)).Select();
        await WpfApplication.SettleAsync();

        Assert.IsType<DumpsViewModel>(shell.CurrentViewModel);
        Assert.True(tab.IsChecked);
    });

    /// <summary>Every page the menu leads to, with those behind its tabs.</summary>
    internal static IEnumerable<Type> Pages(ShellViewModel shell) => shell.NavigationItems
        .SelectMany(item => item.Tabs.Count > 0 ? item.Tabs.Select(tab => tab.ViewModelType) : [item.ViewModelType]);

    /// <summary>A password field cannot be bound by itself, and one that only shows what was saved would never save (CR-109).</summary>
    [Fact]
    public void What_is_typed_as_a_password_arrives_and_what_was_saved_is_there() => wpf.Run(() =>
    {
        var form = new ConnectionForm([new DatabaseKind(Id("mysql"), "MySQL", 3306, "root")], []) { Password = "saved" };
        var box = new PasswordBox { DataContext = form };
        box.SetBinding(Secret.TextProperty, new System.Windows.Data.Binding(nameof(ConnectionForm.Password)));
        Assert.Equal("saved", box.Password);

        box.Password = "typed";
        Assert.Equal("typed", form.Password);
        box.Password = string.Empty;
        Assert.Equal(string.Empty, form.Password);
        form.Password = "again";
        Assert.Equal("again", box.Password);

        // A new form begins without one, and what is typed first has to arrive too.
        var empty = new ConnectionForm([new DatabaseKind(Id("mysql"), "MySQL", 3306, "root")], []);
        var other = new PasswordBox { DataContext = empty };
        other.SetBinding(Secret.TextProperty, new System.Windows.Data.Binding(nameof(ConnectionForm.Password)));
        other.Password = "first";
        Assert.Equal("first", empty.Password);

        return Task.CompletedTask;

        static Core.Domain.PackageId Id(string value) => Core.Domain.PackageId.TryCreate(value, out var id) ? id.Value : default;
    });

    [Fact]
    public void What_these_tests_look_for_is_noticed() => wpf.Run(async () =>
    {
        var mistyped = new TextBlock { DataContext = "text" };
        mistyped.SetBinding(TextBlock.TextProperty, "Lenght");
        var window = new Window { Content = mistyped };
        ShowBesideTheScreen(window);
        await WpfApplication.SettleAsync();

        // Of a resource WPF says so only once the element is on the screen, which is why every page is looked at
        // in one theme after the other.
        mistyped.SetResourceReference(TextBlock.ForegroundProperty, "NoSuchBrush");
        await WpfApplication.SettleAsync();
        window.Close();

        var found = wpf.Complaints();
        Assert.Contains(found, complaint => complaint.Contains("Lenght", StringComparison.Ordinal));
        Assert.Contains(found, complaint => complaint.Contains("NoSuchBrush", StringComparison.Ordinal));
    });

    [Theory]
    [InlineData(AppLanguage.English)]
    [InlineData(AppLanguage.Arabic)]
    public void Every_question_can_be_shown(AppLanguage language) => Open(language, filled: false, async (services, _) =>
    {
        DialogContent[] questions =
        [
            new("Title", "Message", "OK", null, IsDestructive: false),
            new("Title", "Message", "Remove", "Cancel", IsDestructive: true),
            new("Title", "Message", "Wait", "Stay", IsDestructive: false, AlternativeLabel: "Stop"),
            new("Title", "Message", "Remove", "Cancel", IsDestructive: false, FurtherLabel: "Remove all of it"),
            new(
                Strings.Format("Approval_Title_ProjectRemove", "shop"),
                $"{Strings.Get("Approval_Operation_ProjectRemove")}{Environment.NewLine}{Environment.NewLine}{Strings.Format("Approval_Effect_KeepDatabase", "shop (MySQL 8.4)")}",
                Strings.Get("Approval_Confirm_ProjectRemove"), Strings.Common_Cancel, IsDestructive: false,
                FurtherLabel: Strings.Get("Approval_Further_ProjectRemove"), OptionLabel: Strings.Get("Approval_TakeKept_KeepDatabase")),
            new(
                Strings.Format("Approval_Title_ProjectPrepare", "shop"),
                $"{Strings.Projects_Prepare_Brings}{Environment.NewLine}• vendor{Environment.NewLine}• .env{Environment.NewLine}{Environment.NewLine}{Strings.Approval_Installs}{Environment.NewLine}• \u200EPHP 8.6.1\u200E{Environment.NewLine}• \u200Enginx 1.31.3\u200E{Environment.NewLine}{Environment.NewLine}{Strings.Get("Approval_Message_ProjectPrepare")}",
                Strings.Get("Approval_Confirm_ProjectPrepare"), Strings.Common_Cancel, IsDestructive: false)
            {
                Details = string.Join(Environment.NewLine, Enumerable.Range(1, 20).Select(line => $@"• Create: C:\Users\somebody\AppData\Local\DevServer\packages\php\8.6.1\folder{line}")),
            },
        ];

        foreach (var question in questions)
        {
            var window = new DialogWindow(question) { FlowDirection = DirectionOf(services) };
            ShowBesideTheScreen(window);
            await LookAsync(services, window, question.HasDetails ? "a question with details" : question.OptionLabel is not null ? "a question with a choice" : question.ConfirmLabel);
            window.Close();
        }
    });

    /// <remarks>
    /// Neither is opened: a menu is a window of its own, which Windows would put on the screen of whoever works here.
    /// </remarks>
    [Theory]
    [InlineData(AppLanguage.English, AppTheme.Dark)]
    [InlineData(AppLanguage.English, AppTheme.Light)]
    [InlineData(AppLanguage.Arabic, AppTheme.Dark)]
    [InlineData(AppLanguage.Arabic, AppTheme.Light)]
    public void The_menus_say_what_they_do(AppLanguage language, AppTheme theme) => Open(language, filled: true, async (services, window) =>
    {
        // First: what is on no window hears of no other theme.
        services.GetRequiredService<IThemeService>().Apply(theme);
        services.GetRequiredService<INavigationService>().NavigateTo(typeof(DatabasesViewModel));
        await ReadAsync(((ShellViewModel)window.DataContext).CurrentViewModel!, filled: true);
        await WpfApplication.SettleAsync();

        var button = Under(window).OfType<Button>().First(button => button is { IsVisible: true, ContextMenu: not null });
        var menu = button.ContextMenu!;
        menu.DataContext = button.DataContext;
        await WpfApplication.SettleAsync();
        Look(menu, "the menu of a database");
        Assert.True(menu.Items.Count > 3, "The menu of a database is empty.");

        var tray = (TrayIconService)services.GetRequiredService<ITrayIconService>();
        await services.GetRequiredService<ProjectEditor>().LookAsync();
        var projects = await services.GetRequiredService<TrayProjects>().ReadAsync();
        var icon = tray.Menu(projects);
        Look(icon, "the menu beside the clock");
        Assert.Equal(projects.Count + 2, icon.Items.OfType<MenuItem>().Count());

        void Look(ContextMenu shown, string what)
        {
            shown.FlowDirection = DirectionOf(services);
            shown.Measure(new Size(600, 600));
            shown.Arrange(new Rect(shown.DesiredSize));
            shown.UpdateLayout();
            Assert.All(shown.Items.OfType<MenuItem>(), item => Assert.NotEmpty((string)item.Header));

            // It has no parent, so it is not turned round a second time.
            Draw(shown, null, FlowDirection.LeftToRight, $"{(language == AppLanguage.Arabic ? "ar" : "en")} {what} {theme}");
        }
    });

    [Fact]
    public void The_theme_follows_Windows_only_for_whoever_wants_that() => wpf.Run(() =>
    {
        var windows = new FakeWindowsPreferences { Theme = AppTheme.Light };
        var themes = new ThemeService(windows, NullLogger<ThemeService>.Instance);

        themes.Apply(AppTheme.Windows);
        Assert.Equal((AppTheme.Light, "Light.xaml"), (themes.Current, Shown()));

        windows.Theme = AppTheme.Dark;
        themes.FollowWindows();
        Assert.Equal((AppTheme.Dark, "Dark.xaml"), (themes.Current, Shown()));

        themes.Apply(AppTheme.Light);
        themes.FollowWindows();
        Assert.Equal((AppTheme.Light, "Light.xaml"), (themes.Current, Shown()));

        // Any other setting that changes asks for the theme again, and nothing has to be drawn anew for that.
        var shown = Dictionary();
        themes.Apply(AppTheme.Light);
        Assert.Same(shown, Dictionary());

        return Task.CompletedTask;

        static string? Shown() => Dictionary().Source.OriginalString.Split('/')[^1];

        static ResourceDictionary Dictionary() => Assert.Single(
            Application.Current.Resources.MergedDictionaries, dictionary => dictionary.Source.OriginalString.Contains("/Themes/", StringComparison.Ordinal));
    });

    [Fact]
    public void What_a_view_cannot_bind_is_written_to_the_log() => wpf.Run(async () =>
    {
        var log = new Kept();

        using (BindingErrorLog.Start(log))
        {
            new TextBlock { DataContext = "text" }.SetBinding(TextBlock.TextProperty, "Lenght");
            await WpfApplication.SettleAsync();
        }

        var (level, text) = Assert.Single(log.Entries);
        Assert.Equal(LogLevel.Warning, level);
        Assert.Contains("Lenght", text, StringComparison.Ordinal);

        Assert.NotEmpty(wpf.Complaints());
    });

    [Fact]
    public void Everything_the_pages_are_made_of_is_registered()
    {
        // With none of the doubles above, or one of them would stand in for what nobody registered.
        using var directory = new TemporaryDirectory();
        var services = new ServiceCollection();

        services.AddSingleton<IAppPaths>(new TestAppPaths(directory));
        services.AddInfrastructure();
        services.AddPackageDefinitions();
        services.AddModules();
        services.AddPresentation();

        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });

        // Made by a function each, which the container cannot look into beforehand.
        Assert.NotNull(provider.GetRequiredService<LiveWork>());
        Assert.NotNull(provider.GetRequiredService<LiveProjects>());
    }

    private sealed class Kept : ILogger
    {
        public List<(LogLevel Level, string Text)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    /// <summary>What has to be pressed before all of a page has been seen.</summary>
    private static IEnumerable<(string Name, Func<Task> Reach)> StatesOf(object page, IServiceProvider services, Window window)
    {
        switch (page)
        {
            case ProjectsViewModel projects:
                foreach (var row in projects.Projects.ToArray())
                {
                    yield return ($"the project {row.Name}", () => Do(projects.OpenCommand, row));
                }

                if (projects.Projects.FirstOrDefault(row => row.IsRunning) is { } site)
                {
                    yield return ("a site that is wrong", async () =>
                    {
                        await Do(projects.OpenCommand, site);
                        await Do(projects.CheckSiteCommand, site);
                        await WpfApplication.SettleAsync();
                        Assert.True(site is { IsSiteWrong: true, HasSiteRemedy: true });
                    });
                    yield return ("a site that is wrong, on the list", async () =>
                    {
                        await Do(projects.BackCommand);
                        Assert.NotEmpty(site.SiteWarning);
                    });
                    yield return ("a site that answers", async () =>
                    {
                        await Do(projects.OpenCommand, site);
                        await Do(projects.CheckSiteCommand, site);
                        await WpfApplication.SettleAsync();
                        Assert.True(site is { HasSite: true, IsSiteWrong: false });
                    });
                }

                if (projects.Running?.Services.FirstOrDefault(row => row.IconKey == "mysql") is { } server)
                {
                    yield return ("a server that does not start", async () =>
                    {
                        await Do(projects.BackCommand);
                        await Do(projects.Running.StartServiceCommand, server);
                        Assert.True(projects.Running.HasStrip && server is { IsTroubled: true, Fix: not null, Explanation.HasSettingsFile: true });
                    });
                }

                yield return ("a new project", () => Do(projects.ShowNewCommand));
                yield return ("a folder", () => Do(projects.ShowAddingCommand));
                yield return ("a folder that nobody can tell the kind of", async () =>
                {
                    await projects.OpenFoldersAsync([@"D:\work\notes"]);
                    Assert.Equal(ProjectsMode.Folder, projects.Mode);
                });
                yield return ("an import", () => Do(projects.ShowImportCommand));
                break;

            case PackagesViewModel packages:
                foreach (var row in packages.Packages.ToArray())
                {
                    yield return (row.Name, () => Task.FromResult(packages.SelectedPackage = row));
                }

                break;

            case ServicesViewModel running:
                foreach (var row in running.Services.ToArray())
                {
                    yield return ($"details of {row.ServiceName}", () => Do(running.ToggleDetailsCommand, row));
                }

                if (running.Services.LastOrDefault(row => row.IconKey == "mysql") is { } last)
                {
                    yield return ("a server that does not start", async () =>
                    {
                        await Do(running.StartCommand, last);
                        Assert.True(last is { Fix: not null, Explanation.HasSettingsFile: true });
                    });
                }

                break;

            case HomeViewModel home:
                if (home.Servers.Services.LastOrDefault(row => row.IconKey == "mysql") is { } failing)
                {
                    yield return ("a server that does not start, on Home", async () =>
                    {
                        await Do(home.Servers.StartServiceCommand, failing);
                        Assert.Equal(HomeState.Attention, home.State);
                    });
                }

                break;

            case EnvironmentsViewModel environments:
                foreach (var row in environments.Environments.ToArray())
                {
                    yield return ($"details of {row.Name}", () => Do(environments.ToggleDetailsCommand, row));
                }

                break;

            case LogsViewModel logs:
                foreach (var source in logs.Sources.ToArray())
                {
                    yield return ($"the log {source.File.Path}", async () =>
                    {
                        logs.Selected = source;
                        await logs.Reading;
                    });

                    if (source.Log is { IsThere: true })
                    {
                        yield return ("a stack trace under its error", async () =>
                        {
                            await Do(logs.ToggleTraceCommand, Assert.Single(logs.Lines, line => line.HasTrace));
                            Assert.True(logs.Lines.Count(line => line.IsInTrace) > 2);
                        });
                    }
                    else if (source.Log is not null)
                    {
                        yield return ("a log that is off", () =>
                        {
                            Assert.True(logs.OffersSwitch);
                            return Task.CompletedTask;
                        });
                    }
                }

                break;

            case DatabasesViewModel databases:
                foreach (var row in databases.Servers.SelectMany(server => server.Databases).ToArray())
                {
                    yield return ($"backups of {row.Name}", () => Do(databases.ToggleBackupsCommand, row));
                }

                if (databases.Servers.FirstOrDefault() is { } made)
                {
                    yield return ("the menu of a database", () =>
                    {
                        LayOutMenus(window);
                        return Task.CompletedTask;
                    });
                    yield return ("another way to sign in", () => Do(databases.ChangeConnectionCommand, made));
                    yield return ("an added connection that is changed", () => Do(databases.ChangeConnectionCommand, databases.Servers.First(server => server.IsAdded)));
                    yield return ("a server to add", () => Do(databases.AddConnectionCommand, null));
                    yield return ("a kind that is not installed", () => Task.FromResult(databases.NewConnection!.Kind = databases.NewConnection.Kinds[1]));
                    yield return ("a server that writes its files itself", () =>
                    {
                        databases.NewConnection!.Kind = databases.NewConnection.Kinds[2];
                        databases.NewConnection.Host = @"OFFICE-PC\SQLEXPRESS";
                        return Task.CompletedTask;
                    });
                    yield return ("a server whose tools come apart", () => Task.FromResult(databases.NewConnection!.Kind = databases.NewConnection.Kinds[3]));
                    yield return ("an address that cannot be used", () =>
                    {
                        databases.NewConnection!.Host = "https://db";
                        databases.NewConnection.Port = "0";
                        databases.NewConnection.User = "-x";
                        return Task.CompletedTask;
                    });
                    yield return ("a connection that failed", () => Task.FromResult(databases.NewConnection!.Failure = "The database server said: Access denied"));
                    yield return ("no more connection", () => Do(databases.CloseConnectionCommand, databases.NewConnection));
                    yield return ("a new database", () => Do(databases.NewDatabaseCommand, made));
                    yield return ("a name that cannot be used", () => Task.FromResult(made.Form!.Name = "my shop"));
                    yield return ("a file to import", () => Do(databases.ImportFileCommand, made));
                    yield return ("a file for a database that is there", () => Task.FromResult(made.Form!.Target = made.Form.Targets[1]));

                    var held = ((FakeDatabaseBackups)services.GetRequiredService<IDatabaseBackups>()).Importing = new TaskCompletionSource();
                    var importing = Task.CompletedTask;
                    yield return ("an import that is running", () =>
                    {
                        ((FakeDialogService)services.GetRequiredService<IDialogService>()).Chosen = () => DialogAnswer.Confirmed;
                        importing = databases.SubmitCommand.ExecuteAsync(made.Form);
                        Assert.NotNull(databases.Job);
                        return Task.CompletedTask;
                    });
                    yield return ("an import that has ended", () =>
                    {
                        held.SetResult();
                        return importing;
                    });
                }

                break;
        }
    }

    /// <summary>
    /// Every menu that a button opens, laid out as it would be shown. It is not opened: Windows puts a menu on the
    /// screen even when its button is beside it.
    /// </summary>
    private static void LayOutMenus(Window window)
    {
        var buttons = Under(window).OfType<Button>().Where(button => button.IsVisible && MenuButton.GetOpensMenu(button)).ToArray();
        Assert.NotEmpty(buttons);

        foreach (var button in buttons)
        {
            var menu = button.ContextMenu!;
            menu.PlacementTarget = button;
            menu.UpdateLayout();
            menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            menu.Arrange(new Rect(menu.DesiredSize));

            var lines = Under(menu).OfType<MenuItem>().ToArray();
            Assert.NotEmpty(lines);
            Assert.Equal(menu.Items.Count, lines.Length);
            Assert.Equal(button.FlowDirection, menu.FlowDirection);
            Assert.All(lines, line => Assert.True(line is { Header: string { Length: > 0 }, IsEnabled: true, ActualHeight: > 0 }));
            Assert.False(string.IsNullOrWhiteSpace(AutomationProperties.GetName(button)));
        }
    }

    private static async Task Do(ICommand command, object? parameter = null)
    {
        Assert.True(command.CanExecute(parameter));

        if (command is IAsyncRelayCommand slow)
        {
            await slow.ExecuteAsync(parameter);
        }
        else
        {
            command.Execute(parameter);
        }
    }

    /// <summary>How the page reads what it shows, or null for one that has nothing to read.</summary>
    internal static IAsyncRelayCommand? LoadOf(object page) => ReaderOf(page).GetType().GetProperty("LoadCommand")?.GetValue(ReaderOf(page)) as IAsyncRelayCommand;

    /// <summary>What does the reading for a page. Home leaves it to its parts.</summary>
    internal static System.ComponentModel.INotifyPropertyChanged ReaderOf(object page) =>
        page is HomeViewModel home ? home.Servers : (System.ComponentModel.INotifyPropertyChanged)page;

    /// <summary>Waits for what the page began to read when it came on the screen.</summary>
    internal static async Task ReadAsync(object page, bool filled)
    {
        await WpfApplication.SettleAsync();

        if (LoadOf(page) is { } load)
        {
            var reading = page is DatabasesViewModel databases ? databases.Reading : load.ExecutionTask;
            Assert.True(reading is not null, $"{page.GetType().Name} was not read when it came on the screen.");
            await reading!.WaitAsync(TimeSpan.FromSeconds(30));
        }

        if (page is ProjectsViewModel { Running.LoadCommand.ExecutionTask: { } running })
        {
            await running.WaitAsync(TimeSpan.FromSeconds(30));
        }

        if (page is MailViewModel mail)
        {
            // It opens for whoever stays.
            for (var look = 0; look < 100 && mail.OpenCommand.ExecutionTask is null; look++)
            {
                await Task.Delay(50);
            }

            await mail.OpenCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.True(mail is { HasService: true, SendTo.Length: > 0 });
        }

        // A page that shows nothing of a full computer would be looked at in vain.
        if (filled && page is ProjectsViewModel projects)
        {
            // What they lack is looked at once their cards are drawn, which the list says for itself.
            await WpfApplication.SettleAsync();
            await projects.Looking.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Contains(projects.Projects, project => project.IsNotReady);
        }

        if (filled && page is LogsViewModel logs)
        {
            await logs.Reading;
            Assert.Contains(logs.Sources, source => source.Log is { IsThere: true });
            Assert.Contains(logs.Sources, source => source.Log is { Off.Count: > 0 });
        }

        if (page is HomeViewModel home)
        {
            await home.ProjectList.LoadCommand.ExecutionTask!.WaitAsync(TimeSpan.FromSeconds(30));
            await home.ReadingFacts.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.Equal(filled, home is { HasServers: true, HasProjects: true, HasFacts: true });
            Assert.Equal(!filled, home.IsNew);
        }
    }

    /// <summary>The shell, on a computer that is only told about, as the application opens it.</summary>
    private void Open(AppLanguage language, bool filled, Func<IServiceProvider, ShellWindow, Task> test) => Open(wpf, language, filled, test);

    /// <inheritdoc cref="Open(AppLanguage, bool, Func{IServiceProvider, ShellWindow, Task})"/>
    internal static void Open(WpfApplication wpf, AppLanguage language, bool filled, Func<IServiceProvider, ShellWindow, Task> test) => wpf.Run(async () =>
    {
        using var directory = new TemporaryDirectory();
        await using var services = ScreenServices.Compose(directory, filled);

        services.GetRequiredService<ILocalizationService>().Apply(language);
        services.GetRequiredService<IThemeService>().Apply(AppTheme.Dark);
        wpf.Complaints();

        var window = services.GetRequiredService<ShellWindow>();
        ShowBesideTheScreen(window);

        try
        {
            await test(services, window);
        }
        finally
        {
            window.Close();
            await WpfApplication.SettleAsync();
        }

        var left = wpf.Complaints();
        Assert.True(left.Count == 0, string.Join(Environment.NewLine, left));
    });

    /// <summary>Lays the window out as large as it opens and as small as it can be, and there in the other theme too.</summary>
    /// <remarks>A theme changes colours only, so its other half is not measured in both sizes.</remarks>
    private async Task LookAsync(IServiceProvider services, Window window, string what)
    {
        await WpfApplication.SettleAsync();

        // What is folded away is made only when it is opened.
        foreach (var folded in Under(window).OfType<Expander>().Where(expander => !expander.IsExpanded).ToArray())
        {
            folded.SetCurrentValue(Expander.IsExpandedProperty, true);
        }

        // From its beginning: the state before this one may have left the page at its end.
        foreach (var scrolled in Under(window).OfType<ScrollViewer>().ToArray())
        {
            scrolled.ScrollToHome();
        }

        var themes = services.GetRequiredService<IThemeService>();

        foreach (var size in new[] { new Size(1600, 1000), new Size(960, 640) })
        {
            (window.Width, window.Height) = (size.Width, size.Height);
            await WpfApplication.SettleAsync();
            Check($"{size}");
        }

        if (Pictures is { Length: > 0 })
        {
            // The end of a long page, for whoever looks at the pictures.
            foreach (var scrolled in Under(window).OfType<ScrollViewer>().Where(viewer => viewer is { IsVisible: true, ScrollableHeight: > 0 }).ToArray())
            {
                scrolled.ScrollToEnd();
            }

            await WpfApplication.SettleAsync();
            Draw(window, $"{(window.FlowDirection == FlowDirection.RightToLeft ? "ar" : "en")} {what} end {themes.Current}");
        }

        themes.Apply(themes.Current == AppTheme.Dark ? AppTheme.Light : AppTheme.Dark);
        await WpfApplication.SettleAsync();
        Check($"{themes.Current}");

        void Check(string how)
        {
            // A closed list shows its choice as a text. One without a text of its own shows its type and all it holds.
            foreach (var list in Under(window).OfType<ComboBox>().Where(list => list is { IsVisible: true, SelectedItem: not null, ItemTemplate: null }))
            {
                Assert.DoesNotContain("{ ", list.SelectedItem.ToString(), StringComparison.Ordinal);
            }

            // A screen reader says the text of a line, and for one without a text of its own what type it is.
            var lines = Under(window).OfType<ListBoxItem>().Where(line => line.IsVisible).Select(line => (UIElementAutomationPeer.CreatePeerForElement(line).GetName(), line.Content))
                .Concat(Under(window).OfType<ComboBox>().Where(list => list.IsVisible).SelectMany(list => list.Items.Cast<object>()).Select(line => (line.ToString()!, line)));

            foreach (var (name, line) in lines)
            {
                Assert.False(name.Contains("DevServer.App", StringComparison.Ordinal) || name.Contains("{ ", StringComparison.Ordinal), $"{what}: a line is called '{name}'");
                Assert.True(name.Length > 0, $"{what}: a line has no name, {line}");
            }

            CheckFields(window, what);
            Draw(window, $"{(services.GetRequiredService<ILocalizationService>().TextDirection == TextDirection.RightToLeft ? "ar" : "en")} {what} {window.Width} {themes.Current}");
            var found = wpf.Complaints();
            Assert.True(found.Count == 0, $"{what}, {how}:{Environment.NewLine}{string.Join(Environment.NewLine, found)}");
        }
    }

    /// <summary>Where every screen is saved as a picture, for whoever changes one and wants to look at it. Usually nowhere.</summary>
    private static readonly string? Pictures = Environment.GetEnvironmentVariable("DEVSERVER_SCREENS");

    private static void Draw(Window window, string name)
    {
        if (window.Content is FrameworkElement content)
        {
            Draw(content, window.Background, window.FlowDirection, name);
        }
    }

    private static void Draw(FrameworkElement content, Brush? background, FlowDirection direction, string name)
    {
        if (Pictures is not { Length: > 0 } folder || content.ActualWidth < 1)
        {
            return;
        }

        var picture = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        var ground = new DrawingVisual();

        using (var context = ground.RenderOpen())
        {
            context.DrawRectangle(background, null, new Rect(content.RenderSize));

            if (direction == FlowDirection.RightToLeft)
            {
                context.PushTransform(new ScaleTransform(-1, 1, content.ActualWidth / 2, 0));
            }

            context.DrawRectangle(new VisualBrush(content) { Stretch = Stretch.None }, null, new Rect(content.RenderSize));
        }

        picture.Render(ground);
        var file = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        Directory.CreateDirectory(folder);
        using var stream = File.Create(Path.Combine(folder, string.Join('_', name.Split(Path.GetInvalidFileNameChars())) + ".png"));
        file.Save(stream);
    }

    /// <summary>The edge of every field that can be seen stands out from what is in it (WCAG 1.4.11).</summary>
    private static void CheckFields(Window window, string what)
    {
        foreach (var field in Under(window).OfType<Control>().Where(control => control is TextBox or ComboBox or PasswordBox && control.IsVisible))
        {
            if (field.BorderThickness.Left > 0 && field.BorderBrush is SolidColorBrush edge && field.Background is SolidColorBrush fill)
            {
                Assert.True(Contrast.Of(edge.Color, fill.Color) >= 3, $"{what}: {AutomationProperties.GetName(field)}, {edge.Color} on {fill.Color}");
            }
        }
    }

    /// <summary>
    /// Open for WPF, and for nobody who works on this computer: a window that is not shown lays nothing out.
    /// </summary>
    internal static void ShowBesideTheScreen(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        (window.Left, window.Top) = (-20_000, -20_000);
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.Show();
    }

    private static FlowDirection DirectionOf(IServiceProvider services) =>
        services.GetRequiredService<ILocalizationService>().TextDirection == TextDirection.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;

    private static IEnumerable<AutomationHeadingLevel> HeadingsIn(Window window) =>
        Under(window).OfType<TextBlock>().Where(text => text.IsVisible).Select(AutomationProperties.GetHeadingLevel);

    /// <summary>The kinds of view that can be seen now, and not only are there.</summary>
    private static IEnumerable<Type> ViewsIn(Window window) =>
        Under(window).OfType<UserControl>().Where(view => view.IsVisible).Select(view => view.GetType());

    /// <summary>Everything drawn below an element.</summary>
    internal static IEnumerable<DependencyObject> Under(DependencyObject element)
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(element); index++)
        {
            var child = VisualTreeHelper.GetChild(element, index);
            yield return child;

            foreach (var further in Under(child))
            {
                yield return further;
            }
        }
    }
}
