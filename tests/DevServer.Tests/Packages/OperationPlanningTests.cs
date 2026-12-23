using DevServer.Core.Abstractions;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Packages.Steps;
using DevServer.Infrastructure.Repository;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>
/// Verifies that the requests the Package Manager takes can actually be produced, from the
/// declarations that actually ship.
/// </summary>
/// <remarks>
/// <para>
/// <b>The gap this closes was invisible to a green suite.</b> Every installation test in
/// this project hand-built its <c>InstallRequest</c>, and no code in the solution built
/// one — so the module's published contract had no caller, and the two properties that
/// made it uncallable (steps that need an artifact retrieved after approval, and a
/// versioned root nothing knew the base of) were never exercised. Tests that construct
/// their own inputs cannot ask whether the real inputs are constructible.
/// </para>
/// <para>
/// So these drive the shipped declarations rather than samples of them, and they stop
/// exactly where the shipped content is designed to stop: at a refusal. Nothing here
/// arranges a published digest or an absolute location, because a test that passed by
/// skipping verification would assert the opposite of what §12.5 requires.
/// </para>
/// </remarks>
public sealed class OperationPlanningTests
{
    /// <summary>Where the shipped content is copied beside the test assembly.</summary>
    private static string ContentDirectory => Path.Combine(AppContext.BaseDirectory, "Content");

    /// <summary>A planner over the declarations this build actually ships.</summary>
    private static (DeclaredOperationPlanner Planner, DeclaredStepPlanResolver Resolver, PackageCatalog Catalog) Shipped()
    {
        var directory = Path.Combine(ContentDirectory, "Declarations");

        Assert.True(
            Directory.Exists(directory),
            $"Shipped declarations were not copied to the output at {directory}.");

        var catalog = PackageCatalog.Load(
            Directory.EnumerateFiles(directory, "*.json")
                .ToDictionary(file => Path.GetFileName(file) ?? file, File.ReadAllText, StringComparer.Ordinal));

        var provider = new PackageCatalogProvider();
        provider.Set(catalog);

        return (new DeclaredOperationPlanner(provider, new DeclaredValueSource(provider)), new DeclaredStepPlanResolver(provider, TestAppPaths.At(@"C:\DevServer")), catalog);
    }

    /// <summary>
    /// Every Package the catalog ships, with its newest declared version.
    /// </summary>
    /// <remarks>
    /// Driven from the catalog rather than from a list of identifiers, so this stays a
    /// statement about shapes (Rule 3) instead of a list of three tools that has to be
    /// edited whenever the catalog grows.
    /// </remarks>
    public static TheoryData<string, string> EveryShippedVersion
    {
        get
        {
            var data = new TheoryData<string, string>();

            // A module is only ever placed into its own Package: see ModuleTests.
            foreach (var declaration in Shipped().Catalog.Declarations.Where(declaration => declaration.PartOf is null))
            {
                foreach (var version in declaration.Versions)
                {
                    data.Add(declaration.Id.Value, version.Version);
                }
            }

            return data;
        }
    }

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    /// <summary>
    /// The values a caller supplies for the placeholders a declaration leaves to the user.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A port, because CR-13 keeps a port out of shipped content — the application runs as
    /// a standard user and cannot bind below 1024, so the value has to be one the developer
    /// can change. Supplied generously rather than per Package: a declaration that grows a
    /// placeholder nobody supplies should fail these tests loudly rather than be quietly
    /// accommodated.
    /// </para>
    /// <para>
    /// The other two are CR-35's, and they are here for the same reason the port is: a
    /// binding between two Packages is a rendered configuration file, and the file needs a
    /// directory to publish and an address to hand dynamic requests to. Both are facts about
    /// one machine's installation rather than constants, so neither can be shipped content —
    /// which is exactly why they arrive through this channel and not out of a declaration.
    /// </remarks>
    private static readonly Dictionary<string, string> Supplied =
        new(StringComparer.Ordinal)
        {
            ["port"] = "3307",
            ["documentRoot"] = "C:/projects/example/public",
            ["runtimeAddress"] = "127.0.0.1:9000",
        };

    // ---- the thing that was impossible ----

    /// <summary>Where the retrieval would have put each further file of the plan.</summary>
    private static Dictionary<string, string> AdditionsOf(StepPlan plan, string folder) =>
        plan.Additions.ToDictionary(
            addition => addition.Artifact.IntegrityReference,
            addition => Path.Combine(folder, $"{addition.Name}.bin"));

