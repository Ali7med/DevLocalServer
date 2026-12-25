using System.Collections;
using System.Reflection;
using Xunit;

namespace DevServer.Tests.Architecture;

/// <summary>
/// Exercises the two executables nothing in the solution references —
/// <c>DevServer.ServiceHost</c> and <c>DevServer.Elevation</c> — by loading them from disk
/// and driving their own code.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="IsolatedExecutableTests"/> guards what these images may <em>contain</em> — no
/// project reference, a fixed package set, no networking type — and does it without loading
/// them, because a conformance check must not put a privileged image's code one reflection
/// call away from running. This file is the other half: it verifies what two pieces of that
/// code actually <em>do</em>, which cannot be asserted without invoking them, and which the
/// isolation deliberately puts out of every other test's reach (they are referenced by
/// nothing, so no test can name their types).
/// </para>
/// <para>
/// So it loads the compiled assemblies and calls in by reflection. The methods reached are
/// pure — an argument parser, an edit of a search path, a refusal — none of them
/// starts a process or touches the network, so loading the image to run
/// them carries none of the risk the conformance file is written to avoid. The isolation is
/// preserved: there is still no compile-time edge from this project to either image, which is
/// the property that made them worth checking.
/// </para>
/// </remarks>
public sealed class IsolatedExecutableBehaviourTests
{
    // ---- CR-42: the host reads a declared environment variable out of its image path ----

    [Fact]
    public void The_service_host_parses_a_declared_environment_variable_and_would_apply_it()
    {
        var arguments = Assembly(ServiceHost).GetType("DevServer.ServiceHost.ServiceHostArguments", throwOnError: true)!;

        var parameters = new object?[]
        {
            new[]
            {
                "--child", @"C:\install\php\8.5.9\php-cgi.exe",
                "--working-directory", @"C:\install\php\8.5.9",
                "--environment", "PHP_FCGI_MAX_REQUESTS=0",
                "--environment", "WORKER_ADDRESS=127.0.0.1:9000",
                "--", "-b", "127.0.0.1:9000",
            },
            null,
            null,
        };

        var parsed = (bool)arguments
            .GetMethod("TryParse", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, parameters)!;

        Assert.True(parsed, parameters[2] as string);

        var environment = (IEnumerable)arguments
            .GetProperty("Environment")!
            .GetValue(parameters[1])!;

        var read = environment.Cast<object>()
            .ToDictionary(
                entry => (string)entry.GetType().GetProperty("Key")!.GetValue(entry)!,
                entry => (string)entry.GetType().GetProperty("Value")!.GetValue(entry)!,
                StringComparer.Ordinal);

        Assert.Equal("0", read["PHP_FCGI_MAX_REQUESTS"]);

        // Split on the first '=', so a value carrying one of its own survives whole.
        Assert.Equal("127.0.0.1:9000", read["WORKER_ADDRESS"]);
    }

    [Fact]
    public void A_malformed_environment_variable_is_refused_by_the_host()
    {
        // No '=', so no name: refused rather than dropped, because a host that silently
        // discarded it would start the tool without the setting the registration wrote in.
        var arguments = Assembly(ServiceHost).GetType("DevServer.ServiceHost.ServiceHostArguments", throwOnError: true)!;

        var parameters = new object?[]
        {
            new[]
            {
                "--child", @"C:\x\php-cgi.exe",
                "--working-directory", @"C:\x",
                "--environment", "PHP_FCGI_MAX_REQUESTS",
            },
            null,
            null,
        };

        var parsed = (bool)arguments
            .GetMethod("TryParse", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, parameters)!;

        Assert.False(parsed);
        Assert.NotNull(parameters[2]);
    }

    // ---- CR-34: the application looks for the service host where the build puts it ----

    [Fact]
    public void The_build_puts_the_service_host_where_the_application_looks_for_it()
    {
        // They disagreed once: the application looked beside itself and the build used ServiceHost\,
        // so every registration was refused and no service could be started at all.
        var built = new DirectoryInfo(AppContext.BaseDirectory);
        var app = Path.Combine(SolutionRoot, "src", "DevServer.App", "bin", built.Parent!.Name, built.Name);
        var host = DevServer.Infrastructure.Discovery.UserServiceRegistry.ServiceHostName;

        Assert.True(File.Exists(Path.Combine(app, host)), $"The build left no {host} in {app}.");
    }

