using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Recovery;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Recovery;

/// <summary>
/// The restore-point mechanism Rule 13 and C43 require, against the real file-backed
/// service in a temporary directory.
/// </summary>
/// <remarks>
/// These exercise the decisions of CR-23 rather than the implementation of them: what is
/// captured, what is deliberately not, what happens to a point on success and on failure,
/// how many are kept, and that a point outlives the object that took it. Every path used
/// here is obtained at run time — a test that hard-coded a location would only pass on the
/// machine it was written on.
/// </remarks>
public sealed class RestorePointTests
{
    [Fact]
    public void Neither_install_nor_update_can_be_asked_for_at_all()
    {
        // CR-23, as corrected in `14` §21. Both install and update create a versioned root
        // that did not exist and modify nothing prior, so the undo for both is removing
        // what they created. The exclusion is expressed as a type rather than as a check,
        // so it fails the moment someone adds a value back "for symmetry" — which is
        // exactly how update got in here the first time.
        Assert.Equal(new[] { "Repair", "Remove" }, Enum.GetNames<ProtectedOperation>());
    }

    [Fact]
    public async Task Restore_returns_a_modified_configuration_file_to_its_captured_contents()
    {
        using var fixture = new Fixture();
        var record = fixture.Record();
        var configuration = fixture.WriteFile(record.InstallRoot, @"conf\app.ini", "port=8080");
        var service = fixture.NewService();

        var capture = await service.CaptureAsync(Request(record, @"conf\app.ini"));
        Assert.True(capture.IsSuccess);

        await File.WriteAllTextAsync(configuration, "port=9999");

        var report = await service.RestoreAsync(record.PackageId, capture.Value!.Id);

        Assert.True(report.IsSuccess);
        Assert.Equal("port=8080", await File.ReadAllTextAsync(configuration));
    }

    [Fact]
    public async Task Restore_recreates_a_configuration_file_that_was_deleted()
    {
        using var fixture = new Fixture();
        var record = fixture.Record();
        var configuration = fixture.WriteFile(record.InstallRoot, @"conf\app.ini", "port=8080");
        var service = fixture.NewService();

        var capture = await service.CaptureAsync(Request(record, @"conf\app.ini"));

        // The whole directory goes, not just the file: a failed operation that removed a
        // tree is exactly the case where restoring "the file" is not enough.
        Directory.Delete(Path.GetDirectoryName(configuration)!, recursive: true);

        var report = await service.RestoreAsync(record.PackageId, capture.Value!.Id);

        Assert.True(report.IsSuccess);
        Assert.True(File.Exists(configuration));
        Assert.Equal("port=8080", await File.ReadAllTextAsync(configuration));
    }

    [Fact]
    public async Task Restore_removes_a_configuration_file_that_did_not_exist_when_the_point_was_taken()
    {
        using var fixture = new Fixture();
        var record = fixture.Record();
        var service = fixture.NewService();

        // Declared, but not yet rendered. If the operation creates it and then fails, the
        // prior state is its absence — leaving it behind restores an environment that
        // still carries the failed operation's output.
        var capture = await service.CaptureAsync(Request(record, @"conf\app.ini"));
        Assert.True(capture.IsSuccess);

        var configuration = fixture.WriteFile(record.InstallRoot, @"conf\app.ini", "written by the operation");

        var report = await service.RestoreAsync(record.PackageId, capture.Value!.Id);

        Assert.True(report.IsSuccess);
        Assert.False(File.Exists(configuration));
    }

