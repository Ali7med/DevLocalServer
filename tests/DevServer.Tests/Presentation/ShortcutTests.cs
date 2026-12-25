using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.App.ViewModels;
using DevServer.App.Views;
using DevServer.Core.Configuration;
using DevServer.Tests.Support;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>What the keyboard does wherever the user is, over the shell as it is composed.</summary>
[Collection(WpfApplicationCollection.Name)]
public sealed class ShortcutTests(WpfApplication wpf)
{
    [Fact]
    public void The_digits_lead_to_the_places_of_the_menu_and_say_so_there() => ScreensTests.Open(wpf, AppLanguage.English, filled: false, async (services, window) =>
    {
        var shell = (ShellViewModel)window.DataContext;

        for (var place = 1; place <= Math.Min(9, shell.NavigationItems.Count); place++)
        {
            Assert.True(window.Press(Key.D0 + place, ModifierKeys.Control, null));
            Assert.Same(shell.NavigationItems[place - 1], shell.SelectedItem);
            Assert.True(shell.SelectedItem!.Holds(shell.CurrentViewModel!.GetType()));
            Assert.Equal($"Ctrl+{place}", shell.SelectedItem.Keys);
            await WpfApplication.SettleAsync();
        }

        Assert.All(shell.NavigationItems.Skip(9), item => Assert.Null(item.Keys));

        // From the catalog, which is open under Packages, back to them.
        var packages = shell.NavigationItems.ToList().FindIndex(item => item.ViewModelType == typeof(PackagesViewModel)) + 1;
        window.Press(Key.NumPad0 + packages, ModifierKeys.Control, null);
        services.GetRequiredService<INavigationService>().NavigateTo(typeof(PackageBrowserViewModel));
        window.Press(Key.NumPad0 + packages, ModifierKeys.Control, null);
        Assert.IsType<PackagesViewModel>(shell.CurrentViewModel);

        var row = ScreensTests.Under(window).OfType<ListBoxItem>().First(item => item.DataContext is NavigationItem);
        Assert.Equal(("Ctrl+1", "Ctrl+1"), (row.ToolTip, AutomationProperties.GetAcceleratorKey(row)));
    });

    [Fact]
    public void A_project_is_made_a_folder_added_and_a_page_read_again_from_every_page() => ScreensTests.Open(wpf, AppLanguage.English, filled: true, async (services, window) =>
    {
        var shell = (ShellViewModel)window.DataContext;
        var navigation = services.GetRequiredService<INavigationService>();

        Assert.True(window.Press(Key.N, ModifierKeys.Control, null));
        Assert.Equal(ProjectsMode.New, Assert.IsType<ProjectsViewModel>(shell.CurrentViewModel).Mode);

        // The folder is asked for in Windows' own window. Closed there, nothing here has changed.
        window.Press(Key.D2, ModifierKeys.Control, null);
        var open = shell.CurrentViewModel;
        var dialogs = (FakeDialogService)services.GetRequiredService<IDialogService>();
        Assert.True(window.Press(Key.O, ModifierKeys.Control, null));
        Assert.Same(open, shell.CurrentViewModel);

        dialogs.PickedFolder = @"D:\work\another";
        Assert.True(window.Press(Key.O, ModifierKeys.Control, null));
        var projects = Assert.IsType<ProjectsViewModel>(shell.CurrentViewModel);
        await WpfApplication.SettleAsync();
        await projects.LoadCommand.ExecutionTask!;
        await WpfApplication.SettleAsync();
        Assert.Equal((ProjectsMode.Folder, @"D:\work\another"), (projects.Mode, projects.NewProjectLocation));

        foreach (var page in new[] { typeof(HomeViewModel), typeof(ServicesViewModel), typeof(DatabasesViewModel), typeof(EnvironmentsViewModel), typeof(ProjectsViewModel) })
        {
            navigation.NavigateTo(page);
            await ScreensTests.ReadAsync(shell.CurrentViewModel!, filled: true);
            await WpfApplication.SettleAsync();

            var load = ScreensTests.LoadOf(shell.CurrentViewModel!)!;
            var changed = 0;
            ScreensTests.ReaderOf(shell.CurrentViewModel!).PropertyChanged += (_, _) => changed++;

            // Read again: the page says that it is busy, which nothing else makes it do.
            Assert.True(window.Press(Key.F5, ModifierKeys.None, null), page.Name);
            Assert.True(changed > 0, $"{page.Name} was not read again.");
            await load.ExecutionTask!;
            await WpfApplication.SettleAsync();
        }
    });

    [Fact]
    public void The_search_field_of_a_page_is_found_where_there_is_one() => ScreensTests.Open(wpf, AppLanguage.English, filled: true, async (services, window) =>
    {
        foreach (var page in new[] { typeof(LogsViewModel), typeof(PackagesViewModel) })
        {
            services.GetRequiredService<INavigationService>().NavigateTo(page);
            await WpfApplication.SettleAsync();

            Assert.True(window.Press(Key.F, ModifierKeys.Control, null));
            Assert.Equal(ShortcutAction.Find, Shortcut.GetAction(Assert.IsType<TextBox>(FocusManager.GetFocusedElement(window))));
        }

        services.GetRequiredService<INavigationService>().NavigateTo(typeof(SettingsViewModel));
        await WpfApplication.SettleAsync();
        Assert.False(window.Press(Key.F, ModifierKeys.Control, null));
    });