    // ---- the elevated helper has no way to register a program with Windows ----

    [Theory]
    [InlineData("service-register")]
    [InlineData("service-deregister")]
    [InlineData("anything")]
    public void The_helper_refuses_what_is_not_one_of_its_verbs(string verb)
    {
        // Called in this process, which has no more rights than the tests: nothing is elevated here.
        var refused = Assembly(Elevation).GetType("DevServer.Elevation.Program", throwOnError: true)!
            .GetMethod("Main", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, [new[] { verb, "DevServer_sample_1.0" }]);

        Assert.Equal(2, refused);
    }

    private const string ServiceHost = "DevServer.ServiceHost";
    private const string Elevation = "DevServer.Elevation";

    // ---- the elevated helper changes one entry of the machine's search path, and no other ----

    private static string Path_(string method, string stored, string directory) =>
        (string)MachinePath.GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [stored, directory])!;

    private static Type MachinePath => Assembly(Elevation).GetType("DevServer.Elevation.MachinePath", throwOnError: true)!;

    [Fact]
    public void The_helper_leaves_the_entries_of_others_exactly_as_they_were_written()
    {
        const string Others = @"%SystemRoot%\system32;%JAVA_HOME%\bin;%NOT_SET_NOW%\x;C:\Tools\";

        var added = Path_("With", Others, @"C:\DevServer\php");

        Assert.Equal(@"C:\DevServer\php;" + Others, added);
        Assert.Equal(added, Path_("With", added, @"C:\DevServer\php\").Replace(@"php\;", "php;"));
        Assert.Equal(Others, Path_("Without", added, @"c:\devserver\PHP"));

        // Nothing to take away changes nothing, not even an empty entry somebody left.
        Assert.Equal(Others + ";;", Path_("Without", Others + ";;", @"C:\DevServer\php"));
    }

    [Fact]
    public void The_helper_knows_an_entry_that_is_written_with_a_variable()
    {
        var system = Environment.ExpandEnvironmentVariables(@"%SystemRoot%\system32");

        Assert.Equal("C:\\Tools", Path_("Without", @"%SystemRoot%\system32;C:\Tools", system));
        Assert.Equal(system + @";C:\Tools", Path_("With", @"C:\Tools;%SystemRoot%\system32", system));
    }

    [Fact]
    public void The_helper_writes_the_kind_of_value_in_which_windows_replaces_variables()
    {
        // A registry in a file of this test's own. Nothing of it is in the machine's, or in that of whoever runs this.
        using var directory = new Support.TemporaryDirectory();
        Assert.Equal(0, RegLoadAppKey(directory.File("registry"), out var opened, AllAccess, options: 0, reserved: 0));

        using (var key = Microsoft.Win32.RegistryKey.FromHandle(opened))
        {
            key.SetValue("Path", @"%SystemRoot%\system32", Microsoft.Win32.RegistryValueKind.String);

            var rewrite = MachinePath.GetMethod("Rewrite", BindingFlags.NonPublic | BindingFlags.Static)!;
            Func<string, string> add = stored => Path_("With", stored, @"C:\DevServer\php");

            Assert.True((bool)rewrite.Invoke(null, [key, add])!);
            Assert.False((bool)rewrite.Invoke(null, [key, add])!);

            Assert.Equal(
                @"C:\DevServer\php;%SystemRoot%\system32",
                key.GetValue("Path", null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames));
            Assert.Equal(Microsoft.Win32.RegistryValueKind.ExpandString, key.GetValueKind("Path"));
        }
    }

    private const int AllAccess = 0xF003F;

    [System.Runtime.InteropServices.DllImport("advapi32.dll", EntryPoint = "RegLoadAppKeyW", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int RegLoadAppKey(
        string file, out Microsoft.Win32.SafeHandles.SafeRegistryHandle key, int access, int options, int reserved);

    // ---- CR-70: the elevated helper writes names under .test into the hosts file, and nothing else ----

    private static T Hosts<T>(string method, params object[] arguments) =>
        (T)Assembly(Elevation).GetType("DevServer.Elevation.HostNames", throwOnError: true)!
            .GetMethod(method, BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, arguments)!;

    [Theory]
    [InlineData("shop.test", true)]
    [InlineData("my-shop-2.test", true)]
    [InlineData("www.google.com", false)]
    [InlineData("google.com.test", false)]
    [InlineData("shop.localhost", false)]
    [InlineData(".test", false)]
    [InlineData("-a.test", false)]
    [InlineData("a b.test", false)]
    [InlineData("a\n127.0.0.1 bank.example.test", false)]
    [InlineData("Shop.test", false)]
    public void The_helper_accepts_only_names_that_belong_to_nobody(string name, bool allowed)
    {
        Assert.Equal(allowed, Hosts<bool>("IsAllowed", name));

        if (!allowed)
        {
            // Refused before the file is read, so this changes nothing on the computer that runs it.
            Assert.Equal(3, Hosts<int>("Set", (object)new[] { "fine.test", name }));
        }
    }

    [Fact]
    public void The_helper_replaces_its_own_lines_and_keeps_everybody_elses()
    {
        const string Others = "# Copyright\r\n\t127.0.0.1 localhost\r\n10.0.0.5  printer # caf\u00e9\r\n";

        var once = Hosts<string>("Merge", Others, new[] { "shop.test", "blog.test" });
        Assert.StartsWith(Others, once);
        Assert.Contains("127.0.0.1 blog.test\r\n127.0.0.1 shop.test\r\n", once);

        Assert.Equal(once, Hosts<string>("Merge", once, new[] { "blog.test", "shop.test" }));

        var changed = Hosts<string>("Merge", once + "10.0.0.6 later\r\n", new[] { "new.test" });
        Assert.DoesNotContain("shop.test", changed);
        Assert.Contains("127.0.0.1 new.test", changed);
        Assert.Contains("10.0.0.6 later", changed);

        Assert.Equal(Others, Hosts<string>("Merge", once, Array.Empty<string>()));
    }

    [Fact]
    public void A_block_whose_end_somebody_removed_takes_nothing_with_it()
    {
        var once = Hosts<string>("Merge", "127.0.0.1 localhost\r\n", new[] { "shop.test" });
        var broken = once.Replace("# DevServer: end\r\n", "10.0.0.5 printer\r\n", StringComparison.Ordinal);

        Assert.Contains("10.0.0.5 printer", Hosts<string>("Merge", broken, new[] { "blog.test" }));
    }

    /// <summary>
    /// Loads one isolated executable's assembly from its build output, without a compile-time
    /// reference to it.
    /// </summary>
    /// <remarks>
    /// The configuration and location are derived the way <see cref="IsolatedExecutableTests"/>
    /// derives them — from this test assembly's own path and the solution root — so a Release
    /// run drives the Release image and never an older Debug one beside it. Both projects are
    /// built with the solution through <c>DevServer.App</c>'s build-order-only reference, so the
    /// output exists by the time this runs; if it does not, that is a build-graph regression and
    /// is reported as a failure rather than skipped.
    /// </remarks>
    private static Assembly Assembly(string project)
    {
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Name ?? "Debug";
        var output = Path.Combine(SolutionRoot, "src", project, "bin", configuration);

        Assert.True(Directory.Exists(output), $"{project} has no {configuration} output at {output}.");

        // The newest: after a move to another framework the old build stays on disk beside it.
        var candidates = Directory.GetFiles(output, $"{project}.dll", SearchOption.AllDirectories)
            .OrderByDescending(File.GetLastWriteTimeUtc).ToArray();

        Assert.True(candidates.Length > 0, $"No {project}.dll under {output}.");

        return System.Reflection.Assembly.LoadFrom(candidates[0]);
    }

    private static readonly string SolutionRoot = FindSolutionRoot();

    private static string FindSolutionRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null && !File.Exists(Path.Combine(current.FullName, "DevServer.slnx")))
        {
            current = current.Parent;
        }

        Assert.True(current is not null, $"No DevServer.slnx above {AppContext.BaseDirectory}.");

        return current!.FullName;
    }
}