    [Fact]
    public async Task The_artifact_payload_is_not_copied_into_the_point()
    {
        // CR-23: copying an installation in order to protect an installation doubles the
        // disk cost of every update and protects nothing a re-download would not. This
        // fails the moment capture starts walking the versioned root instead of copying
        // the configuration it was given.
        using var fixture = new Fixture();
        var record = fixture.Record();
        fixture.WriteFile(record.InstallRoot, @"conf\app.ini", "port=8080");

        var payload = new byte[512 * 1024];
        Random.Shared.NextBytes(payload);
        var payloadPath = Path.Combine(record.InstallRoot, "bin", "runtime.bin");
        Directory.CreateDirectory(Path.GetDirectoryName(payloadPath)!);
        await File.WriteAllBytesAsync(payloadPath, payload);

        var service = fixture.NewService();
        var capture = await service.CaptureAsync(Request(record, @"conf\app.ini"));

        Assert.True(capture.IsSuccess);

        var stored = Directory.GetFiles(fixture.Paths.DataDirectory, "*", SearchOption.AllDirectories);

        Assert.DoesNotContain(stored, p => Path.GetFileName(p) == "runtime.bin");
        Assert.True(stored.Sum(p => new FileInfo(p).Length) < payload.Length);
    }

    [Theory]
    [InlineData(@"..\..\outside.ini")]
    [InlineData(@"conf\..\..\outside.ini")]
    public async Task A_relative_path_that_escapes_the_versioned_root_is_refused(string escaping)
    {
        using var fixture = new Fixture();
        var record = fixture.Record();
        var service = fixture.NewService();

        var capture = await service.CaptureAsync(Request(record, escaping));

        Assert.False(capture.IsSuccess);
        Assert.Contains(capture.Problems, p => p.Code == ProblemCodes.RestorePointPathOutsideRoot);

        // Refused outright rather than captured minus the offending entry: a point that
        // exists is a point the pipeline treats as protection.
        Assert.Empty(await service.ListAsync(record.PackageId));
    }

    [Fact]
    public async Task An_absolute_path_outside_the_versioned_root_is_refused()
    {
        using var fixture = new Fixture();
        var record = fixture.Record();
        var outside = Path.Combine(fixture.Temp.Path, "elsewhere.ini");
        await File.WriteAllTextAsync(outside, "not this application's file");

        var service = fixture.NewService();
        var capture = await service.CaptureAsync(Request(record, outside));

        Assert.False(capture.IsSuccess);
        Assert.Contains(capture.Problems, p => p.Code == ProblemCodes.RestorePointPathOutsideRoot);
    }

    [Fact]
    public async Task A_manifest_that_points_outside_the_root_restores_nothing_and_touches_nothing()
    {
        // The manifest is a file on the user's disk, so "we wrote it" is not a property
        // that survives a text editor. Without the second containment check, editing one
        // line turns restore into "overwrite any file on this machine".
        using var fixture = new Fixture();
        var record = fixture.Record();
        fixture.WriteFile(record.InstallRoot, @"conf\app.ini", "port=8080");

        var service = fixture.NewService();
        var capture = await service.CaptureAsync(Request(record, @"conf\app.ini"));
        Assert.True(capture.IsSuccess);

        var target = Path.Combine(fixture.Temp.Path, "packages", "escape.ini");
        await File.WriteAllTextAsync(target, "untouched");

        var manifestPath = Directory
            .GetFiles(fixture.Paths.DataDirectory, "manifest.json", SearchOption.AllDirectories)
            .Single();

        var tampered = (await File.ReadAllTextAsync(manifestPath))
            .Replace(@"conf\\app.ini", @"..\\..\\escape.ini", StringComparison.Ordinal);

        await File.WriteAllTextAsync(manifestPath, tampered);

        var report = await service.RestoreAsync(record.PackageId, capture.Value!.Id);

        Assert.Equal(OperationStatus.Failed, report.Status);
        Assert.Contains(report.Problems, p => p.Code == ProblemCodes.RestorePointPathOutsideRoot);
        Assert.Equal("untouched", await File.ReadAllTextAsync(target));
    }

