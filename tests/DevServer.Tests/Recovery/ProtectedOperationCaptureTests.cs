using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.PackageManager.Workflow;
using DevServer.Core.Modules.VersionManager.Workflow;
using DevServer.Core.Results;
using DevServer.Infrastructure.Packages;
using DevServer.Infrastructure.Recovery;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Recovery;

/// <summary>
/// What a protected operation actually captures when it is planned the way the
/// application plans it.
/// </summary>
/// <remarks>
/// <para>
/// <b>The category these close, found by driving a real removal on 2026-08-02.</b>
/// <c>RestorePointTests</c> proves the mechanism: hand it a file and it captures, restores
/// and reports it. <c>OperationPipelineTests</c> proves the pipeline: give it a point and a
/// failure and it rolls back. <b>Neither asks whether anything ever names a file.</b>
/// Nothing did — <c>ConfigurationFiles</c> was a pass-through on every plan request and no
/// production caller set it, so every restore point on every machine held the installation
/// record and nothing else, and a removal that failed part-way deleted the rendered
/// configuration and put nothing back. Two suites of green tests either side of an empty
/// list.
/// </para>
/// <para>
/// So these two test the join rather than either end: what the shipped catalog plans, and
/// what a real failed removal actually leaves on disk.
/// </para>
/// </remarks>
public sealed class ProtectedOperationCaptureTests
{
    /// <summary>The declarations as they are copied beside the executable.</summary>
    private static PackageCatalog ShippedCatalog()
    {
        var directory = Path.Combine(AppContext.BaseDirectory, "Content", "Declarations");

        Assert.True(Directory.Exists(directory), $"Shipped declarations are not at {directory}");

        return PackageCatalog.Load(Directory.EnumerateFiles(directory, "*.json")
            .ToDictionary(file => Path.GetFileName(file), File.ReadAllText, StringComparer.Ordinal));
    }

    private static DeclaredOperationPlanner Planner(PackageCatalog catalog)
    {
        var provider = new PackageCatalogProvider();
        provider.Set(catalog);

        return new DeclaredOperationPlanner(provider, new DeclaredValueSource(provider));
    }

    /// <summary>Everything a Package declares that a caller has to decide, at its suggestion.</summary>
    /// <remarks>
    /// The screen's own answer, reproduced: <c>PackagesViewModel.PublishRequiredValues</c>
    /// offers one field per declared value across all four operations, pre-filled with the
    /// declaration's suggestion, and <c>SuppliedValues</c> passes back whatever is in them.
    /// A test that supplied nothing would plan an operation no user can plan.
    /// </remarks>
    private static IReadOnlyDictionary<string, string> SuggestedValues(
        DeclaredOperationPlanner planner,
        PackageId packageId)
    {
        var supplied = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var operation in Enum.GetValues<PackageOperation>())
        {
            if (planner.RequiredValues(packageId, operation).Value is not { } values)
            {
                continue;
            }

            foreach (var value in values.Values)
            {
                if (value.DefaultValue is { Length: > 0 } suggestion)
                {
                    supplied.TryAdd(value.Name, suggestion);
                }
            }
        }

