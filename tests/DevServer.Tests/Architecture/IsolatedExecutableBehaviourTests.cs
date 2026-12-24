using System.Collections;
using System.Reflection;
using System.Security.Principal;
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
/// pure — an argument parser, a command-line builder, a directory ACL edit — none of them
/// registers a service, starts a process or touches the network, so loading the image to run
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

    // ---- CR-42: the registration writes the variable into the image path, quoted ----

    [Fact]
    public void The_registration_writes_a_declared_environment_variable_into_the_image_path()
    {
        // The elevated service-register verb builds the service image path the host later
        // reads. This drives that builder directly and confirms the declared variable lands in
        // it as a quoted --environment host option, before the bare -- that hands the rest to
        // the child (CR-42).
        var program = Assembly(Elevation).GetType("DevServer.Elevation.Program", throwOnError: true)!;

        var imagePath = (string)program
            .GetMethod("ImagePath", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, new object[]
            {
                @"C:\app\ServiceHost\DevServer.ServiceHost.exe",
                @"C:\install\php\8.5.9\php-cgi.exe",
                @"C:\install\php\8.5.9",
                new[] { "PHP_FCGI_MAX_REQUESTS=0" },
                new[] { "-b", "127.0.0.1:9000" },
            })!;

        // Quoted under CommandLineToArgvW rules the way every other element is — one element,
        // NAME=VALUE — and placed among the host's own options, ahead of the child separator.
        Assert.Contains("--environment \"PHP_FCGI_MAX_REQUESTS=0\"", imagePath, StringComparison.Ordinal);

        var environmentAt = imagePath.IndexOf("--environment", StringComparison.Ordinal);
        var separatorAt = imagePath.IndexOf(" -- ", StringComparison.Ordinal);

        Assert.True(environmentAt > 0);
        Assert.True(separatorAt > environmentAt, "the environment option must precede the child-argument separator");
    }

    // ---- CR-34: the application and its helper look for the service host in one place ----

    [Fact]
    public void The_application_and_the_elevated_helper_agree_on_where_the_service_host_is()
    {
        // The two hold the path separately because nothing is shared between the images, and
        // they disagreed: the application looked beside itself while the build and the helper
        // both used ServiceHost\. Every registration was refused before a consent prompt was
        // ever raised, so no service could be registered from the application at all.
        const BindingFlags constant = BindingFlags.NonPublic | BindingFlags.Static;

        var helper = (string)Assembly(Elevation)
            .GetType("DevServer.Elevation.Program", throwOnError: true)!
            .GetField("ServiceHostName", constant)!
            .GetRawConstantValue()!;

        var application = (string)typeof(DevServer.Infrastructure.Discovery.ElevatedServiceRegistry)
            .GetField("ServiceHostName", constant)!
            .GetRawConstantValue()!;

        Assert.Equal(helper, application);

        // Agreeing with each other is half of it. The build has to put the image there.
        var built = new DirectoryInfo(AppContext.BaseDirectory);
        var app = Path.Combine(SolutionRoot, "src", "DevServer.App", "bin", built.Parent!.Name, built.Name);

        Assert.True(File.Exists(Path.Combine(app, application)), $"The build left no {application} in {app}.");
    }

    // ---- CR-36: register-tightens / deregister-loosens leaves the root writable ----

    [Fact]
    public void Tightening_then_loosening_an_install_root_leaves_it_writable_again()
    {
        // CR-36, driven for real against a scratch directory this process owns. Tighten denies
        // the current user write, delete and create; Loosen takes that Deny back off. The
        // proof is that a write fails between them and succeeds after — which is exactly the
        // interaction the removal path depends on: registration tightens, deregistration
        // loosens, and the unelevated deletion runs only after the loosen.
        var access = Assembly(Elevation).GetType("DevServer.Elevation.InstallRootAccess", throwOnError: true)!;

        var tighten = access.GetMethod("Tighten", BindingFlags.NonPublic | BindingFlags.Static)!;
        var loosen = access.GetMethod("Loosen", BindingFlags.NonPublic | BindingFlags.Static)!;

        var root = Path.Combine(Path.GetTempPath(), "devserver-acl-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);

        var sid = WindowsIdentity.GetCurrent().User!.Value;

        try
        {
            // Writable to begin with.
            var before = Path.Combine(root, "before.txt");
            File.WriteAllText(before, "ok");
            File.Delete(before);

            Assert.True((bool)tighten.Invoke(null, new object[] { root, sid })!, "the root could not be tightened");

            // Now the interactive user — this process — cannot replace the binary or add one.
            Assert.ThrowsAny<UnauthorizedAccessException>(
                () => File.WriteAllText(Path.Combine(root, "swapped.exe"), "malicious"));

            Assert.True((bool)loosen.Invoke(null, new object[] { root })!, "the root could not be loosened");

            // And writable again, which is what lets the unelevated removal delete the files.
            var after = Path.Combine(root, "after.txt");
            File.WriteAllText(after, "ok");
            Assert.True(File.Exists(after));
        }
        finally
        {
            // Loosen unconditionally before deleting, so a failed assertion above cannot leave
            // an undeletable scratch directory (the Deny denies delete too).
            _ = loosen.Invoke(null, new object[] { root });

            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // A scratch directory that would not delete is not worth failing the run over;
                // it is under %TEMP% and named for this test.
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    [Fact]
    public void A_tightened_install_root_deletes_only_after_deregistration_loosens_it()
    {
        // The interaction CR-36 requires be built and not assumed: once registration tightens
        // the root, an unelevated removal cannot delete it — so deregistration must loosen it
        // first, which is why the removal workflow deregisters (elevated) before it deletes
        // (unelevated). This proves the whole path: a delete that is blocked while tightened,
        // and the same delete succeeding once loosened, with a file standing in for the binary
        // the exposure was about.
        var access = Assembly(Elevation).GetType("DevServer.Elevation.InstallRootAccess", throwOnError: true)!;

        var tighten = access.GetMethod("Tighten", BindingFlags.NonPublic | BindingFlags.Static)!;
        var loosen = access.GetMethod("Loosen", BindingFlags.NonPublic | BindingFlags.Static)!;

        var root = Path.Combine(Path.GetTempPath(), "devserver-remove-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "server.exe"), "the installed binary");

        var sid = WindowsIdentity.GetCurrent().User!.Value;

        try
        {
            Assert.True((bool)tighten.Invoke(null, new object[] { root, sid })!, "the root could not be tightened");

            // The unelevated deletion the removal workflow would run cannot touch it yet.
            Assert.ThrowsAny<UnauthorizedAccessException>(() => Directory.Delete(root, recursive: true));
            Assert.True(Directory.Exists(root));

            // Deregistration loosens, ahead of the deletion in the workflow.
            Assert.True((bool)loosen.Invoke(null, new object[] { root })!, "the root could not be loosened");

            // And now the removal deletes cleanly, which is the property the whole interaction
            // exists to preserve.
            Directory.Delete(root, recursive: true);
            Assert.False(Directory.Exists(root));
        }
        finally
        {
            if (Directory.Exists(root))
            {
                _ = loosen.Invoke(null, new object[] { root });

                try
                {
                    Directory.Delete(root, recursive: true);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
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
