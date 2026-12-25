using System.ComponentModel;
using System.Reflection;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Mcp;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Mcp;

/// <summary>What an AI tool reads of a project's own logs.</summary>
public sealed class ProjectLogReaderTests
{
    private static readonly Project Shop = new()
    {
        Id = ProjectId.New(), Name = "Shop", Location = @"D:\shop", Type = ProjectType.TryCreate("laravel", out var type) ? type.Value : default,
        Origin = ProjectOrigin.Registered, RegisteredAt = DateTimeOffset.UnixEpoch,
    };

    private readonly FakeProjectProcesses.Logs _files = new() { Lines = ["one ERROR", "", "two", "three error"] };
    private readonly FakeProjectProcesses _processes = new();

    private Task<IReadOnlyList<LogText>> ReadAsync(ProjectLog log, int lines = 50, string? contains = null) =>
        new ProjectLogReader(new Own(log), _processes, _files).ReadAsync(Shop, lines, contains, default);

    [Fact]
    public async Task Its_own_log_comes_first_and_then_what_its_commands_say()
    {
        _processes.Processes.Add(new ProjectProcess { Id = "queue", Command = "php artisan queue:work", IsOn = true });
        _processes.Processes.Add(new ProjectProcess { Id = "schedule", Command = "php artisan schedule:work", IsOn = false });

        var read = await ReadAsync(new ProjectLog { Name = "laravel.log", Set = "laravel.log", Path = @"D:\shop\laravel.log" });

        Assert.Equal(["project", "queue"], read.Select(log => log.Kind));
        Assert.Equal((@"D:\shop\laravel.log", null), (read[0].Path, read[0].Note));
        Assert.Equal(["one ERROR", "two", "three error"], read[0].Lines);
        Assert.Equal(["three error"], (await ReadAsync(new ProjectLog { Name = "a", Set = "a", Path = "a" }, lines: 1, contains: "error"))[0].Lines);
    }

    [Fact]
    public async Task Why_there_is_nothing_in_it_is_said()
    {
        var off = await ReadAsync(new ProjectLog { Name = "debug.log", Set = "a", Path = "a", State = ProjectLogState.Off, Off = ["WP_DEBUG", "WP_DEBUG_LOG"], SetIn = "wp-config.php" });
        var absent = await ReadAsync(new ProjectLog { Name = "logs", Set = "a", Path = "a", State = ProjectLogState.NotYet });

        Assert.Empty(off[0].Lines);
        Assert.Contains("WP_DEBUG and WP_DEBUG_LOG are off in wp-config.php", off[0].Note);
        Assert.Empty(absent[0].Lines);
        Assert.Contains("not there yet", absent[0].Note);
    }

    [Fact]
    public void The_tool_says_that_errors_of_a_project_are_in_its_own_log()
    {
        var tool = typeof(Tools).GetMethod(nameof(Tools.ReadLogAsync))!;
        var said = tool.GetCustomAttribute<DescriptionAttribute>()!.Description;

        Assert.Contains("Laravel and WordPress", said);
        Assert.DoesNotContain("is the one with errors from project code", said);
        Assert.All(["server", "project"], name => Assert.True(tool.GetParameters().Single(parameter => parameter.Name == name).IsOptional));
    }

    private sealed class Own(ProjectLog log) : IProjectLogs
    {
        public Task<IReadOnlyList<ProjectLog>> OfAsync(Project project, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ProjectLog>>([log]);

        public Task<OperationResult> TurnOnAsync(Project project, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
