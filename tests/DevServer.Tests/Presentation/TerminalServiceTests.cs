using DevServer.App.Services;
using DevServer.Core.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>What a Project's terminal is started with (CR-58).</summary>
public sealed class TerminalServiceTests
{
    [Fact]
    public void The_project_s_tools_are_searched_before_the_user_s_own()
    {
        var start = TerminalService.Compose(Toolset(new("PHP", "8.5.9", @"C:\php"), new("Composer", "2.9.1", @"C:\composer")));

        Assert.Equal(@"D:\work\shop", start.WorkingDirectory);
        Assert.Equal($@"C:\php;C:\composer;{Environment.GetEnvironmentVariable("PATH")}", start.Environment["PATH"]);
        Assert.Equal("/D /C start \"DevServer\" cmd.exe /K echo PHP 8.5.9, Composer 2.9.1", start.Arguments);
    }

    [Fact]
    public void Another_version_on_the_user_s_search_path_is_not_searched()
    {
        var system = Environment.SystemDirectory;

        var start = TerminalService.Compose(Toolset(new ProjectTool("PHP", "8.5.9", @"C:\php")) with { OtherVersions = [system] });

        Assert.Contains(system, Environment.GetEnvironmentVariable("PATH")!, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(system, start.Environment["PATH"]!.Split(';'), StringComparer.OrdinalIgnoreCase);
    }

    [Fact]
    public void Nothing_that_could_run_as_a_command_reaches_the_prompt()
    {
        var start = TerminalService.Compose(Toolset(new("PHP", "8.5.9 & del *", @"C:\php"), new("Node.js", "24.1.0", @"C:\node")));

        Assert.EndsWith(" cmd.exe /K echo Node.js 24.1.0", start.Arguments, StringComparison.Ordinal);
    }

    [Fact]
    public void A_folder_that_is_gone_is_reported() =>
        Assert.False(new TerminalService().Open(new ProjectToolset { Location = @"C:\never\created", Tools = [] }));

    private static ProjectToolset Toolset(params ProjectTool[] tools) => new() { Location = @"D:\work\shop", Tools = tools };
}