    [Fact]
    public void The_site_of_a_project_opens_from_its_card_and_from_its_page() => ScreensTests.Open(wpf, AppLanguage.English, filled: true, async (services, window) =>
    {
        var opened = ((FakeDialogService)services.GetRequiredService<IDialogService>()).OpenedPages;
        services.GetRequiredService<INavigationService>().NavigateTo(typeof(ProjectsViewModel));
        var page = (ProjectsViewModel)((ShellViewModel)window.DataContext).CurrentViewModel!;
        await ScreensTests.ReadAsync(page, filled: true);

        var cards = ScreensTests.Under(window).OfType<Button>().Where(button => button.DataContext is ProjectListItem && button.Command == page.OpenCommand).ToArray();
        Assert.Equal(page.Projects.Count, cards.Length);

        Assert.True(window.Press(Key.Enter, ModifierKeys.Control, cards.Single(card => ((ProjectListItem)card.DataContext).Name == "shop")));
        Assert.Equal(["https://shop.test/"], opened.Select(address => address.AbsoluteUri));

        // Held down, they are still ours and open nothing more.
        Assert.True(window.Press(Key.Enter, ModifierKeys.Control, cards.Single(card => ((ProjectListItem)card.DataContext).Name == "shop"), isHeld: true));
        Assert.Single(opened);
        Assert.False(window.Press(Key.Enter, ModifierKeys.None, cards[0], isHeld: true));

        // One that has no site. The keys are taken all the same, or they would open its page instead.
        Assert.True(window.Press(Key.Enter, ModifierKeys.Control, cards.Single(card => ((ProjectListItem)card.DataContext).Name == "blog")));
        Assert.Single(opened);
        Assert.Equal(ProjectsMode.List, page.Mode);

        // Enter alone belongs to the card, which opens the page.
        Assert.False(window.Press(Key.Enter, ModifierKeys.None, cards[0]));

        page.OpenCommand.Execute(page.Projects.Single(row => row.Name == "shop"));
        await WpfApplication.SettleAsync();
        Assert.True(window.Press(Key.Enter, ModifierKeys.Control, null));
        Assert.Equal(2, opened.Count);
    });

    [Fact]
    public void Nothing_is_taken_from_somebody_who_types() => ScreensTests.Open(wpf, AppLanguage.English, filled: false, (_, window) =>
    {
        var shell = (ShellViewModel)window.DataContext;
        var home = shell.CurrentViewModel;

        (Key, ModifierKeys)[] all = [(Key.N, ModifierKeys.Control), (Key.O, ModifierKeys.Control), (Key.F, ModifierKeys.Control), (Key.D3, ModifierKeys.Control), (Key.F5, ModifierKeys.None), (Key.Enter, ModifierKeys.Control)];

        foreach (var field in new object[] { new TextBox(), new PasswordBox(), new ComboBox { IsEditable = true } })
        {
            Assert.All(all, keys => Assert.False(window.Press(keys.Item1, keys.Item2, field)));
        }

        // Ctrl with Alt is how many keyboards write a letter, and the plain keys are nobody's shortcut.
        Assert.All(all[..4], keys => Assert.False(window.Press(keys.Item1, ModifierKeys.Control | ModifierKeys.Alt, null)));
        Assert.All(all[..4], keys => Assert.False(window.Press(keys.Item1, ModifierKeys.None, null)));
        Assert.Same(home, shell.CurrentViewModel);

        // Text that is only there to be read or copied is not typed in.
        Assert.True(window.Press(Key.D3, ModifierKeys.Control, new TextBox { IsReadOnly = true }));
        return Task.CompletedTask;
    });

    [Fact]
    public void Every_control_with_keys_says_them_after_its_own_words() => ScreensTests.Open(wpf, AppLanguage.Arabic, filled: true, async (services, window) =>
    {
        var seen = new HashSet<ShortcutAction>();

        foreach (var page in ScreensTests.Pages((ShellViewModel)window.DataContext).ToArray())
        {
            services.GetRequiredService<INavigationService>().NavigateTo(page);
            await ScreensTests.ReadAsync(((ShellViewModel)window.DataContext).CurrentViewModel!, filled: true);
            await WpfApplication.SettleAsync();

            foreach (var control in ScreensTests.Under(window).OfType<FrameworkElement>().Where(element => Shortcut.GetAction(element) != ShortcutAction.None))
            {
                var action = Shortcut.GetAction(control);
                Assert.EndsWith($" \u200E({Shortcut.KeysOf(action)})\u200E", Assert.IsType<string>(control.ToolTip), StringComparison.Ordinal);
                Assert.Equal(Shortcut.KeysOf(action), AutomationProperties.GetAcceleratorKey(control));
                seen.Add(action);
            }
        }

        Assert.Equal(Enum.GetValues<ShortcutAction>().Skip(1), seen.Order());
    });

    [Fact]
    public void A_button_that_stops_the_reading_meanwhile_does_not_claim_the_keys() => wpf.Run(async () =>
    {
        var button = new Button { Content = "Refresh" };
        Shortcut.SetAction(button, ShortcutAction.Refresh);
        var window = new Window { Content = button };
        ScreensTests.ShowBesideTheScreen(window);
        await WpfApplication.SettleAsync();
        Assert.Equal("Refresh \u200E(F5)\u200E", button.ToolTip);

        Shortcut.SetAction(button, ShortcutAction.None);
        Assert.Null(button.ToolTip);
        Assert.Empty(AutomationProperties.GetAcceleratorKey(button));

        Shortcut.SetAction(button, ShortcutAction.Refresh);
        Assert.Equal("Refresh \u200E(F5)\u200E", button.ToolTip);
        window.Close();
    });
}
