using System.ComponentModel;
using System.Reflection;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Paths;
using DevServer.Mcp;
using DevServer.Tests.Support;
using ModelContextProtocol.Server;
using Xunit;

namespace DevServer.Tests.Mcp;

/// <summary>What an AI tool may do here, and what it is told (CR-74). The program itself is tried by the end-to-end run.</summary>
public sealed class McpToolsTests
{
    private static IEnumerable<(MethodInfo Method, McpServerToolAttribute Tool)> All() => typeof(Tools)
        .GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly)
        .Select(method => (method, method.GetCustomAttribute<McpServerToolAttribute>()!))
        .Where(entry => entry.Item2 is not null);

    [Fact]
    public void Every_tool_says_what_it_does_and_none_can_destroy_anything()
    {
        Assert.Equal(9, All().Count());

        foreach (var (method, tool) in All())
        {
            Assert.StartsWith("devserver_", tool.Name, StringComparison.Ordinal);
            Assert.True(tool.ReadOnly || !tool.Destructive, tool.Name);
            Assert.False(tool.OpenWorld, tool.Name);
            Assert.NotEmpty(method.GetCustomAttribute<DescriptionAttribute>()!.Description);

            // A model chooses an argument by its description alone.
            Assert.All(
                method.GetParameters().Where(parameter => parameter.ParameterType != typeof(CancellationToken)),
                parameter => Assert.NotEmpty(parameter.GetCustomAttribute<DescriptionAttribute>()!.Description));
        }
    }

    [Fact]
    public void What_only_looks_is_marked_so()
    {
        Assert.Equal(
            ["devserver_control_server", "devserver_open_page", "devserver_start_project", "devserver_stop_project"],
            All().Where(entry => !entry.Tool.ReadOnly).Select(entry => entry.Tool.Name!).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Whatever_would_ask_the_user_is_refused() =>
        Assert.Equal(ApprovalDecision.Declined, await new RefuseEverything().RequestAsync(null!));

    [Fact]
    public void A_problem_is_said_in_words_with_its_code()
    {
        var said = Explain.Say("Shop did not start.", [Problem.Error(ProblemCodes.ServicePortInUse, "DevServer_nginx", "80: Skype")]);

        Assert.StartsWith("Shop did not start. ", said, StringComparison.Ordinal);
        Assert.Contains("(service.port_in_use, DevServer_nginx, 80: Skype)", said, StringComparison.Ordinal);
        Assert.Contains("port", said, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("made.up", Explain.One(Problem.Error("made.up")));
    }

    [Fact]
    public void A_program_in_a_folder_of_its_own_uses_what_the_application_has()
    {
        using var directory = new TemporaryDirectory();
        var own = Path.Combine(directory.Path, "Mcp");
        Directory.CreateDirectory(own);

        Assert.Equal(own, InstallationFolder.Of(own));

        Directory.CreateDirectory(Path.Combine(directory.Path, "Content"));
        Assert.Equal(directory.Path, InstallationFolder.Of(own));
        Assert.Equal(directory.Path, InstallationFolder.Of(own + Path.DirectorySeparatorChar));

        Directory.CreateDirectory(Path.Combine(own, "Content"));
        Assert.Equal(own, InstallationFolder.Of(own));
    }
}
