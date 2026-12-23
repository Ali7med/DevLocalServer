using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

public sealed class DumpsViewModelTests
{
    private readonly FakeDumps _dumps = new();
    private readonly FakeFixes _fixes = new();
    private readonly FakeDialogService _dialogs = new();

    private async Task<DumpsViewModel> OpenAsync()
    {
        var view = new DumpsViewModel(_dumps, _fixes, _dialogs, NullLogger<DumpsViewModel>.Instance);

        // Without a window everything is drawn at once.
        SynchronizationContext.SetSynchronizationContext(null);
        await view.AttachAsync();
        return view;
    }

    [Fact]
    public async Task It_says_what_to_do_next_until_something_is_caught()
    {
        _dumps.Sources = new DumpSources(0, []);
        var view = await OpenAsync();
        Assert.Equal(Strings.Dumps_NoneInstalled, view.EmptyText);

        _dumps.Sources = new DumpSources(1, []);
        await view.SwitchCommand.ExecuteAsync(null);
        Assert.True(view.IsOn);
        Assert.Equal((Strings.Dumps_On, Strings.Dumps_TurnOff, Strings.Dumps_Empty_On), (view.State, view.SwitchText, view.EmptyText));

        _dumps.Catch(FakeDumps.Dump());
        Assert.Empty(view.EmptyText);

        await view.SwitchCommand.ExecuteAsync(null);
        view.ClearCommand.Execute(null);
        Assert.Equal((false, Strings.Dumps_Empty_Off), (view.IsOn, view.EmptyText));
    }

    [Fact]
    public async Task The_newest_is_first_and_the_others_stay_as_they_are()
    {
        _dumps.Catch(FakeDumps.Dump("1"));
        var view = await OpenAsync();
        var first = Assert.Single(view.Items);

        _dumps.Catch(FakeDumps.Dump("2"), FakeDumps.Dump("3"));

        Assert.Equal(["3", "2", "1"], view.Items.Select(item => item.Values[0].Text));
        Assert.Same(first, view.Items[2]);

        view.ClearCommand.Execute(null);
        Assert.Empty(view.Items);
        Assert.False(view.ClearCommand.CanExecute(null));

        _dumps.Catch(FakeDumps.Dump("4"));
        Assert.Equal(["4"], view.Items.Select(item => item.Values[0].Text));

        view.Detach();
        Assert.False(_dumps.IsWatched);
    }

    [Theory]
    [InlineData(@"D:\work\shop\routes\web.php", 12, "shop/routes/web.php:12")]
    [InlineData(@"D:\index.php", 3, @"D:\index.php:3")]
    [InlineData(@"D:\work\shop\resources\views\home.blade.php", 0, "resources/views/home.blade.php")]
    public void A_file_is_named_shortly_with_its_line(string file, int line, string expected) =>
        Assert.Equal(expected, new DumpItem(FakeDumps.Dump(file: file, line: line)).Place);

    [Fact]
    public async Task Something_long_is_shortened_here_and_copied_whole()
    {
        _dumps.Catch(FakeDumps.Dump(new string('x', 50_000)));
        var view = await OpenAsync();
        var value = view.Items[0].Values[0];

        Assert.True(value.IsShortened);
        Assert.Equal(DumpValueItem.MostShown, value.Text.Length);

        view.CopyCommand.Execute(value);
        Assert.Equal(50_000, Assert.Single(_dialogs.Copied).Length);
    }

    [Fact]
    public async Task One_installed_before_this_is_repaired_once()
    {
        Assert.True(PackageId.TryCreate("php", out var id));
        var repair = new ProblemFix.Repair(
            new ServiceSubject
            {
                Installation = new InstallationRecord
                {
                    PackageId = id.Value, Version = "8.5.9", InstallRoot = @"C:\php", DeclarationRevision = "8", InstalledAt = DateTimeOffset.UnixEpoch, CreatedPaths = [],
                },
                ConfigurationValues = new Dictionary<string, string>(),
            },
            "PHP 8.5.9", SettingsOnly: true);
        _dumps.Sources = new DumpSources(0, [repair]);
        var view = await OpenAsync();

        var item = Assert.Single(view.Repairs);
        Assert.Contains("PHP 8.5.9", item.Note, StringComparison.Ordinal);
        Assert.NotEqual(Strings.Dumps_NoneInstalled, view.EmptyText);

        _dumps.Sources = new DumpSources(1, []);
        await view.FixCommand.ExecuteAsync(item);

        Assert.Equal(1, _fixes.Applied);
        Assert.Same(repair, item.Fix.Fix);
        Assert.Empty(view.Repairs);
    }

    [Fact]
    public async Task A_refusal_is_said()
    {
        _dumps.Answer = OperationResult.Failure(Problem.Error(ProblemCodes.DumpsNotListening, "dumps"));
        var view = await OpenAsync();

        await view.SwitchCommand.ExecuteAsync(null);

        Assert.False(view.IsOn);
        Assert.NotEmpty(view.StatusMessage);
    }
}