        return supplied;
    }

    private static InstallationRecord RecordFor(PackageDeclaration declaration, string root) => new()
    {
        PackageId = declaration.Id,
        Version = declaration.Versions[0].Version,
        InstallRoot = root,
        DeclarationRevision = declaration.Revision,
        InstalledAt = DateTimeOffset.UnixEpoch,
        CreatedPaths = [],
    };

    public static TheoryData<string> DeclarationsThatRenderConfiguration()
    {
        var data = new TheoryData<string>();

        foreach (var declaration in ShippedCatalog().Declarations)
        {
            var renders = declaration.Operations.Values
                .SelectMany(steps => steps)
                .OfType<RenderTemplateStep>()
                .Any();

            if (renders)
            {
                data.Add(declaration.Id.Value);
            }
        }

        Assert.NotEmpty(data);

        return data;
    }

    [Theory]
    [MemberData(nameof(DeclarationsThatRenderConfiguration))]
    public void A_planned_removal_names_the_rendered_configuration_it_is_about_to_delete(string packageId)
    {
        // CR-23 rule 2 captures the rendered configuration before a protected operation.
        // Which file that is, is stated by a renderTemplate target, and only the Package
        // Definition layer may read one (Rule 3) — so if the plan does not name it, nothing
        // above can, and the point protects nothing that a removal deletes.
        var catalog = ShippedCatalog();
        var planner = Planner(catalog);

        Assert.True(PackageId.TryCreate(packageId, out var id));
        var declaration = catalog.Find(id.Value).Value!;

        var root = Path.Combine(Path.GetTempPath(), "DevServer.Tests", "plan", packageId, "1.0");
        var record = RecordFor(declaration, root);

        var planned = planner.PlanRemoval(new RemovalPlanRequest
        {
            InstallationRecord = record,
            SuppliedValues = SuggestedValues(planner, id.Value),
        });

        Assert.True(planned.IsSuccess, string.Join(" | ", planned.Problems.Select(p => p.Code)));

        AssertNamesEveryRenderedTarget(declaration, record, planned.Value!.ConfigurationFiles);
    }

    [Theory]
    [MemberData(nameof(DeclarationsThatRenderConfiguration))]
    public void A_planned_repair_names_the_rendered_configuration_it_is_about_to_overwrite(string packageId)
    {
        // The same claim for the other protected operation, and the sharper one: a repair
        // re-renders the file, so the state the point holds is the only copy of what was
        // there before the operation the user asked for overwrote it.
        var catalog = ShippedCatalog();
        var planner = Planner(catalog);

        Assert.True(PackageId.TryCreate(packageId, out var id));
        var declaration = catalog.Find(id.Value).Value!;

        var root = Path.Combine(Path.GetTempPath(), "DevServer.Tests", "plan", packageId, "1.0");
        var record = RecordFor(declaration, root);

        var planned = planner.PlanRepair(new RepairPlanRequest
        {
            InstallationRecord = record,
            SuppliedValues = SuggestedValues(planner, id.Value),
        });

        if (!planned.IsSuccess)
        {
            // A Package whose repair is refused is not this test's subject — MySQL and
            // Apache refuse by design (CR-31, CR-41), and two more need a value only a
            // developer can state. A refusal must still say why, so a plan that quietly
            // produced nothing fails here rather than passing as "not applicable".
            Assert.NotEmpty(planned.Problems);
            return;
        }

        AssertNamesEveryRenderedTarget(declaration, record, planned.Value!.ConfigurationFiles);
    }

    /// <summary>
    /// Every file the declaration renders is named, and every named file sits inside the
    /// installed root.
    /// </summary>
    /// <remarks>
    /// Both halves matter. A list that missed one target leaves that file unprotected; a
    /// list carrying a path outside the root would be refused wholesale at capture
    /// (<c>restorepoint.path_outside_root</c>), which turns a protected operation into one
    /// that refuses to run at all.
    /// </remarks>
    private static void AssertNamesEveryRenderedTarget(
        PackageDeclaration declaration,
        InstallationRecord record,
        IReadOnlyList<string> named)
    {
        var expected = declaration.Operations.Values
            .SelectMany(steps => steps)
            .OfType<RenderTemplateStep>()
            .Select(step => Path.GetFileName(step.Target))
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        Assert.NotEmpty(expected);

        var actual = named.Select(Path.GetFileName).ToArray();

        foreach (var file in expected)
        {
            Assert.Contains(file, actual, StringComparer.OrdinalIgnoreCase);
        }

        var prefix = Path.GetFullPath(record.InstallRoot)
            .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        foreach (var entry in named)
        {
            var resolved = Path.IsPathFullyQualified(entry)
                ? Path.GetFullPath(entry)
                : Path.GetFullPath(Path.Combine(record.InstallRoot, entry));

            Assert.StartsWith(prefix, resolved, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task A_removal_that_fails_partway_puts_the_rendered_configuration_back()
    {
        // The observed defect, offline and in miniature. A removal deletes the files at the
        // root before it descends into a subdirectory, so a single file it cannot delete
        // leaves the rendered configuration already gone — and Rule 13 requires what was
        // there to come back. Every part of this is the real one: the real planner over the
        // shipped declaration, the real file remover, the real restore-point service.
        using var temp = new TemporaryDirectory();

        var catalog = ShippedCatalog();
        var planner = Planner(catalog);

        Assert.True(PackageId.TryCreate("php", out var id));
        var declaration = catalog.Find(id.Value).Value!;

        var root = Path.Combine(temp.Path, "packages", "php", "8.2.33");
        var nested = Path.Combine(root, "ext");
        Directory.CreateDirectory(nested);

        const string Edited = "; the developer's own edit\nmemory_limit = 512M\n";
        var configuration = Path.Combine(root, "php.ini");
        File.WriteAllText(configuration, Edited);

        // The authoritative configuration (CR-5), seeded at install and edited by the user.
        // No plan names it — its name lives only in Infrastructure — so before the fix the
        // removal deleted it and the restore point put back nothing, silently discarding the
        // chosen port. The realization captures it now, so it must come back with php.ini.
        const string EditedAuthoritative = "{\n  \"schemaVersion\": 1,\n  \"values\": { \"port\": \"9312\" }\n}\n";
        var authoritative = Path.Combine(root, "devserver.config.json");
        File.WriteAllText(authoritative, EditedAuthoritative);

        var held = Path.Combine(nested, "held.dll");
        File.WriteAllText(held, "occupied");

        var record = new InstallationRecord
        {
            PackageId = id.Value,
            Version = "8.2.33",
            InstallRoot = root,
            DeclarationRevision = declaration.Revision,
            InstalledAt = DateTimeOffset.UnixEpoch,
            CreatedPaths = [],
        };

        var store = new FakeInstalledPackageStore();
        await store.AddAsync(record);

        var paths = new TestAppPaths(temp);
        paths.EnsureDirectories();

        var points = new FileRestorePointService(
            paths, new TestClock(), store, NullLogger<FileRestorePointService>.Instance);

        var packages = new PackageManagerModule(
            new FakeStepExecutor(),
            FakeApprovalService.Approving(),
            new FakeEnvironmentProbe(),
            points,
            new FakeOperationHistory(),
            new FileInstallationRemover(NullLogger<FileInstallationRemover>.Instance),
            new FakeInstallationVerifier(),
            new FakeRepositoryOperations(),
            new FakeStepPlanResolver(),
            new FakePackageConfigurationStore(),
            store,
            new VersionManagerModule(store, new FakeDeclaredRequirementSource(), new FakeUserPathRegistry()),
            new FakeUserPathRegistry(),
            new FakeDeclaredServiceSource(),
            new FakeDeclaredDependencySource(),
            new FakeServiceRegistry(),
            new TestClock(),
            NullLogger<PackageManagerModule>.Instance);

        var planned = planner.PlanRemoval(new RemovalPlanRequest
        {
            InstallationRecord = record,
            SuppliedValues = SuggestedValues(planner, id.Value),
        });

        Assert.True(planned.IsSuccess, string.Join(" | ", planned.Problems.Select(p => p.Code)));

        RemovalReport report;

        // Held open the way a running process holds its own image.
        using (new FileStream(held, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            report = await packages.RemoveAsync(planned.Value!);
        }

        Assert.False(report.Result.IsSuccess);
        Assert.Contains(report.Result.Problems, p => p.Code == ProblemCodes.RemovalPathNotDeleted);

        // The whole claim, in one line: the file the removal deleted is back, byte for byte,
        // with the developer's edit in it.
        Assert.True(File.Exists(configuration), "the rendered configuration was not restored");
        Assert.Equal(Edited, File.ReadAllText(configuration));

        // And the authoritative file the rendered one is rendered from — the chosen port —
        // is back with it. Reverting the capture fix fails here: the file the removal deleted
        // stays deleted because nothing ever named it.
        Assert.True(File.Exists(authoritative), "the authoritative configuration was not restored");
        Assert.Equal(EditedAuthoritative, File.ReadAllText(authoritative));

        // And the installation is still an installation: a failed removal that forgot the
        // record would strand the files it could not delete.
        Assert.Single(await store.GetAsync(id.Value));
    }
}