    [Fact]
    public async Task Releasing_discards_the_point_and_releasing_again_is_not_a_failure()
    {
        using var fixture = new Fixture();
        var record = fixture.Record();
        fixture.WriteFile(record.InstallRoot, @"conf\app.ini", "port=8080");

        var service = fixture.NewService();
        var capture = await service.CaptureAsync(Request(record, @"conf\app.ini"));

        var release = await service.ReleaseAsync(record.PackageId, capture.Value!.Id);

        Assert.True(release.IsSuccess);
        Assert.Empty(await service.ListAsync(record.PackageId));

        // The caller releases after an operation that worked. A second release reporting
        // failure would turn that successful operation into one the user is told failed.
        var again = await service.ReleaseAsync(record.PackageId, capture.Value.Id);

        Assert.True(again.IsSuccess);
    }

    [Fact]
    public async Task A_point_that_was_never_released_is_readable_by_a_new_service_instance()
    {
        // "Survives restart" (CR-23): recovery that does not survive a crash is absent
        // exactly when it is needed. Everything below is a fresh object graph over the
        // same directory, so nothing can pass on remembered state.
        using var fixture = new Fixture();
        var record = fixture.Record();
        var configuration = fixture.WriteFile(record.InstallRoot, @"conf\app.ini", "port=8080");

        var capture = await fixture.NewService().CaptureAsync(Request(record, @"conf\app.ini"));
        Assert.True(capture.IsSuccess);

        var revived = fixture.NewService();
        var points = await revived.ListAsync(record.PackageId);

        Assert.Single(points);
        Assert.Equal(capture.Value!.Id, points[0].Id);
        Assert.Equal(record.Version, points[0].Version);

        File.Delete(configuration);

        var report = await revived.RestoreAsync(record.PackageId, points[0].Id);

        Assert.True(report.IsSuccess);
        Assert.Equal("port=8080", await File.ReadAllTextAsync(configuration));
    }

    [Fact]
    public async Task Only_five_points_are_kept_for_a_Package_and_the_oldest_go_first()
    {
        using var fixture = new Fixture();
        var record = fixture.Record();
        fixture.WriteFile(record.InstallRoot, @"conf\app.ini", "port=8080");

        var other = fixture.Record("other");
        fixture.WriteFile(other.InstallRoot, @"conf\app.ini", "port=1234");

        var service = fixture.NewService();

        var otherCapture = await service.CaptureAsync(Request(other, @"conf\app.ini"));
        var taken = new List<RestorePointId>();

        for (var i = 0; i < RestorePointPolicy.MaximumPerPackage + 2; i++)
        {
            // The clock moves so "oldest" is a fact of the data rather than of the order a
            // directory listing happened to come back in.
            fixture.Clock.UtcNow = fixture.Clock.UtcNow.AddMinutes(1);

            var capture = await service.CaptureAsync(Request(record, @"conf\app.ini"));
            Assert.True(capture.IsSuccess);
            taken.Add(capture.Value!.Id);
        }

        var kept = (await service.ListAsync(record.PackageId)).Select(p => p.Id).ToArray();

        Assert.Equal(RestorePointPolicy.MaximumPerPackage, kept.Length);
        Assert.DoesNotContain(taken[0], kept);
        Assert.DoesNotContain(taken[1], kept);
        Assert.Contains(taken[^1], kept);

        // The bound is per Package. One busy Package must not discard another's protection.
        var keptForOther = (await service.ListAsync(other.PackageId)).Select(p => p.Id);
        Assert.Contains(otherCapture.Value!.Id, keptForOther);
    }