    [Theory]
    [MemberData(nameof(EveryShippedVersion))]
    public void A_shipped_declaration_plans_into_a_request_whose_steps_resolve(string package, string version)
    {
        // The whole point of this wave, in one assertion. Before the plan existed, an
        // InstallRequest could not be built at all: its steps had to be resolved, and
        // resolving the two kinds every shipped declaration uses needs the artifact path,
        // which does not exist until the operation retrieves one — after approval. So this
        // walks the real path. Plan first, with no artifact; resolve afterwards, with one.
        using var temporary = new TemporaryDirectory();

        var (planner, resolver, _) = Shipped();
        var root = Path.Combine(temporary.Path, "packages", package, version);

        var planned = planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = Id(package),
            Version = version,
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
            SuppliedValues = Supplied,
            DataDirectory = Path.Combine(temporary.Path, "data", package),
        });

        Assert.True(
            planned.IsSuccess,
            $"{package} {version} could not be planned: " +
            string.Join(", ", planned.Problems.Select(problem => $"{problem.Code} {problem.Detail}")));

        var request = planned.Value!;

        Assert.Equal(version, request.Version);
        Assert.NotEmpty(request.Plan.Steps);

        // Resolution, at the point the workflow reaches it: the artifact has been retrieved
        // and verified, and the versioned root was derived before any of it began.
        var resolved = resolver.Resolve(
            request.Plan,
            new StepResolutionRequest
            {
                VersionedRoot = root,
                ArtifactPath = Path.Combine(temporary.Path, "artifact.bin"),
                AdditionPaths = AdditionsOf(request.Plan!, temporary.Path),
            });

        Assert.True(
            resolved.IsSuccess,
            $"{package} {version} planned but did not resolve: " +
            string.Join(", ", resolved.Problems.Select(problem => $"{problem.Code} {problem.Detail}")));

        // And the two lists agree, which is what lets the pipeline confirm that the work it
        // is about to run is the work the user approved. One rule in one place produces
        // both sets of labels; this is the assertion that keeps it that way.
        Assert.Equal(
            request.Plan.Steps.Select(step => step.Label),
            resolved.Value!.Select(step => step.Label));
    }

    // ---- what a rendered path must not be able to become ----

    /// <summary>
    /// Every value a shipped operation writes into a configuration file survives being read
    /// back by the program that file belongs to.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>This closes a defect that made nginx unusable for every user, and that a green
    /// suite of 1236 tests had no opinion about.</b> The versioned root is a Windows path,
    /// so it contains backslashes; a configuration language reads a backslash inside a
    /// quoted string as the start of an escape. nginx turned the <c>\n</c> in its own
    /// <c>…\packages\nginx\…</c> into a line break and refused to start — on every machine,
    /// for every installation, because the Package identifier is what put the <c>\n</c>
    /// there.
    /// </para>
    /// <para>
    /// Nothing before this could see it. Planning and resolution produce strings and never
    /// render; the render test above proves which <em>names</em> resolve and says nothing
    /// about what they resolve <em>to</em>; and no test ran an installed program against
    /// what was written for it. The defect was reachable only by installing nginx and
    /// asking nginx.
    /// </para>
    /// <para>
    /// Asserted twice over, because either half alone would pass while the file stayed
    /// broken: the resolved value carries no backslash, and the value the production
    /// renderer actually wrote is still there, character for character, in the output.
    /// </para>
    /// </remarks>
    [Theory]
    [MemberData(nameof(EveryShippedVersion))]
    public void A_path_a_shipped_operation_renders_survives_the_language_of_the_file_it_lands_in(
        string package,
        string version)
    {
        using var temporary = new TemporaryDirectory();

        var (planner, resolver, _) = Shipped();
        var root = Path.Combine(temporary.Path, "packages", package, version);

        // Spelled the way Windows spells it, which is how it arrives from a folder picker.
        // Supplying forward slashes here would agree with the rule by accident, and the
        // test would go on passing after the rule was removed.
        var supplied = new Dictionary<string, string>(Supplied, StringComparer.Ordinal)
        {
            ["documentRoot"] = Path.Combine(temporary.Path, "projects", "example", "public"),
        };

        var planned = planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = Id(package),
            Version = version,
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
            SuppliedValues = supplied,
            DataDirectory = Path.Combine(temporary.Path, "data", package),
        });

        Assert.True(
            planned.IsSuccess,
            $"{package} {version} could not be planned: " +
            string.Join(", ", planned.Problems.Select(problem => $"{problem.Code} {problem.Detail}")));

        var resolved = resolver.Resolve(
            planned.Value!.Plan,
            new StepResolutionRequest
            {
                VersionedRoot = root,
                ArtifactPath = Path.Combine(temporary.Path, "artifact.bin"),
                AdditionPaths = AdditionsOf(planned.Value!.Plan, temporary.Path),
            });

        Assert.True(
            resolved.IsSuccess,
            $"{package} {version} planned but did not resolve: " +
            string.Join(", ", resolved.Problems.Select(problem => $"{problem.Code} {problem.Detail}")));

        var templates = Path.Combine(ContentDirectory, "Templates");

        foreach (var step in resolved.Value!.Where(candidate =>
                     string.Equals(candidate.Kind, StepResolver.Kinds.RenderTemplate, StringComparison.Ordinal)))
        {
            var values = step.Parameters
                .Where(entry => entry.Key.StartsWith(StepResolver.Parameters.ValuePrefix, StringComparison.Ordinal))
                .ToDictionary(
                    entry => entry.Key[StepResolver.Parameters.ValuePrefix.Length..],
                    entry => entry.Value,
                    StringComparer.Ordinal);

            foreach (var (name, value) in values)
            {
                Assert.False(
                    value.Contains('\\', StringComparison.Ordinal),
                    $"{package} {version}: '{name}' reaches {step.Parameters[StepResolver.Parameters.Template]} " +
                    $"as '{value}', and the backslash in it is an escape character to the program that reads " +
                    "that file.");
            }

            var template = File.ReadAllText(
                Path.Combine(templates, step.Parameters[StepResolver.Parameters.Template]));

            Assert.True(
                TemplateRenderer.TryRender(template, values, out var rendered, out var unresolved),
                $"{package} {version}: {step.Parameters[StepResolver.Parameters.Template]} left " +
                $"{string.Join(", ", unresolved)} unresolved.");

            foreach (var (name, value) in values)
            {
                Assert.True(
                    rendered.Contains(value, StringComparison.Ordinal),
                    $"{package} {version}: '{name}' was substituted as '{value}' but that text is not in " +
                    $"the rendered {step.Parameters[StepResolver.Parameters.Template]}.");
            }
        }
    }

    /// <summary>
    /// Only what is written into a configuration file is respelled; what the operating
    /// system is handed keeps the platform's own separator.
    /// </summary>
    /// <remarks>
    /// The other side of the rule above, and the reason it is confined rather than applied
    /// everywhere. An archive path, an installer, an executable and the file a template is
    /// written to are arguments to Windows, not text in somebody else's language, and a
    /// resolver that respelled those too would be making a decision about paths in general
    /// on the strength of one configuration file's syntax.
    /// </remarks>
    [Theory]
    [MemberData(nameof(EveryShippedVersion))]
    public void A_path_handed_to_the_operating_system_keeps_the_separator_the_platform_uses(
        string package,
        string version)
    {
        using var temporary = new TemporaryDirectory();

        var (planner, resolver, _) = Shipped();
        var root = Path.Combine(temporary.Path, "packages", package, version);

        var planned = planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = Id(package),
            Version = version,
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
            SuppliedValues = Supplied,
            DataDirectory = Path.Combine(temporary.Path, "data", package),
        });

        Assert.True(planned.IsSuccess);

        var resolved = resolver.Resolve(
            planned.Value!.Plan,
            new StepResolutionRequest
            {
                VersionedRoot = root,
                ArtifactPath = Path.Combine(temporary.Path, "artifact.bin"),
                AdditionPaths = AdditionsOf(planned.Value!.Plan, temporary.Path),
            });

        Assert.True(resolved.IsSuccess);

        string[] handedToWindows =
        [
            StepResolver.Parameters.Root,
            StepResolver.Parameters.Archive,
            StepResolver.Parameters.Artifact,
            StepResolver.Parameters.Installer,
            StepResolver.Parameters.Executable,
        ];

        foreach (var step in resolved.Value!)
        {
            foreach (var name in handedToWindows)
            {
                if (!step.Parameters.TryGetValue(name, out var value))
                {
                    continue;
                }

                Assert.True(
                    value.Contains(Path.DirectorySeparatorChar, StringComparison.Ordinal),
                    $"{package} {version}: '{name}' of {step.Label} is '{value}', which no longer carries " +
                    "the separator this platform uses.");
            }
        }
    }

    [Theory]
    [MemberData(nameof(EveryShippedVersion))]
    public async Task A_planned_install_is_refused_or_verifiable_exactly_as_the_shipped_index_says(
        string package,
        string version)
    {
        // ---------------------------------------------------------------------------
        // This test used to assert one outcome for the entire catalog: every shipped
        // version refuses, because every location was a bare file name and every index
        // entry was a placeholder. That is no longer true of the whole catalog, and
        // asserting it now would be asserting a defect. Some versions carry an absolute
        // vendor location and a digest read from the vendor's own published checksum, so
        // they verify; the rest still refuse, correctly.
        //
        // So the claim is split, and the *index* decides which half applies rather than
        // this test. A test that hard-coded which Packages refuse would have to be edited
        // every time an entry is published — and would then silently stop checking the
        // ones it was edited around.
        // ---------------------------------------------------------------------------
        using var temporary = new TemporaryDirectory();

        var (planner, _, catalog) = Shipped();

        var request = planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = Id(package),
            Version = version,
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
            SuppliedValues = Supplied,
            DataDirectory = Path.Combine(temporary.Path, "data", package),
        }).Value!;

        // True of both halves: the location and the reference are the declaration's own,
        // carried through unrewritten. A planner that rewrote either would be choosing
        // where artifacts come from, in the layer furthest from the repository definitions
        // (CR-6) — and asserting the equality says that far more precisely than asserting
        // the absence of a scheme, which was only ever a proxy for it.
        var declared = catalog.Declarations
            .Single(candidate => candidate.Id.Value == package)
            .Versions.Single(candidate => candidate.Version == version);

        Assert.Equal(declared.Source, request.Location);
        Assert.Equal(declared.Reference, request.IntegrityReference);

        var index = new ShippedIntegrityIndex(
            new ShippedContentPaths(temporary),
            NullLogger<ShippedIntegrityIndex>.Instance);

        var lookup = await index.LookupAsync(request.IntegrityReference);

        if (!lookup.IsSuccess)
        {
            // Nothing has published a digest for this artifact, so retrieval refuses before
            // a byte is transferred. The trust chain doing its job rather than a gap: §12.6
            // makes the hash's origin the application's own content, and it must name the
            // entry as a placeholder rather than report it simply absent — "missing" would
            // mean a version was added to a declaration and never added to the index.
            Assert.Contains(
                lookup.Problems,
                problem => problem.Code == ProblemCodes.RepositoryIntegrityEntryPlaceholder);

            return;
        }

        // A digest is published, so this version can actually be retrieved and verified —
        // which makes the location's shape load-bearing for the first time. An entry
        // published against a bare file name would be a version that passes verification
        // for a file no retrieval can reach: the one combination that looks finished and
        // is not. HTTPS specifically, because §12.5 rule 1 refuses an http location rather
        // than upgrading it.
        Assert.StartsWith("https://", request.Location, StringComparison.Ordinal);
        Assert.Contains(lookup.Value!.Algorithm, new[] { "sha256", "sha512" });
        Assert.Equal(lookup.Value.Algorithm == "sha512" ? 128 : 64, lookup.Value.Hash!.Length);
    }

    // ---- what resolution refuses, and says ----

    [Theory]
    [MemberData(nameof(EveryShippedVersion))]
    public void A_plan_cannot_resolve_without_the_artifact_and_says_so(string package, string version)
    {
        // The ordering constraint, stated as a refusal. Every shipped install acts on the
        // retrieved artifact, so resolving before retrieval must fail — and fail by name.
        // A resolver that skipped the steps it could not build would install a Package
        // while omitting the step that put its files there, and report success.
        using var temporary = new TemporaryDirectory();

        var (planner, resolver, _) = Shipped();

        var request = planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = Id(package),
            Version = version,
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
            SuppliedValues = Supplied,
            DataDirectory = Path.Combine(temporary.Path, "data", package),
        }).Value!;

        var resolved = resolver.Resolve(
            request.Plan,
            new StepResolutionRequest
            {
                VersionedRoot = Path.Combine(temporary.Path, "packages", package, version),
                ArtifactPath = null,
            });

        Assert.False(resolved.IsSuccess);
        Assert.Contains(resolved.Problems, problem => problem.Code == ProblemCodes.StepArtifactMissing);
    }

    [Fact]
    public void A_plan_whose_declaration_has_changed_underneath_it_is_refused()
    {
        // The plan the user approved and the steps that would now run must come from one
        // revision. Re-planning silently would run work nobody was shown; refusing costs
        // only the question being asked again, because nothing has been changed yet.
        using var temporary = new TemporaryDirectory();

        var (planner, resolver, catalog) = Shipped();
        var declaration = catalog.Declarations.First();
        var version = declaration.Versions[0].Version;

        var request = planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = declaration.Id,
            Version = version,
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
            SuppliedValues = Supplied,
            DataDirectory = Path.Combine(temporary.Path, "data"),
        }).Value!;

        var stale = resolver.Resolve(
            request.Plan with { DeclarationRevision = request.Plan.DeclarationRevision + "-stale" },
            new StepResolutionRequest
            {
                VersionedRoot = Path.Combine(temporary.Path, "packages"),
                ArtifactPath = Path.Combine(temporary.Path, "artifact.bin"),
                AdditionPaths = AdditionsOf(request.Plan!, temporary.Path),
            });

        Assert.False(stale.IsSuccess);
        Assert.Contains(stale.Problems, problem => problem.Code == ProblemCodes.PlanDeclarationChanged);
    }

    // ---- what planning refuses, and says ----

    [Fact]
    public void A_version_the_catalog_does_not_declare_is_reported_rather_than_guessed()
    {
        // A user naming a version names it deliberately — to match a project, a client, or
        // a bug they are chasing. Installing the nearest declared one instead would put a
        // tool on the machine that nobody chose, while the application reported success.
        using var temporary = new TemporaryDirectory();

        var (planner, _, catalog) = Shipped();
        var declaration = catalog.Declarations.First();

        var planned = planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = declaration.Id,
            Version = "0.0.0-not-declared",
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
        });

        Assert.False(planned.IsSuccess);
        Assert.Null(planned.Value);
        Assert.Contains(planned.Problems, problem => problem.Code == ProblemCodes.PlanVersionNotDeclared);
    }

    [Fact]
    public void A_package_the_catalog_does_not_hold_is_reported()
    {
        using var temporary = new TemporaryDirectory();

        var planned = Shipped().Planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = Id("absent"),
            Version = "1.0.0",
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
        });

        Assert.False(planned.IsSuccess);
        Assert.Contains(planned.Problems, problem => problem.Code == ProblemCodes.PackageNotInCatalog);
    }

    // ---- discovery (T-208, CR-17) ----

    /// <summary>Every Package the catalog ships, by id.</summary>
    public static TheoryData<string> EveryShippedPackage
    {
        get
        {
            var data = new TheoryData<string>();

            foreach (var declaration in Shipped().Catalog.Declarations)
            {
                data.Add(declaration.Id.Value);
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(EveryShippedPackage))]
    public void A_shipped_declaration_plans_a_discovery_request(string package)
    {
        // Before this member existed, IPackageOperations.DiscoverAsync had the same
        // uncallable contract PlanInstall used to: DiscoveryRequest.Plan and .VersionProbe
        // are stated by a declaration, and only this layer may read one (Rule 3). Every
        // shipped Package must actually project into one, or discovery for it could never
        // run at all.
        var planned = Shipped().Planner.PlanDiscovery(Id(package));

        Assert.True(planned.IsSuccess);
        Assert.Equal(package, planned.Value!.PackageId.Value);
    }

    [Fact]
    public void Nodes_declared_sources_project_into_the_plan_exactly()
    {
        // A concrete shape, not just "it succeeded" — node declares one wellKnown location,
        // one search path entry and a version probe, and this is the one place a wrong
        // field name or a swapped folder/relative pair would be caught.
        var planned = Shipped().Planner.PlanDiscovery(Id("node"));

        Assert.True(planned.IsSuccess);
        var request = planned.Value!;

        var location = Assert.Single(request.Plan.WellKnown);
        Assert.Equal("LocalApplicationData", location.Folder);
        Assert.Equal("Programs/nodejs/node.exe", location.Relative);

        Assert.Equal(["node.exe"], request.Plan.SearchPath);
        Assert.Empty(request.Plan.CurrentUserRegistry);

        Assert.NotNull(request.VersionProbe);
        Assert.Equal("node.exe", request.VersionProbe!.Executable);
        Assert.Equal("-v", request.VersionProbe.Argument);
        Assert.Equal(@"v(\d+\.\d+\.\d+)", request.VersionProbe.Pattern);
    }

    [Fact]
    public void A_discovery_plan_for_a_package_the_catalog_does_not_hold_is_reported()
    {
        var planned = Shipped().Planner.PlanDiscovery(Id("absent"));

        Assert.False(planned.IsSuccess);
        Assert.Null(planned.Value);
        Assert.Contains(planned.Problems, problem => problem.Code == ProblemCodes.PackageNotInCatalog);
    }

    [Fact]
    public void An_operation_a_package_does_not_declare_is_reported_rather_than_run_empty()
    {
        // `17` §3.4 makes an unsupported operation absent rather than empty, and the
        // difference reaches the user: an empty step list runs nothing and reports success,
        // which they read as "it was repaired". Only a Package that installs itself with a
        // vendor installer declares a removal, so the rest have no repair-shaped hole to
        // find — this drives the one operation a declaration is allowed to omit.
        using var temporary = new TemporaryDirectory();

        var (planner, _, catalog) = Shipped();

        var without = catalog.Declarations
            .FirstOrDefault(declaration => !declaration.Operations.ContainsKey(OperationName.Remove));

        Assert.NotNull(without);

        // Removal is planned with no steps rather than refused: the deletion is derived
        // from the installation record and no step kind deletes anything (`17` §3.5).
        // Refusing here would refuse the removal of every Package that ships as an archive.
        var removal = planner.PlanRemoval(new RemovalPlanRequest
        {
            InstallationRecord = Record(without.Id, without.Versions[0].Version, temporary),
        });

        Assert.True(removal.IsSuccess);
        Assert.Empty(removal.Value!.Steps);
    }

    // ---- operations against an installation that already exists ----

    [Theory]
    [InlineData("mysql")]
    [InlineData("mariadb")]
    [InlineData("postgresql")]
    public void A_database_is_created_only_where_there_is_none(string package)
    {
        // A removal keeps the data, and creating a database over it is refused by its own program.
        var step = Assert.Single(
            Shipped().Catalog.Find(Id(package)).Value!.Operations["install"].OfType<InvokeStep>());

        Assert.StartsWith("{dataDir}/", step.Unless, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("nginx")]
    [InlineData("apache")]
    [InlineData("php")]
    [InlineData("mysql")]
    [InlineData("mariadb")]
    [InlineData("postgresql")]
    public void Applying_settings_writes_them_and_needs_nothing_downloaded(string package)
    {
        using var temporary = new TemporaryDirectory();
        var (planner, resolver, catalog) = Shipped();

        // A version no longer offered by anyone can still be given another port.
        var record = Record(Id(package), "0.0.1", temporary);

        var request = planner.PlanRepair(new RepairPlanRequest
        {
            InstallationRecord = record,
            SuppliedValues = Supplied,
            SettingsOnly = true,
        }).Value;

        Assert.NotNull(request);
        Assert.Null(request.Artifact);

        var resolved = resolver.Resolve(
            request.Plan!, new StepResolutionRequest { VersionedRoot = record.InstallRoot, ArtifactPath = null });

        Assert.True(resolved.IsSuccess);
        Assert.Equal(request.Plan!.Steps.Select(step => step.Label), resolved.Value!.Select(step => step.Label));
        Assert.Contains(resolved.Value!, step => step.Kind == "renderTemplate");
        Assert.Contains(resolved.Value!, step => step.Kind == "defineService");
        Assert.DoesNotContain(resolved.Value!, step => step.Kind is "extractArchive" or "runInstaller" or "placeArtifact" or "invoke");
        Assert.NotEmpty(planner.SettingsFiles(record));
    }

    [Fact]
    public void A_repair_that_needs_an_artifact_plans_a_retrieval_of_the_installed_version()
    {
        // ---------------------------------------------------------------------------
        // CR-28 changed this test. It previously asserted the opposite — that a repair
        // whose declaration re-extracts the archive is REFUSED with StepArtifactMissing,
        // before approval and before a restore point — and it was right to, while the
        // question was open: a repair that silently downloaded would have been an
        // operation the user consented to under a different description.
        //
        // The question is now answered. A repair retrieves its artifact, by the same path
        // an installation uses, under one approval that names the retrieval among its
        // effects. So the refusal this test used to prove is gone, and what it proves
        // instead is the plan that replaced it. The test is rewritten rather than deleted
        // because a deleted test leaves no trace that a decision was made.
        // ---------------------------------------------------------------------------
        using var temporary = new TemporaryDirectory();

        var (planner, _, catalog) = Shipped();

        var extracting = catalog.Declarations.FirstOrDefault(declaration =>
            declaration.Operations.TryGetValue(OperationName.Repair, out var steps) &&
            steps.OfType<ExtractArchiveStep>().Any());

        Assert.NotNull(extracting);

        var record = Record(extracting.Id, extracting.Versions[0].Version, temporary);

        var planned = planner.PlanRepair(new RepairPlanRequest
        {
            InstallationRecord = record,
            SuppliedValues = Supplied,
        });

        Assert.True(
            planned.IsSuccess,
            $"{extracting.Id.Value} could not be planned for repair: " +
            string.Join(", ", planned.Problems.Select(problem => $"{problem.Code} {problem.Detail}")));

        var request = planned.Value!;

        // The work travels as a plan, not as steps: they cannot be resolved until the
        // artifact exists, and the artifact is retrieved after the user approves.
        var plan = request.Plan;

        Assert.NotNull(plan);
        Assert.Empty(request.Steps);
        Assert.NotEmpty(plan.Steps);

        // And the artifact is the one for the version on the record. Naming the newest
        // declared version instead would extract other content into the installed root —
        // an update carried out under the name of a repair (§10.4, CR-14).
        var artifact = request.Artifact;

        Assert.NotNull(artifact);

        var declared = extracting.Versions.Single(version => version.Version == record.Version);

        Assert.Equal(declared.Source, artifact.Location);
        Assert.Equal(declared.Reference, artifact.IntegrityReference);
    }

    [Theory]
    [MemberData(nameof(EveryShippedVersion))]
    public void A_shipped_repair_plans_into_a_request_whose_steps_resolve(string package, string version)
    {
        // The other thing that was impossible, for every shipped Package rather than one.
        // All three declare a repair that acts on the artifact — php and mariadb through
        // extractArchive, git through runInstaller — so before CR-28 none of them could be
        // repaired at all. This walks the real path: plan first, with no artifact; resolve
        // afterwards, with one, against the root the installation record names.
        using var temporary = new TemporaryDirectory();

        var (planner, resolver, _) = Shipped();
        var record = Record(Id(package), version, temporary);

        var planned = planner.PlanRepair(new RepairPlanRequest
        {
            InstallationRecord = record,
            SuppliedValues = Supplied,
        });

        Assert.True(
            planned.IsSuccess,
            $"{package} {version} could not be planned for repair: " +
            string.Join(", ", planned.Problems.Select(problem => $"{problem.Code} {problem.Detail}")));

        var request = planned.Value!;

        var resolved = resolver.Resolve(
            request.Plan!,
            new StepResolutionRequest
            {
                VersionedRoot = record.InstallRoot,
                ArtifactPath = Path.Combine(temporary.Path, "artifact.bin"),
                AdditionPaths = AdditionsOf(request.Plan!, temporary.Path),
            });

        Assert.True(
            resolved.IsSuccess,
            $"{package} {version} planned but did not resolve: " +
            string.Join(", ", resolved.Problems.Select(problem => $"{problem.Code} {problem.Detail}")));

        // The two lists agree, which is what lets the pipeline confirm that the work it is
        // about to run is the work the user approved.
        Assert.Equal(
            request.Plan!.Steps.Select(step => step.Label),
            resolved.Value!.Select(step => step.Label));
    }

    [Theory]
    [InlineData("19.0", "19")]
    [InlineData("18.7", "18")]
    public void Each_major_version_of_the_database_keeps_its_files_apart(string version, string folder)
    {
        // One data directory spans the versions of a Package, so that an update keeps the data.
        // This one's major versions cannot read each other's files.
        using var temporary = new TemporaryDirectory();

        var (planner, _, catalog) = Shipped();
        var record = Record(Id("postgresql"), version, temporary);

        var install = planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = record.PackageId,
            Version = version,
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
            SuppliedValues = Supplied,
            DataDirectory = record.DataDirectory,
        }).Value!;

        Assert.Equal(folder, install.Plan!.Values["line"]);

        var provider = new PackageCatalogProvider();
        provider.Set(catalog);

        var service = new DeclaredServiceSource(provider, TestAppPaths.At(@"C:\DevServer")).Service(record, Supplied)!;

        Assert.Contains(service.Arguments, argument =>
            argument.Replace('\\', '/').EndsWith($"/data/postgresql/{folder}", StringComparison.Ordinal));
    }

    [Theory]
    [MemberData(nameof(EveryShippedVersion))]
    public void An_update_goes_where_the_installation_did(string package, string version)
    {
        // Composer was updated into the packages folder: reported as updated, while the shell
        // went on running the version on the search path.
        using var temporary = new TemporaryDirectory();

        var (planner, _, catalog) = Shipped();
        var shared = Path.Combine(temporary.Path, "programs");

        var update = planner.PlanUpdate(new UpdatePlanRequest
        {
            Current = Record(Id(package), version, temporary),
            TargetVersion = version,
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
            SharedProgramsRoot = shared,
            SuppliedValues = Supplied,
        }).Value!;

        Assert.Equal(catalog.Find(Id(package)).Value!.Placement, update.Target.Placement);
        Assert.Equal(shared, update.Target.SharedProgramsRoot);
    }

    [Theory]
    [MemberData(nameof(EveryShippedVersion))]
    public void The_alternative_addresses_reach_every_request_that_retrieves(string package, string version)
    {
        using var temporary = new TemporaryDirectory();

        var (planner, _, catalog) = Shipped();
        var record = Record(Id(package), version, temporary);
        var packages = Path.Combine(temporary.Path, "packages");

        var declared = catalog.Declarations
            .Single(candidate => candidate.Id.Value == package)
            .Versions.Single(candidate => candidate.Version == version);

        var install = planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = record.PackageId,
            Version = version,
            PackagesRoot = packages,
            SuppliedValues = Supplied,
            DataDirectory = record.DataDirectory,
        }).Value!;

        var update = planner.PlanUpdate(new UpdatePlanRequest
        {
            Current = record,
            TargetVersion = version,
            PackagesRoot = packages,
            SuppliedValues = Supplied,
        }).Value!;

        var repair = planner.PlanRepair(new RepairPlanRequest
        {
            InstallationRecord = record,
            SuppliedValues = Supplied,
        }).Value!;

        Assert.Equal(declared.Alternatives, install.AlternativeLocations);
        Assert.Equal(declared.Alternatives, update.Target.AlternativeLocations);

        // A repair that extracts nothing retrieves nothing and names no artifact.
        if (repair.Artifact is { } artifact)
        {
            Assert.Equal(declared.Alternatives, artifact.AlternativeLocations);
        }
    }

    [Theory]
    [MemberData(nameof(EveryShippedVersion))]
    public async Task A_planned_repair_is_refused_or_verifiable_exactly_as_the_shipped_index_says(
        string package,
        string version)
    {
        // CR-28's first recorded consequence: a repair reaches the same trust chain an
        // installation does, at the same point, rather than being refused at planning time
        // for a reason the user could not act on. What that chain then answers is per
        // artifact, not per catalog — see the install case above for why this test no
        // longer asserts one outcome for everything.
        using var temporary = new TemporaryDirectory();

        var (planner, _, catalog) = Shipped();

        var request = planner.PlanRepair(new RepairPlanRequest
        {
            InstallationRecord = Record(Id(package), version, temporary),
            SuppliedValues = Supplied,
        }).Value!;

        var artifact = request.Artifact;

        Assert.NotNull(artifact);

        // The location is the declaration's own for the version on the record, carried
        // through unrewritten (CR-6). Asserting it against the *record's* version is what
        // keeps a repair from quietly fetching the newest declared one — an update carried
        // out under the name of a repair (§10.4, CR-14).
        var declared = catalog.Declarations
            .Single(candidate => candidate.Id.Value == package)
            .Versions.Single(candidate => candidate.Version == version);

        Assert.Equal(declared.Source, artifact.Location);
        Assert.Equal(declared.Reference, artifact.IntegrityReference);

        var index = new ShippedIntegrityIndex(
            new ShippedContentPaths(temporary),
            NullLogger<ShippedIntegrityIndex>.Instance);

        var lookup = await index.LookupAsync(artifact.IntegrityReference);

        if (!lookup.IsSuccess)
        {
            Assert.Contains(
                lookup.Problems,
                problem => problem.Code == ProblemCodes.RepositoryIntegrityEntryPlaceholder);

            return;
        }

        Assert.StartsWith("https://", artifact.Location, StringComparison.Ordinal);
        Assert.Contains(lookup.Value!.Algorithm, new[] { "sha256", "sha512" });
        Assert.Equal(lookup.Value.Algorithm == "sha512" ? 128 : 64, lookup.Value.Hash!.Length);
    }

    [Fact]
    public void A_repair_whose_declared_steps_need_no_artifact_is_planned_without_one()
    {
        // "A repair retrieves" is not "every repair downloads", and the difference is a
        // decision rather than an accident. A declaration whose repair only recreates a
        // directory needs no archive; fetching one would spend a user's bandwidth on work
        // no declared step consumes, and put a network failure in the path of a repair that
        // never needed the network.
        //
        // Driven from a declaration written here because no shipped Package has this shape
        // — all three act on their artifact — and a property that holds only for content
        // that does not exist yet is a property nothing checks.
        using var temporary = new TemporaryDirectory();

        var planner = CatalogOf(SelfContainedRepair);

        var planned = planner.PlanRepair(new RepairPlanRequest
        {
            InstallationRecord = Record(Id("sample"), "1.0.0", temporary),
        });

        Assert.True(planned.IsSuccess);
        Assert.NotNull(planned.Value!.Plan);
        Assert.Null(planned.Value.Artifact);
    }

    [Fact]
    public void A_repair_of_a_version_the_catalog_no_longer_declares_is_refused_and_says_so()
    {
        // CR-28's second recorded consequence. The record decides which version is being
        // repaired, and a catalog that has moved on cannot supply that version's artifact.
        // Repairing from the nearest declared one instead would extract different content
        // into the installed root — an update performed under the name of a repair, with
        // none of an update's approval, versioned root or record (§10.4, CR-14).
        using var temporary = new TemporaryDirectory();

        var planner = CatalogOf(ArchiveRepair);

        var planned = planner.PlanRepair(new RepairPlanRequest
        {
            // Installed at a version the declaration below does not carry.
            InstallationRecord = Record(Id("sample"), "0.9.0", temporary),
        });

        Assert.False(planned.IsSuccess);
        Assert.Null(planned.Value);
        Assert.Contains(
            planned.Problems,
            problem => problem.Code == ProblemCodes.PlanInstalledVersionNotDeclared);
    }

    [Fact]
    public void A_removal_a_package_declares_resolves_against_the_root_the_record_names()
    {
        // The record says what this installation actually created (`14` §10.4). Re-deriving
        // the root would point a vendor uninstaller at a path the installation might never
        // have used, if the derivation has changed since.
        using var temporary = new TemporaryDirectory();

        var (planner, _, catalog) = Shipped();

        var declaring = catalog.Declarations
            .FirstOrDefault(declaration => declaration.Operations.ContainsKey(OperationName.Remove));

        Assert.NotNull(declaring);

        var record = Record(declaring.Id, declaring.Versions[0].Version, temporary);

        var planned = planner.PlanRemoval(new RemovalPlanRequest
        {
            InstallationRecord = record,
            SuppliedValues = Supplied,
        });

        Assert.True(planned.IsSuccess);
        Assert.NotEmpty(planned.Value!.Steps);

        Assert.All(
            planned.Value.Steps,
            step => Assert.StartsWith(record.InstallRoot, step.Parameters["root"], StringComparison.Ordinal));
    }

    // ---- what the request carries ----

    [Fact]
    public void The_data_directory_is_recorded_as_external_only_when_the_operation_uses_it()
    {
        // CR-14 rule 2: it sits outside the versioned root so removal cannot take the
        // user's data with it, and it is recorded so removal *reports* it rather than
        // deleting it. Recording one for a Package that never mentions it would have a
        // removal announce that it kept a directory nothing ever created.
        using var temporary = new TemporaryDirectory();

        var (planner, _, catalog) = Shipped();
        var dataDirectory = Path.Combine(temporary.Path, "data");

        foreach (var declaration in catalog.Declarations)
        {
            var request = planner.PlanInstall(new InstallPlanRequest
            {
                PackageId = declaration.Id,
                Version = declaration.Versions[0].Version,
                PackagesRoot = Path.Combine(temporary.Path, "packages"),
                SuppliedValues = Supplied,
                DataDirectory = dataDirectory,
            }).Value!;

            var mentions = declaration.Operations[OperationName.Install]
                .Any(step => step is EnsureDirectoryStep { Path: var path } && path.Contains("{dataDir}", StringComparison.Ordinal));

            Assert.Equal(mentions ? [dataDirectory] : (IReadOnlyList<string>)[], request.ExternalPaths);
        }
    }

    [Fact]
    public void The_configuration_seeded_is_only_what_the_declaration_actually_substitutes()
    {
        // The filter CR-25 rests on. An update decides what to carry forward by comparing
        // the user's stored values against the keys the new version declares — so a key
        // list carrying settings no declaration substitutes would carry dead values
        // forward for ever, and one carrying the version number would carry the wrong one.
        using var temporary = new TemporaryDirectory();

        var (planner, _, catalog) = Shipped();

        var declaration = catalog.Declarations.First(candidate =>
            candidate.Operations[OperationName.Install].OfType<RenderTemplateStep>()
                .Any(step => step.Values.Values.Any(value => value.Contains("{port}", StringComparison.Ordinal))));

        var request = planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = declaration.Id,
            Version = declaration.Versions[0].Version,
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
            // Everything the catalog can ask for, plus one name nothing declares. The
            // over-supply is the point: the claim is that planning keeps what is
            // substituted and drops what is not, and a request that supplied only the
            // keys it expected back would be asserting the filter against itself.
            SuppliedValues = new Dictionary<string, string>(Supplied, StringComparer.Ordinal)
            {
                ["neverDeclared"] = "ignored",
            },
            DataDirectory = Path.Combine(temporary.Path, "data"),
        }).Value!;

        Assert.Equal("3307", request.ConfigurationDefaults["port"]);
        Assert.DoesNotContain("neverDeclared", request.ConfigurationDefaults.Keys);

        // And nothing the operation supplies about itself leaks into what the user is
        // considered to have configured.
        Assert.DoesNotContain("version", request.ConfigurationDefaults.Keys);
        Assert.DoesNotContain("dataDir", request.ConfigurationDefaults.Keys);
    }

    // ---- where installed packages live ----

    [Fact]
    public void Installed_packages_live_under_local_user_data_and_nowhere_else()
    {
        // `11` protects application data from unintended modification and the installation
        // directory is not writable for a standard user, so a packages root beside the
        // executable would make every install fail — or force the elevation CR-13 exists to
        // avoid. Local rather than roaming, because an installed runtime is machine-specific
        // and large.
        using var temporary = new TemporaryDirectory();

        var paths = new TestAppPaths(temporary);

        Assert.NotEqual(paths.DefaultDownloadDirectory, paths.PackagesDirectory);
        Assert.NotEqual(paths.InstallationContentDirectory, paths.PackagesDirectory);

        // Established at startup rather than at first install, so a machine on which it
        // cannot be written says so once, fatally, instead of half-way through an
        // installation the user approved.
        Assert.True(paths.EnsureDirectories().IsSuccess);
        Assert.True(Directory.Exists(paths.PackagesDirectory));
    }

    // ---- what an operation needs before it can be planned at all ---- CR-29b

    [Theory]
    [MemberData(nameof(EveryShippedVersion))]
    public void What_a_shipped_install_reports_needing_is_enough_to_plan_it(string package, string version)
    {
        // ---------------------------------------------------------------------------
        // CR-29(b)'s whole claim, stated as a property rather than as three assertions
        // about three tools: ask what the operation needs, answer with exactly that, and
        // the plan must compose. Nothing here supplies a port because it knows one is
        // wanted — the values come from the planner's own answer, so a declaration that
        // grows a substitution nobody reports fails here instead of failing on a user's
        // machine after they approved it.
        // ---------------------------------------------------------------------------
        using var temporary = new TemporaryDirectory();

        var (planner, _, _) = Shipped();
        var id = Id(package);

        var required = planner.RequiredValues(id, PackageOperation.Install);

        Assert.True(
            required.IsSuccess,
            $"{package} could not report what its installation needs: " +
            string.Join(", ", required.Problems.Select(problem => $"{problem.Code} {problem.Detail}")));

        var values = required.Value!;

        // Whatever the declaration suggests, and a value of the test's own for anything it
        // does not. A shipped Package that reports a value with no suggestion is not a
        // failure — it is a value the screen must collect — so the test plays the part of
        // the user rather than asserting that no such value exists.
        var supplied = values.Values.ToDictionary(
            value => value.Name,
            value => value.DefaultValue ?? "1",
            StringComparer.Ordinal);

        var planned = planner.PlanInstall(new InstallPlanRequest
        {
            PackageId = id,
            Version = version,
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
            SuppliedValues = supplied,

            // Supplied exactly when the report says the operation writes outside its own
            // root. Passing one unconditionally would prove nothing about the flag, which
            // is the half of the answer a caller cannot guess.
            DataDirectory = values.RequiresDataDirectory
                ? Path.Combine(temporary.Path, "data", package)
                : null,
        });

        Assert.True(
            planned.IsSuccess,
            $"{package} {version} reported what it needs and then refused it: " +
            string.Join(", ", planned.Problems.Select(problem => $"{problem.Code} {problem.Detail}")));
    }

    [Fact]
    public void A_value_the_declaration_substitutes_and_nobody_supplied_is_refused_before_approval()
    {
        // The condition CR-29(b) exists to move. It used to surface at resolution — after
        // the plan, after the approval, after the restore point — so the user had consented
        // to an operation this application could already tell would not work. Refused here
        // means nothing was asked and nothing was touched.
        using var temporary = new TemporaryDirectory();

        var planned = CatalogOf(NeedsAValue).PlanInstall(new InstallPlanRequest
        {
            PackageId = Id("sample"),
            Version = "1.0.0",
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
        });

        Assert.False(planned.IsSuccess);
        Assert.Null(planned.Value);

        var problem = Assert.Single(planned.Problems);

        Assert.Equal(ProblemCodes.PlanValueNotSupplied, problem.Code);

        // The missing name travels with the report. Without it a caller with three fields
        // would know one of them was empty and not which — and the log would say no more
        // than the screen.
        Assert.Equal("port", problem.Detail);
    }

    [Fact]
    public void A_declaration_that_suggests_a_value_is_planned_without_the_caller_stating_one()
    {
        // A suggestion is the declaration's own content, approved along with the steps it
        // belongs to. Refusing anyway would make a default unusable, and every developer
        // would type the same number the shipped file already carries.
        using var temporary = new TemporaryDirectory();

        var planned = CatalogOf(SuggestsAValue).PlanInstall(new InstallPlanRequest
        {
            PackageId = Id("sample"),
            Version = "1.0.0",
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
        });

        Assert.True(planned.IsSuccess);
        Assert.Equal("8080", planned.Value!.ConfigurationDefaults["port"]);
    }

    [Fact]
    public void A_value_the_caller_states_beats_the_one_the_declaration_suggests()
    {
        // The ordering that makes a default a suggestion rather than a policy. The other
        // way round, a developer would set a port, watch the application accept it, and
        // find the shipped number in the configuration file afterwards.
        using var temporary = new TemporaryDirectory();

        var planned = CatalogOf(SuggestsAValue).PlanInstall(new InstallPlanRequest
        {
            PackageId = Id("sample"),
            Version = "1.0.0",
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
            SuppliedValues = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "9000" },
        });

        Assert.True(planned.IsSuccess);
        Assert.Equal("9000", planned.Value!.ConfigurationDefaults["port"]);
    }

    [Fact]
    public void An_operation_that_writes_outside_its_root_is_refused_without_somewhere_to_write()
    {
        // Reported apart from the values the user states, because the remedy is not
        // theirs: the location is one this application derives (CR-29b). Defaulting it
        // inside the versioned root instead would arrange for the user's data to be deleted
        // by the next removal, correctly and irreversibly (CR-14 rule 2).
        using var temporary = new TemporaryDirectory();

        var planned = CatalogOf(HostsData).PlanInstall(new InstallPlanRequest
        {
            PackageId = Id("sample"),
            Version = "1.0.0",
            PackagesRoot = Path.Combine(temporary.Path, "packages"),
            DataDirectory = null,
        });

        Assert.False(planned.IsSuccess);
        Assert.Contains(planned.Problems, problem => problem.Code == ProblemCodes.PlanDataDirectoryNotSupplied);
    }

    [Fact]
    public void Only_the_values_a_caller_decides_are_reported_as_needing_deciding()
    {
        // The root, the version and the data directory are the operation's own. Reporting
        // them as values to supply would put a text box in front of the user for the
        // version they already chose from a list — and a value they could contradict.
        var required = CatalogOf(HostsData).RequiredValues(Id("sample"), PackageOperation.Install).Value!;

        Assert.Equal(["port"], required.Values.Select(value => value.Name));
        Assert.True(required.RequiresDataDirectory);
    }

    [Fact]
    public void A_package_that_substitutes_nothing_configurable_needs_nothing_decided()
    {
        // Empty is an answer rather than a failure, and it is the answer for most of the
        // shipped catalog. A screen reads it and shows no form at all.
        var required = CatalogOf(SelfContainedRepair).RequiredValues(Id("sample"), PackageOperation.Install).Value!;

        Assert.Empty(required.Values);
        Assert.False(required.RequiresDataDirectory);
    }

    [Fact]
    public void An_operation_the_package_does_not_declare_reports_that_rather_than_needing_nothing()
    {
        // `17` §3.4 makes an unsupported operation absent rather than empty. Answering
        // "nothing is needed" would have a caller build a form for work that is never going
        // to run, and then meet the real refusal after the user had filled it in.
        var required = CatalogOf(SelfContainedRepair).RequiredValues(Id("sample"), PackageOperation.Remove);

        Assert.False(required.IsSuccess);
        Assert.Contains(required.Problems, problem => problem.Code == ProblemCodes.PlanOperationNotDeclared);
    }

    [Fact]
    public void A_declaration_suggesting_a_value_the_operation_decides_for_itself_is_rejected()
    {
        // Shipped content offering to overrule the operation about what it is doing. The
        // value it would win against is the version actually being installed, so it is
        // refused at load rather than ignored at render — an ignored default is one the
        // author believes is in effect.
        var catalog = PackageCatalog.Load(
            new Dictionary<string, string>(StringComparer.Ordinal) { ["sample.json"] = SuggestsTheVersion });

        Assert.Contains(
            catalog.Problems,
            problem => problem.Code == ProblemCodes.DeclarationDefaultNotConfigurable);
    }

    /// <summary>
    /// A planner over one declaration written for a test, rather than over the shipped
    /// catalog.
    /// </summary>
    /// <remarks>
    /// Used only where the shipped content cannot express the shape under test. Two of
    /// CR-28's properties are in that position — a repair that needs no artifact, and a
    /// repair of a version the catalog no longer declares — and neither may be asserted
    /// against content that happens to have the right shape today, because the content is
    /// edited and the property would then quietly stop being checked.
    /// </remarks>
    private static DeclaredOperationPlanner CatalogOf(string declaration)
    {
        var catalog = PackageCatalog.Load(
            new Dictionary<string, string>(StringComparer.Ordinal) { ["sample.json"] = declaration });

        Assert.Empty(catalog.Problems);

        var provider = new PackageCatalogProvider();
        provider.Set(catalog);

        return new DeclaredOperationPlanner(provider, new DeclaredValueSource(provider));
    }

    /// <summary>A Package whose repair touches nothing the artifact carries.</summary>
    private const string SelfContainedRepair = """
        {
          "id": "sample",
          "name": "Sample",
          "type": "Runtime",
          "revision": "1",
          "versions": [
            { "version": "1.0.0", "source": "sample-1.0.0.zip", "reference": "sample/1.0.0" }
          ],
          "operations": {
            "install": [
              { "kind": "extractArchive", "strip": 0 }
            ],
            "repair": [
              { "kind": "ensureDirectory", "path": "{root}/logs" }
            ]
          }
        }
        """;

    /// <summary>A Package whose repair re-extracts its archive, declared at one version.</summary>
    private const string ArchiveRepair = """
        {
          "id": "sample",
          "name": "Sample",
          "type": "Runtime",
          "revision": "1",
          "versions": [
            { "version": "1.0.0", "source": "sample-1.0.0.zip", "reference": "sample/1.0.0" }
          ],
          "operations": {
            "install": [
              { "kind": "extractArchive", "strip": 0 }
            ],
            "repair": [
              { "kind": "extractArchive", "strip": 0 }
            ]
          }
        }
        """;

    /// <summary>A Package that substitutes a value and suggests nothing for it.</summary>
    /// <remarks>
    /// Written here rather than driven from the shipped catalog, because both shipped
    /// Packages that substitute a port now suggest one — so the refusal only exists against
    /// content that does not ship, and a property asserted against content that happens to
    /// have the right shape today is one that quietly stops being checked.
    /// </remarks>
    private const string NeedsAValue = """
        {
          "id": "sample",
          "name": "Sample",
          "type": "Runtime",
          "revision": "1",
          "versions": [
            { "version": "1.0.0", "source": "sample-1.0.0.zip", "reference": "sample/1.0.0" }
          ],
          "operations": {
            "install": [
              { "kind": "extractArchive", "strip": 0 },
              {
                "kind": "renderTemplate",
                "template": "sample.ini.template",
                "target": "{root}/sample.ini",
                "values": { "port": "{port}" }
              }
            ]
          }
        }
        """;

    /// <summary>The same Package, suggesting a value for what it substitutes.</summary>
    private const string SuggestsAValue = """
        {
          "id": "sample",
          "name": "Sample",
          "type": "Runtime",
          "revision": "1",
          "versions": [
            { "version": "1.0.0", "source": "sample-1.0.0.zip", "reference": "sample/1.0.0" }
          ],
          "defaults": { "port": "8080" },
          "operations": {
            "install": [
              { "kind": "extractArchive", "strip": 0 },
              {
                "kind": "renderTemplate",
                "template": "sample.ini.template",
                "target": "{root}/sample.ini",
                "values": { "port": "{port}" }
              }
            ]
          }
        }
        """;

    /// <summary>A Package that writes outside its own root, and needs to be told where.</summary>
    private const string HostsData = """
        {
          "id": "sample",
          "name": "Sample",
          "type": "DatabaseServer",
          "revision": "1",
          "versions": [
            { "version": "1.0.0", "source": "sample-1.0.0.zip", "reference": "sample/1.0.0" }
          ],
          "defaults": { "port": "8080" },
          "operations": {
            "install": [
              { "kind": "extractArchive", "strip": 0 },
              { "kind": "ensureDirectory", "path": "{dataDir}" },
              {
                "kind": "renderTemplate",
                "template": "sample.ini.template",
                "target": "{root}/sample.ini",
                "values": { "port": "{port}", "dataDir": "{dataDir}" }
              }
            ]
          }
        }
        """;

    /// <summary>A Package suggesting a value the operation supplies about itself.</summary>
    private const string SuggestsTheVersion = """
        {
          "id": "sample",
          "name": "Sample",
          "type": "Runtime",
          "revision": "1",
          "versions": [
            { "version": "1.0.0", "source": "sample-1.0.0.zip", "reference": "sample/1.0.0" }
          ],
          "defaults": { "version": "0.9.0" },
          "operations": {
            "install": [
              { "kind": "extractArchive", "strip": 0 }
            ]
          }
        }
        """;

    private static InstallationRecord Record(PackageId packageId, string version, TemporaryDirectory temporary) =>
        new()
        {
            PackageId = packageId,
            Version = version,
            InstallRoot = Path.Combine(temporary.Path, "packages", packageId.Value, version),
            DataDirectory = Path.Combine(temporary.Path, "data", packageId.Value),
            DeclarationRevision = "1",
            InstalledAt = DateTimeOffset.UnixEpoch,
            CreatedPaths = [],
        };

    /// <summary>
    /// Paths that point the integrity index at the content this build actually ships.
    /// </summary>
    /// <remarks>
    /// <see cref="TestAppPaths"/> deliberately roots everything inside a temporary
    /// directory, which is right for the stores and wrong here: the whole claim being
    /// tested is about the <em>shipped</em> trust root, and a copy written by the test
    /// would be a trust root the test controls.
    /// </remarks>
    private sealed class ShippedContentPaths : IAppPaths
    {
        private readonly TestAppPaths _writable;

        public ShippedContentPaths(TemporaryDirectory directory) => _writable = new TestAppPaths(directory);

        public string ConfigurationDirectory => _writable.ConfigurationDirectory;

        public string DataDirectory => _writable.DataDirectory;

        public string LogDirectory => _writable.LogDirectory;

        public string DefaultDownloadDirectory => _writable.DefaultDownloadDirectory;

        public string PackagesDirectory => _writable.PackagesDirectory;

        public string PackageDataDirectory => _writable.PackageDataDirectory;

        public string SharedProgramsDirectory => _writable.SharedProgramsDirectory;

        public string ApplicationSettingsFile => _writable.ApplicationSettingsFile;

        public string OperationalStoreFile => _writable.OperationalStoreFile;

        public string InstallationContentDirectory => ContentDirectory;

        public OperationResult EnsureDirectories() => _writable.EnsureDirectories();
    }
}
