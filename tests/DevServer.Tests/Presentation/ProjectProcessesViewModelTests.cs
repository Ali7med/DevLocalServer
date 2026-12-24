using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The commands that run with a project, on its details (CR-78, CR-79).</summary>
public sealed class ProjectProcessesViewModelTests
{
    private readonly FakeProjectProcesses _processes = new()
    {
        Processes =
        [
            new ProjectProcess { Id = "queue", Command = "php artisan queue:work", IsOn = false },
            new ProjectProcess { Id = "own-1", Name = "Worker", Command = "node worker.js", IsOn = true, IsRunning = true },
            new ProjectProcess { Id = "own-2", Name = "Broken", Command = "node missing.js", IsOn = true, Reason = "Cannot find module" },
        ],
    };

    private readonly FakeDialogService _dialogs = new();
    private readonly ProjectId _project = ProjectId.New();

    private ProjectProcessesViewModel Screen() =>
        new(_processes, new FakeProjectProcesses.Logs(), _dialogs, NullLogger<ProjectProcessesViewModel>.Instance);

    [Fact]
    public async Task Each_says_what_it_does_and_one_that_ended_says_why()
    {
        var screen = Screen();
        await screen.ShowAsync(_project, runs: true);

        Assert.Equal([Strings.Process_Queue, "Worker", "Broken"], screen.Items.Select(item => item.Name));
        Assert.Equal(
            [Strings.Projects_Processes_Off, Strings.Projects_Processes_Running, Strings.Projects_Processes_Ended], screen.Items.Select(item => item.State));
        Assert.Equal(["", "", "Cannot find module"], screen.Items.Select(item => item.Reason));
        Assert.False(screen.HasPort);
        Assert.Empty(_processes.Operations);

        // In a project that does not run nothing has ended.
        await screen.ShowAsync(_project, runs: false);
        Assert.Equal(Strings.Projects_Processes_Waiting, screen.Items[2].State);
        Assert.Empty(screen.Items[2].Reason);
    }

    [Fact]
    public async Task A_look_shows_what_ended_and_leaves_alone_what_is_being_changed()
    {
        _processes.Port = 5173;
        _processes.Processes.Add(new ProjectProcess { Id = "app", Command = "npm run dev", IsOn = true, IsRunning = true });
        var screen = Screen();
        await screen.LookAgainAsync(runs: true);
        Assert.Empty(screen.Items);

        await screen.ShowAsync(_project, runs: true);
        var rows = screen.Items.ToArray();
        await screen.LookAgainAsync(runs: true);
        Assert.Equal(rows, screen.Items);

        _processes.Processes[1] = _processes.Processes[1] with { IsRunning = false, Reason = "out of memory" };
        await screen.LookAgainAsync(runs: true);
        Assert.Equal("out of memory", screen.Items[1].Reason);

        // Neither the command that is being written nor the port.
        rows = [.. screen.Items];
        screen.EditCommand.Execute(screen.Items[0]);
        _processes.Processes[1] = _processes.Processes[1] with { IsRunning = true };
        await screen.LookAgainAsync(runs: true);
        Assert.Equal(rows, screen.Items);
        screen.EditCommand.Execute(screen.Items[0]);

        screen.Port = "5200";
        await screen.LookAgainAsync(runs: true);
        Assert.Equal(rows, screen.Items);

        // Another project's are not this one's.
        await screen.ShowAsync(ProjectId.New(), runs: true, keepTyped: true);
        Assert.Equal("5173", screen.Port);
    }

    [Fact]
    public async Task The_switch_asks_once_and_what_is_true_is_shown_after_a_refusal()
    {
        var screen = Screen();
        await screen.ShowAsync(_project, runs: false);

        screen.Items[0].IsOn = true;
        await screen.Working;
        Assert.Equal(["queue on"], _processes.Operations);
        Assert.True(screen.Items[0].IsOn);

        _processes.Refusal = Problem.Error(ProblemCodes.ProjectProcessFailed, component: "queue", detail: "no artisan");
        screen.Items[0].IsOn = false;
        await screen.Working;
        Assert.True(screen.Items[0].IsOn);
        Assert.Contains(Strings.Process_Queue, screen.Message, StringComparison.Ordinal);
        Assert.Contains("no artisan", screen.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_is_added_changed_and_taken_away()
    {
        var screen = Screen();
        await screen.ShowAsync(_project, runs: false);
        Assert.False(screen.AddCommand.CanExecute(null));

        screen.NewName = "Mails";
        screen.NewCommand = "php mails.php";
        await screen.AddCommand.ExecuteAsync(null);
        Assert.Equal(("", ""), (screen.NewName, screen.NewCommand));
        Assert.Equal("Mails", screen.Items[^1].Name);

        screen.EditCommand.Execute(screen.Items[1]);
        Assert.True(screen.Items[1].IsEditing);
        screen.Items[1].Text = "node other.js";
        await screen.SaveCommand.ExecuteAsync(screen.Items[1]);
        await screen.RemoveCommand.ExecuteAsync(screen.Items[1]);

        Assert.Equal(["save new Mails: php mails.php", "save own-1 Worker: node other.js", "remove own-1"], _processes.Operations);
    }

    [Fact]
    public async Task The_projects_own_program_has_a_port_and_no_switch()
    {
        _processes.Processes.Clear();
        _processes.Processes.Add(new ProjectProcess { Id = "app", Command = "npm run dev", IsOn = true });
        _processes.Port = 3000;
        var screen = Screen();
        await screen.ShowAsync(_project, runs: false);

        Assert.False(Assert.Single(screen.Items).CanSwitch);
        Assert.Equal((true, "3000", false), (screen.HasPort, screen.Port, screen.PortChanged));

        screen.Port = "3100";
        Assert.True(screen.PortChanged);
        await screen.SavePortCommand.ExecuteAsync(null);
        Assert.Equal(["port 3100"], _processes.Operations);
        Assert.False(screen.PortChanged);
    }

    [Fact]
    public async Task Its_log_is_opened_and_another_project_begins_clean()
    {
        var screen = Screen();
        await screen.ShowAsync(_project, runs: false);
        screen.OpenLogCommand.Execute(screen.Items[1]);
        Assert.Contains($"DevServer_project_{_project.Value}_own-1.log", Assert.Single(_dialogs.OpenedFiles), StringComparison.Ordinal);

        screen.NewName = "half";
        _processes.Processes.Clear();
        await screen.ShowAsync(ProjectId.New(), runs: false);
        Assert.Empty(screen.NewName);

        await screen.ShowAsync(null, runs: false);
        Assert.Empty(screen.Items);
    }
}