    [Fact]
    public async Task A_failed_restore_names_what_was_and_was_not_restored_and_keeps_the_point()
    {
        using var fixture = new Fixture();
        var record = fixture.Record();
        var restorable = fixture.WriteFile(record.InstallRoot, @"conf\app.ini", "port=8080");
        var blocked = fixture.WriteFile(record.InstallRoot, @"conf\other.ini", "level=warning");

        var service = fixture.NewService();
        var capture = await service.CaptureAsync(Request(record, @"conf\app.ini", @"conf\other.ini"));
        Assert.True(capture.IsSuccess);

        await File.WriteAllTextAsync(restorable, "port=9999");
        await File.WriteAllTextAsync(blocked, "level=debug");

        RestoreReport report;

        // A file another process holds open is the ordinary way a restore fails on this
        // platform, and it is the case CR-23 calls fatal and reported.
        using (var holder = new FileStream(blocked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            report = await service.RestoreAsync(record.PackageId, capture.Value!.Id);
        }

        Assert.False(report.IsSuccess);
        Assert.Equal(OperationStatus.Failed, report.Status);
        Assert.Contains(report.Restored, i => i.Name.EndsWith("app.ini", StringComparison.Ordinal));
        Assert.Contains(report.NotRestored, i => i.Name.EndsWith("other.ini", StringComparison.Ordinal));
        Assert.Contains(report.Problems, p => p.Code == ProblemCodes.RestorePointRestoreFailed);

        // What could be restored was restored: the report is not an excuse for doing
        // nothing.
        Assert.Equal("port=8080", await File.ReadAllTextAsync(restorable));

        // Retained, not released, so a second attempt is possible.
        var kept = (await service.ListAsync(record.PackageId)).Select(p => p.Id);
        Assert.Contains(capture.Value!.Id, kept);
    }

    [Fact]
    public async Task Restore_puts_the_installation_record_back()
    {
        using var fixture = new Fixture();
        var record = fixture.Record();
        fixture.WriteFile(record.InstallRoot, @"conf\app.ini", "port=8080");

        await fixture.Store.AddAsync(record);

        var service = fixture.NewService();
        var capture = await service.CaptureAsync(Request(record, @"conf\app.ini"));

        // What a failed removal or update leaves behind: the record is gone while the
        // installation it described is still on disk (§10.4).
        await fixture.Store.RemoveAsync(record.PackageId, record.Version);
        Assert.Empty(await fixture.Store.GetAsync(record.PackageId));

        var report = await service.RestoreAsync(record.PackageId, capture.Value!.Id);

        Assert.True(report.IsSuccess);
        Assert.Contains(report.Restored, i => i.Kind == RestoredItemKind.InstallationRecord);

        var restored = Assert.Single(await fixture.Store.GetAsync(record.PackageId));

        Assert.Equal(record.Version, restored.Version);
        Assert.Equal(record.InstallRoot, restored.InstallRoot);
        Assert.Equal(record.DeclarationRevision, restored.DeclarationRevision);
        Assert.Equal(record.InstalledAt, restored.InstalledAt);
        Assert.Equal(record.CreatedPaths, restored.CreatedPaths);
    }

    [Fact]
    public async Task A_captured_service_definition_comes_back_with_the_restore()
    {
        using var fixture = new Fixture();
        var record = fixture.Record();
        var service = fixture.NewService();

        var request = new RestorePointRequest
        {
            Operation = ProtectedOperation.Repair,
            InstallationRecord = record,
            ServiceDefinition = new ServiceDefinitionSnapshot
            {
                Name = "sample-service",
                Definition = "{\"arguments\":[\"--config\"]}",
            },
        };

        var capture = await service.CaptureAsync(request);

        Assert.True(capture.IsSuccess);
        Assert.True(capture.Value!.IncludesServiceDefinition);

        // Returned rather than applied: registering a service is the Service Manager's
        // work, and this contract's obligation is that the definition still exists.
        var report = await fixture.NewService().RestoreAsync(record.PackageId, capture.Value.Id);

        Assert.True(report.IsSuccess);
        Assert.NotNull(report.ServiceDefinition);
        Assert.Equal("sample-service", report.ServiceDefinition!.Name);
    }

    [Fact]
    public async Task An_unknown_point_is_reported_rather_than_thrown()
    {
        using var fixture = new Fixture();
        var record = fixture.Record();
        var service = fixture.NewService();

        Assert.True(RestorePointId.TryCreate("never-captured", out var missing));

        var report = await service.RestoreAsync(record.PackageId, missing.Value);

        Assert.Equal(OperationStatus.Failed, report.Status);
        Assert.Contains(report.Problems, p => p.Code == ProblemCodes.RestorePointNotFound);
    }

    [Fact]
    public async Task The_authoritative_configuration_is_captured_although_no_caller_names_it()
    {
        // CR-5, and the hole the 2026-08-02 live-rollback run named: devserver.config.json
        // holds the user's chosen port inside the versioned root, but its name is a constant
        // in the Infrastructure configuration store that no planning layer may read (Rule 3),
        // so every ConfigurationFiles list reaches capture without it. Before the fix a
        // removal deleted it and the restore point put back nothing, discarding the value the
        // rendered files are rendered from. The realization captures it beside them now.
        //
        // The request deliberately names no configuration file at all, so what is proved is
        // that the realization adds this one itself.
        using var fixture = new Fixture();
        var record = fixture.Record();
        var configuration = fixture.WriteFile(record.InstallRoot, "devserver.config.json", "{\"port\":\"9312\"}");

        var service = fixture.NewService();
        var capture = await service.CaptureAsync(Request(record));
        Assert.True(capture.IsSuccess);

        // Exactly what a removal does to it (CR-14 rule 1): the file goes with the root.
        File.Delete(configuration);

        var report = await service.RestoreAsync(record.PackageId, capture.Value!.Id);

        Assert.True(report.IsSuccess);
        Assert.True(File.Exists(configuration));
        Assert.Equal("{\"port\":\"9312\"}", await File.ReadAllTextAsync(configuration));
        Assert.Contains(
            report.Restored,
            i => i.Name.EndsWith("devserver.config.json", StringComparison.Ordinal));
    }

    private static RestorePointRequest Request(InstallationRecord record, params string[] configurationFiles) =>
        new()
        {
            Operation = ProtectedOperation.Repair,
            InstallationRecord = record,
            ConfigurationFiles = configurationFiles,
        };

    private static PackageId Package(string value) =>
        PackageId.TryCreate(value, out var id)
            ? id.Value
            : throw new ArgumentException($"'{value}' is not a package identifier", nameof(value));

    /// <summary>A temporary machine: application paths, a clock and an installed root.</summary>
    private sealed class Fixture : IDisposable
    {
        public Fixture()
        {
            Temp = new TemporaryDirectory();
            Paths = new TestAppPaths(Temp);
            Clock = new TestClock();
            Store = new FakeInstalledPackageStore();
        }

        public TemporaryDirectory Temp { get; }

        public TestAppPaths Paths { get; }

        public TestClock Clock { get; }

        public FakeInstalledPackageStore Store { get; }

        /// <summary>
        /// A new service over the same directory, with freshly constructed paths.
        /// </summary>
        /// <remarks>
        /// Everything except the directory itself is rebuilt, so a test that passes has
        /// proved the point was read from disk rather than remembered.
        /// </remarks>
        public FileRestorePointService NewService() =>
            new(new TestAppPaths(Temp), Clock, Store, NullLogger<FileRestorePointService>.Instance);

        public InstallationRecord Record(string packageId = "sample", string version = "1.0")
        {
            var root = Path.Combine(Temp.Path, "packages", packageId, version);
            Directory.CreateDirectory(root);

            return new InstallationRecord
            {
                PackageId = Package(packageId),
                Version = version,
                InstallRoot = root,
                DeclarationRevision = "1",
                InstalledAt = Clock.UtcNow,
                CreatedPaths = [root],
            };
        }

        public string WriteFile(string root, string relativePath, string content)
        {
            var path = Path.Combine(root, relativePath);
            var parent = Path.GetDirectoryName(path);

            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            File.WriteAllText(path, content);

            return path;
        }

        public void Dispose() => Temp.Dispose();
    }
}
