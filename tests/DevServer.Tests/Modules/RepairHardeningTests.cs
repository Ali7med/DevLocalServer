using System.Reflection;
using System.Security.Principal;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.PackageManager.Workflow;
using DevServer.Core.Modules.VersionManager.Workflow;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Modules;

/// <summary>
/// CR-36, the repair half, driven for real against a scratch install this process owns.
/// </summary>
/// <remarks>
/// <para>
/// The wiring proof lives in <see cref="ServiceRegistrationTests"/> and asks a fake registry
/// whether the repair deregistered and re-registered. This asks the operating system the
/// harder question the wiring proof cannot: with the interactive user's write actually denied
/// on the installed root — the state a registered <c>LocalSystem</c> service leaves it in — does
/// the repair's own unelevated write land? It does only because the workflow loosens the root
/// first, and this drives that end to end.
/// </para>
/// <para>
/// The ACL is the real one. <c>DevServer.Elevation.InstallRootAccess</c> is reached by reflection
/// rather than by reference, the way <see cref="IsolatedExecutableBehaviourTests"/> reaches it,
/// because that image is referenced by nothing on purpose (the isolation conformance test) and
/// so no test can name its types. The <see cref="AclServiceRegistry"/> stands in for the elevated
/// helper by calling the very method the helper calls — <c>Tighten</c> at registration,
/// <c>Loosen</c> at deregistration — so the tighten/loosen the repair depends on is genuine; what
/// is faithfully simulated is only the elevation and the Service Control Manager entry, neither of
/// which a test can create. The file write standing in for <c>extractArchive</c> is the same
/// OS-level write the real step makes, and the ACL denies it the same way regardless of which code
/// issues it.
/// </para>
/// <para>
/// <b>This test is the guard the task asked for: it fails if the loosen is removed.</b> Without
/// the workflow's loosen the scratch root stays tightened, the repair's write is denied, the step
/// reports a failure and the repair does not succeed — so the success assertion below goes red the
/// moment <c>LoosenForRepairAsync</c> stops being called.
/// </para>
/// </remarks>
public sealed class RepairHardeningTests
{
    [Fact]
    public async Task A_repair_writes_into_a_hardened_root_because_the_workflow_loosens_it_first_and_re_tightens_after()
    {
        var access = new InstallRootAccessBridge();

        var root = Path.Combine(Path.GetTempPath(), "devserver-repair-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "php-cgi.exe"), "the installed binary");

        var sid = WindowsIdentity.GetCurrent().User!.Value;

        Assert.True(PackageId.TryCreate("php", out var id));
        const string version = "8.5.9";
        var record = new InstallationRecord
        {
            PackageId = id!.Value,
            Version = version,
            InstallRoot = root,
            DeclarationRevision = "1",
            InstalledAt = DateTimeOffset.UnixEpoch,
            CreatedPaths = [],
        };

        var name = ServiceName.Derive(id.Value, version);
        var registry = new AclServiceRegistry(access, sid);

        try
        {
            // The starting state a registered LocalSystem service leaves behind: an entry on the
            // machine and a root the interactive user — this process — can no longer write.
            registry.SeedRegistered(name, root);

            Assert.ThrowsAny<UnauthorizedAccessException>(
                () => File.WriteAllText(Path.Combine(root, "swapped.exe"), "malicious"));

            var executor = new WritingStepExecutor(root);
            var module = Build(executor, registry, new FakeDeclaredServiceSource().Declaring(id.Value));

            // A repair carrying already-resolved steps (the Repair Manager's shape), so nothing is
            // retrieved and the file write is the whole of what runs against the ACL.
            var report = await module.RepairAsync(new RepairRequest
            {
                InstallationRecord = record,
                Steps =
                [
                    new ResolvedStep
                    {
                        Kind = "extractArchive",
                        Label = "1:extractArchive",
                        Parameters = new Dictionary<string, string>(StringComparer.Ordinal),
                        ModifiesEnvironment = true,
                    },
                ],
            });

            // It worked, and it worked because the root was loosened before the step ran.
            Assert.True(report.Result.IsSuccess, Describe(report.Result));
            Assert.Equal([name.Value], registry.Deregistrations);
            Assert.Contains(Path.Combine(root, "php-cgi.exe"), executor.Written);
            Assert.Equal("repaired binary", File.ReadAllText(Path.Combine(root, "php-cgi.exe")));

            // Re-registered as the terminal step, which re-tightened: the interactive user cannot
            // swap the binary again.
            Assert.Contains(name.Value, registry.Registrations);
            Assert.ThrowsAny<UnauthorizedAccessException>(
                () => File.WriteAllText(Path.Combine(root, "swapped-again.exe"), "malicious"));
        }
        finally
        {
            // Loosen unconditionally before deleting, so a failed assertion cannot leave an
            // undeletable scratch directory (the Deny denies delete too).
            access.Loosen(root);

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

    private static string Describe(OperationResult result) =>
        result.Problems.Count == 0
            ? "the repair did not succeed"
            : string.Join("; ", result.Problems.Select(problem => $"{problem.Code}: {problem.Detail}"));

    private static IPackageOperations Build(
        IStepExecutor executor,
        IServiceRegistry registry,
        FakeDeclaredServiceSource declared)
    {
        var store = new FakeInstalledPackageStore();

        return new PackageManagerModule(
            executor,
            FakeApprovalService.Approving(),
            new FakeEnvironmentProbe(),
            new FakeRestorePointService(),
            new FakeOperationHistory(),
            new FakeInstallationRemover(),
            new FakeInstallationVerifier(),
            new FakeRepositoryOperations(),
            new FakeStepPlanResolver(),
            new FakePackageConfigurationStore(),
            store,
            new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()),
            new FakeUserPathRegistry(),
            declared,
            new FakeDeclaredDependencySource(),
            registry,
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance);
    }

    /// <summary>Writes a file into the installed root, the way <c>extractArchive</c> would.</summary>
    /// <remarks>
    /// Reports an ACL-denied write as an operational failure rather than throwing, which is what
    /// the real step executor does (§17.2 class 2) — so a repair that reaches the file step with
    /// the root still tightened fails cleanly, and the success assertion is what catches it.
    /// </remarks>
    private sealed class WritingStepExecutor : IStepExecutor
    {
        private readonly string _root;

        public WritingStepExecutor(string root) => _root = root;

        public List<string> Written { get; } = [];

        public Task<OperationResult> ExecuteAsync(ResolvedStep step, CancellationToken cancellationToken = default)
        {
            var target = Path.Combine(_root, "php-cgi.exe");

            try
            {
                File.WriteAllText(target, "repaired binary");
                Written.Add(target);
                return Task.FromResult(OperationResult.Success());
            }
            catch (UnauthorizedAccessException ex)
            {
                return Task.FromResult(OperationResult.Failure(
                    Problem.Error("StepWriteDenied", target, ex.Message)));
            }
        }
    }

    /// <summary>
    /// The Service Control Manager stood in for by the two ACL edits the elevated helper makes.
    /// </summary>
    /// <remarks>
    /// It performs the <em>real</em> tighten at registration and the real loosen at deregistration
    /// — the same <c>InstallRootAccess</c> calls the helper's <c>service-register</c> and
    /// <c>service-deregister</c> verbs make — and only fakes the elevation and the machine entry.
    /// That is what lets the repair's dependence on the loosen be proven against the operating
    /// system rather than against a mock.
    /// </remarks>
    private sealed class AclServiceRegistry : IServiceRegistry
    {
        private readonly InstallRootAccessBridge _access;
        private readonly string _sid;
        private readonly HashSet<string> _registered = new(StringComparer.OrdinalIgnoreCase);

        public AclServiceRegistry(InstallRootAccessBridge access, string sid)
        {
            _access = access;
            _sid = sid;
        }

        public bool LocksInstallRoot => true;

        public List<string> Registrations { get; } = [];

        public List<string> Deregistrations { get; } = [];

        /// <summary>Puts the machine into the registered-and-tightened state a repair starts from.</summary>
        public void SeedRegistered(ServiceName name, string root)
        {
            _registered.Add(name.Value);
            Assert.True(_access.Tighten(root, _sid), "the scratch root could not be tightened");
        }

        public ServiceRegistryEntry Query(ServiceName name) =>
            _registered.Contains(name.Value)
                ? new ServiceRegistryEntry { IsRegistered = true, State = ServiceRunState.Stopped }
                : ServiceRegistryEntry.Absent;

        public Task<OperationResult> RegisterAsync(
            ServiceRegistration registration,
            CancellationToken cancellationToken = default)
        {
            Registrations.Add(registration.Name.Value);
            _registered.Add(registration.Name.Value);

            // Re-tighten exactly as the elevated register verb does, against the working directory
            // it is handed (the installed root).
            _access.Tighten(registration.WorkingDirectory, _sid);

            return Task.FromResult(OperationResult.Success());
        }

        public Task<OperationResult> DeregisterAsync(
            ServiceName name,
            string installRoot,
            CancellationToken cancellationToken = default)
        {
            Deregistrations.Add(name.Value);
            _registered.Remove(name.Value);

            // Loosen exactly as the elevated deregister verb does, so the caller's writes can land.
            Assert.True(_access.Loosen(installRoot), "the scratch root could not be loosened");

            return Task.FromResult(OperationResult.Success());
        }

        public Task<OperationResult> StartAsync(ServiceName name, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult.Success());

        public Task<OperationResult> StopAsync(ServiceName name, CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult.Success());
    }

    /// <summary>
    /// Reaches <c>DevServer.Elevation.InstallRootAccess</c> by reflection, the way
    /// <see cref="IsolatedExecutableBehaviourTests"/> does.
    /// </summary>
    /// <remarks>
    /// The two ACL methods are pure directory edits — no service is registered, no process
    /// started, nothing touches the network — so loading the image to call them carries none of
    /// the risk the isolation conformance file exists to avoid, and there is still no compile-time
    /// edge from this project to that image.
    /// </remarks>
    private sealed class InstallRootAccessBridge
    {
        private readonly MethodInfo _tighten;
        private readonly MethodInfo _loosen;

        public InstallRootAccessBridge()
        {
            var type = ElevationAssembly()
                .GetType("DevServer.Elevation.InstallRootAccess", throwOnError: true)!;

            _tighten = type.GetMethod("Tighten", BindingFlags.NonPublic | BindingFlags.Static)!;
            _loosen = type.GetMethod("Loosen", BindingFlags.NonPublic | BindingFlags.Static)!;
        }

        public bool Tighten(string root, string sid) => (bool)_tighten.Invoke(null, [root, sid])!;

        public bool Loosen(string root) => (bool)_loosen.Invoke(null, [root])!;

        private static Assembly ElevationAssembly()
        {
            const string project = "DevServer.Elevation";
            var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Name ?? "Debug";
            var output = Path.Combine(SolutionRoot(), "src", project, "bin", configuration);

            Assert.True(Directory.Exists(output), $"{project} has no {configuration} output at {output}.");

            var candidates = Directory.GetFiles(output, $"{project}.dll", SearchOption.AllDirectories);

            Assert.True(candidates.Length > 0, $"No {project}.dll under {output}.");

            return Assembly.LoadFrom(candidates[0]);
        }

        private static string SolutionRoot()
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
}
