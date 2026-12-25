using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The update button: hidden, offered, clicked (CR-52).</summary>
public sealed class UpdateViewModelTests
{
    [Fact]
    public async Task The_button_is_hidden_while_this_is_the_newest_version()
    {
        using var model = new UpdateViewModel(new FakeUpdater(), new FakeDialogService());

        await model.CheckAsync();

        Assert.False(model.IsAvailable);
    }

    [Fact]
    public async Task A_newer_release_shows_the_button_with_its_version()
    {
        using var model = new UpdateViewModel(new FakeUpdater { Newest = Release() }, new FakeDialogService());

        await model.CheckAsync();

        Assert.True(model.IsAvailable);
        Assert.Contains("0.2.0", model.Label, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Whoever_asks_for_a_look_is_told_what_came_of_it()
    {
        using var current = new UpdateViewModel(new FakeUpdater(), new FakeDialogService());
        using var older = new UpdateViewModel(new FakeUpdater { Newest = Release() }, new FakeDialogService());
        using var offline = new UpdateViewModel(new FakeUpdater { IsOffline = true }, new FakeDialogService());

        await current.CheckNowCommand.ExecuteAsync(null);
        await older.CheckNowCommand.ExecuteAsync(null);
        await offline.CheckNowCommand.ExecuteAsync(null);

        Assert.StartsWith(Strings.Update_Newest[..10], current.State, StringComparison.Ordinal);
        Assert.Equal(Strings.Format(nameof(Strings.Update_Found), "0.2.0"), older.State);
        Assert.Equal(Strings.Get("Problem_ApplicationUpdateCheckFailed"), offline.State);
        Assert.False(offline.IsAvailable);
        Assert.True(offline.CheckNowCommand.CanExecute(null));
    }

    [Fact]
    public async Task Nothing_is_installed_until_the_user_confirms()
    {
        var updater = new FakeUpdater { Newest = Release() };
        using var model = new UpdateViewModel(updater, new FakeDialogService { ConfirmResult = false });
        await model.CheckAsync();

        await model.InstallCommand.ExecuteAsync(null);

        Assert.Empty(updater.Installed);
    }

    [Fact]
    public async Task Confirming_installs_and_a_second_click_is_not_possible()
    {
        var updater = new FakeUpdater { Newest = Release() };
        using var model = new UpdateViewModel(updater, new FakeDialogService { ConfirmResult = true });
        await model.CheckAsync();

        await model.InstallCommand.ExecuteAsync(null);

        Assert.Single(updater.Installed);
        Assert.False(model.InstallCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_failed_update_is_reported_and_can_be_tried_again()
    {
        var dialogs = new FakeDialogService { ConfirmResult = true };
        var updater = new FakeUpdater
        {
            Newest = Release(),
            Answer = OperationResult.Failure(Problem.Error(ProblemCodes.ApplicationUpdateNotTrusted)),
        };
        using var model = new UpdateViewModel(updater, dialogs);
        await model.CheckAsync();

        await model.InstallCommand.ExecuteAsync(null);

        Assert.Single(dialogs.Errors);
        Assert.True(model.InstallCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_release_this_copy_cannot_install_opens_its_page_instead()
    {
        var dialogs = new FakeDialogService { ConfirmResult = true };
        var updater = new FakeUpdater { Newest = Release() with { Signature = null } };
        using var model = new UpdateViewModel(updater, dialogs);
        await model.CheckAsync();

        await model.InstallCommand.ExecuteAsync(null);

        Assert.Empty(updater.Installed);
        Assert.Equal(Release().Page, Assert.Single(dialogs.OpenedPages));
    }

    private static ApplicationUpdate Release() => new()
    {
        Version = new Version(0, 2, 0),
        Page = new Uri("https://example.test/releases/v0.2.0"),
        Installer = new Uri("https://example.test/setup.exe"),
        Signature = new Uri("https://example.test/setup.exe.sig"),
    };

    private sealed class FakeUpdater : IApplicationUpdater
    {
        public ApplicationUpdate? Newest { get; init; }

        public bool IsOffline { get; init; }

        public OperationResult Answer { get; init; } = OperationResult.Success();

        public List<ApplicationUpdate> Installed { get; } = [];

        public Task<OperationResult<ApplicationUpdate?>> CheckAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(IsOffline
                ? OperationResult<ApplicationUpdate?>.Failure(Problem.Warning(ProblemCodes.ApplicationUpdateCheckFailed))
                : OperationResult<ApplicationUpdate?>.Success(Newest));

        public Task<OperationResult> InstallAsync(
            ApplicationUpdate update,
            IProgress<double>? progress = null,
            CancellationToken cancellationToken = default)
        {
            Installed.Add(update);
            return Task.FromResult(Answer);
        }
    }
}
