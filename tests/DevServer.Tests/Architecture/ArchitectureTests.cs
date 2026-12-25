using System.Reflection;
using DevServer.Core.Results;
using Xunit;

namespace DevServer.Tests.Architecture;

/// <summary>
/// Enforces the constraints that reviews are bad at catching, because they erode one
/// small change at a time (14-SOLUTION_ARCHITECTURE.md §20.4 gates G4 and G5;
/// 00-ARCHITECTURE_RULES.md Rules 2 and 3).
/// </summary>
public sealed class ArchitectureTests
{
    private static readonly Assembly Core = typeof(OperationResult).Assembly;
    private static readonly Assembly Packages = typeof(DevServer.Packages.PackagesAssemblyMarker).Assembly;

    /// <summary>Technologies Rule 3 names explicitly as forbidden knowledge for the Core.</summary>
    private static readonly string[] ForbiddenTechnologies =
    [
        "Php", "PHP", "Apache", "Nginx", "MySql", "MySQL", "MariaDb", "MariaDB",
        "Redis", "NodeJs", "Node_js", "Python", "Composer", "Mailpit", "Git",
    ];

    private static readonly string[] ForbiddenCoreReferences =
    [
        "PresentationFramework",  // WPF
        "PresentationCore",
        "WindowsBase",
        "System.Windows.Forms",
        "Microsoft.Data.Sqlite",  // storage
        "System.Data.SQLite",
        "Serilog",                // a logging product
        "System.Net.Http",        // transport
        "DevServer.Infrastructure",
        "DevServer.Packages",
        "DevServer.App",
    ];

    [Fact]
    public void Core_depends_on_nothing_technological()
    {
        // Rule 3 and 14-SOLUTION_ARCHITECTURE.md C2/C3. The Core's platform-neutral target
        // framework already makes most of this impossible; this catches the rest, such as
        // someone adding a storage or logging package reference.
        var referenced = Core.GetReferencedAssemblies().Select(a => a.Name!).ToArray();

        var violations = referenced
            .Where(name => ForbiddenCoreReferences.Any(
                forbidden => name.Equals(forbidden, StringComparison.OrdinalIgnoreCase)))
            .ToArray();

        Assert.Empty(violations);
    }

    [Fact]
    public void Core_names_no_specific_development_tool()
    {
        // Rule 3: the Core must never contain hardcoded knowledge about PHP, Apache,
        // Nginx, MySQL, MariaDB, Redis, Node.js, Python, Composer or Git. A single
        // occurrence is a defect, because per-tool branching is how this rule dies.
        Assert.Empty(ToolNamesIn(Core));
    }

    [Fact]
    public void Package_definition_layer_names_no_specific_development_tool()
    {
        // 14-SOLUTION_ARCHITECTURE.md §5.6: this layer may branch on a declared *kind*,
        // never on a tool's identity. It is also the layer where a per-tool branch is most
        // tempting, because it is the one that interprets declarations — so leaving the
        // scan on the Core alone would leave it unenforced exactly where it is needed.
        // Adding support for a tool is a data addition (§2.2); a tool name appearing in
        // this assembly means it became a code change.
        Assert.Empty(ToolNamesIn(Packages));
    }

    [Fact]
    public void No_text_in_the_core_or_the_package_definition_layer_names_a_shipped_tool()
    {
        // The two tests above read the names of types and members. A branch on a tool is written with a text,
        // `if (id == "nginx")`, and passed them both. What is asked for is every tool there is a description of.
        Assert.Contains("nginx", ToolNames.All);
        Assert.Contains("wordpress", ToolNames.All);
        Assert.True(ToolNames.IsNamedIn("nginx-site") && ToolNames.IsNamedIn("GitFolder") && ToolNames.IsNamedIn("use MySQL") && !ToolNames.IsNamedIn("digits"));

        // That it finds them where they are allowed, in what AI tools are told, says that it can find them.
        Assert.Contains(ToolNames.TextsIn(typeof(DevServer.Mcp.Tools).Assembly), ToolNames.IsNamedIn);

        Assert.DoesNotContain(ToolNames.TextsIn(Core), ToolNames.IsNamedIn);
        Assert.DoesNotContain(ToolNames.TextsIn(Packages), ToolNames.IsNamedIn);
    }

    /// <summary>Type and member names in <paramref name="assembly"/> that name a development tool.</summary>
    private static string[] ToolNamesIn(Assembly assembly)
    {
        var names = new List<string>();

        foreach (var type in assembly.GetTypes())
        {
            names.Add(type.FullName ?? type.Name);
            names.AddRange(type.GetMembers(
                    BindingFlags.Public | BindingFlags.NonPublic |
                    BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .Select(m => m.Name));
        }

        return names
            .Where(name => ForbiddenTechnologies.Any(t => name.Contains(t, StringComparison.Ordinal)) || ToolNames.IsNamedIn(name))
            .Distinct()
            .ToArray();
    }

    [Fact]
    public void Package_definition_layer_performs_no_platform_work()
    {
        // 14-SOLUTION_ARCHITECTURE.md §5.6: this layer decides WHAT steps an operation
        // needs; executing them belongs to Infrastructure. Referencing Infrastructure
        // would merge those two responsibilities.
        var referenced = Packages.GetReferencedAssemblies().Select(a => a.Name!).ToArray();

        Assert.DoesNotContain("DevServer.Infrastructure", referenced);
        Assert.DoesNotContain("DevServer.App", referenced);
        Assert.DoesNotContain("Microsoft.Data.Sqlite", referenced);
    }

    [Fact]
    public void Nothing_references_the_application_project()
    {
        // DevServer.App is the top of the graph. Anything depending on it would create a
        // cycle through the composition root.
        Assert.DoesNotContain("DevServer.App", Core.GetReferencedAssemblies().Select(a => a.Name!));
        Assert.DoesNotContain("DevServer.App", Packages.GetReferencedAssemblies().Select(a => a.Name!));

        var infrastructure = typeof(DevServer.Infrastructure.Logging.LoggingBootstrapper).Assembly;
        Assert.DoesNotContain("DevServer.App", infrastructure.GetReferencedAssemblies().Select(a => a.Name!));
    }
}
