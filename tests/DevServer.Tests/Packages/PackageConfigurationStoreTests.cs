using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Packages;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>
/// Verifies the storage decision recorded as CR-5: the values of one installed version,
/// as JSON, inside that version's own root — absent reported rather than defaulted, and
/// every write atomic.
/// </summary>
/// <remarks>
/// These run against real files in a real temporary directory. The properties being
/// checked are properties of a file system — that a second store instance sees what the
/// first one wrote, that no temporary file survives a write, that one version's root is
/// untouched by another's — and an in-memory file system would let every one of them pass
/// while the shipped store failed them.
/// </remarks>
public sealed class PackageConfigurationStoreTests : IDisposable
{
    /// <summary>
    /// A value carrying every character class that has ever survived a naive writer and
    /// not a real one: a space, a backslash, a quotation mark and non-ASCII text.
    /// </summary>
    /// <remarks>
    /// Not decoration. A backslash is a JSON escape and a Windows separator at once, a
    /// quotation mark ends a string, and a value that lost its non-ASCII characters would
    /// reach <c>renderTemplate</c> as a path that does not exist — reported by the
    /// technology, not by this application, and therefore untraceable back to here.
    /// </remarks>
    private const string AwkwardValue = @"sub dir\""quoted"" — قيمة";

    /// <summary>The install root every versioned root in these tests is derived under.</summary>
    /// <remarks>
    /// The suite's own helper rather than a second scratch-directory implementation beside
    /// it. Two of them would be free to differ in where they put files and when they give
    /// them up, and the difference would surface as one suite leaving directories behind on
    /// the machine of whoever ran it.
    /// </remarks>
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    private static IPackageConfigurationStore Store() =>
        new JsonPackageConfigurationStore(NullLogger<JsonPackageConfigurationStore>.Instance);

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private static PackageConfiguration Configuration(
        string version,
        IReadOnlyDictionary<string, string> values,
        string declarationRevision = "1",
        string packageId = "sample") => new()
        {
            PackageId = Id(packageId),
            Version = version,
            Values = values,
            DeclarationRevision = declarationRevision,
        };

    /// <summary>
    /// Creates a versioned root the way the Version Manager derives one: from the install
    /// root, the identity and the version.
    /// </summary>
    /// <remarks>
    /// Derived here rather than named, because that derivation is what CR-5's isolation
    /// rests on — two Packages and two versions of one Package cannot share a root, so
    /// there is no key for a store to get wrong.
    /// </remarks>
    private string Root(string version, string packageId = "sample")
    {
        var root = Path.Combine(_directory.Path, "packages", packageId, version);
        Directory.CreateDirectory(root);
        return root;
    }

    /// <summary>The one file the store put inside a root.</summary>
    private static string OnlyFileIn(string root)
    {
        var files = Directory.GetFiles(root);
        Assert.Single(files);
        return files[0];
    }

    [Fact]
    public async Task Values_round_trip_exactly_including_a_space_a_backslash_a_quote_and_non_ascii()
    {
        var root = Root("1.0.0");
        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["port"] = "8080",
            ["dataDir"] = AwkwardValue,
        };

        var write = await Store().WriteAsync(Configuration("1.0.0", values), root);
        var read = await Store().ReadAsync(Id("sample"), "1.0.0", root);

        Assert.True(write.IsSuccess);
        Assert.True(read.IsSuccess);
        Assert.Equal("8080", read.Value!.Values["port"]);
        Assert.Equal(AwkwardValue, read.Value!.Values["dataDir"]);
    }

    [Fact]
    public async Task Placeholder_keys_are_stored_under_the_spelling_the_declaration_used()
    {
        // The serializer writes property names in camelCase. Applied to these keys it would
        // rename a placeholder the declaration spells "DataDir", and renderTemplate — which
        // looks the placeholder up by exact spelling — would then substitute nothing and
        // render a blank setting into the file the Package is started from.
        var root = Root("1.0.0");
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["DataDir"] = "here" };

        await Store().WriteAsync(Configuration("1.0.0", values), root);

        var text = await File.ReadAllTextAsync(OnlyFileIn(root));
        Assert.Contains(@"""DataDir""", text, StringComparison.Ordinal);

        var read = await Store().ReadAsync(Id("sample"), "1.0.0", root);
        Assert.True(read.Value!.Values.ContainsKey("DataDir"));
    }

    [Fact]
    public async Task A_package_with_no_configurable_placeholders_stores_an_empty_set_of_values()
    {
        // Distinct from an absent file, and it has to stay distinct: this installation is
        // configured and has nothing to configure, which is not the same condition as one
        // whose configuration has gone.
        var root = Root("1.0.0");

        await Store().WriteAsync(Configuration("1.0.0", new Dictionary<string, string>(StringComparer.Ordinal)), root);
        var read = await Store().ReadAsync(Id("sample"), "1.0.0", root);

        Assert.True(read.IsSuccess);
        Assert.Empty(read.Value!.Values);
    }

    [Fact]
    public async Task A_new_store_instance_over_the_same_root_reads_what_the_previous_one_wrote()
    {
        // The store keeps nothing. A realization that cached the values in a field would
        // pass every other test here and lose a user's port at the next restart — which is
        // the one failure a file-backed store exists to prevent.
        var root = Root("1.0.0");
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "9001" };

        await Store().WriteAsync(Configuration("1.0.0", values, declarationRevision: "7"), root);

        var read = await Store().ReadAsync(Id("sample"), "1.0.0", root);

        Assert.True(read.IsSuccess);
        Assert.Equal("9001", read.Value!.Values["port"]);
        Assert.Equal("7", read.Value!.DeclarationRevision);
    }

    [Fact]
    public async Task The_file_is_written_inside_the_versioned_root_and_nowhere_else()
    {
        // CR-5's whole argument rests on the location. Beside the root, the file would
        // survive CR-14's removal, escape CR-23's restore point and be shared by two
        // installed versions — three failures that only show up long after the write.
        var root = Root("1.0.0");
        var parent = Directory.GetParent(root)!.FullName;

        await Store().WriteAsync(
            Configuration("1.0.0", new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "80" }),
            root);

        Assert.Single(Directory.GetFiles(root));
        Assert.Empty(Directory.GetFiles(parent));
        Assert.Empty(Directory.GetFiles(_directory.Path));
    }

    [Fact]
    public async Task A_missing_configuration_is_reported_rather_than_answered_with_defaults()
    {
        // An installation whose configuration file has gone is damaged — `07`'s business.
        // Answering with an empty configuration would repair it silently, discard whatever
        // the user had set, and leave nothing to show anything had been wrong.
        var root = Root("1.0.0");

        var read = await Store().ReadAsync(Id("sample"), "1.0.0", root);

        Assert.False(read.IsSuccess);
        Assert.Null(read.Value);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.PackageConfigurationMissing);
    }

    [Fact]
    public async Task A_truncated_file_is_reported_rather_than_replaced_with_defaults()
    {
        // A configuration this build cannot parse is still the only record of what the user
        // chose. Reading it as "no settings" would overwrite it at the next write with
        // declared defaults, which turns a recoverable file into a lost one.
        var root = Root("1.0.0");
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "8080" };

        await Store().WriteAsync(Configuration("1.0.0", values), root);

        var path = OnlyFileIn(root);
        var whole = await File.ReadAllTextAsync(path);
        await File.WriteAllTextAsync(path, whole[..(whole.Length / 2)]);

        var read = await Store().ReadAsync(Id("sample"), "1.0.0", root);

        Assert.False(read.IsSuccess);
        Assert.Null(read.Value);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.PackageConfigurationCorrupt);

        // Left where it is. Moved aside, the next read would report "missing" and repair
        // would lose the difference between a file it might recover and one that is gone.
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task A_root_that_is_not_a_resolvable_versioned_root_is_refused_by_both_calls()
    {
        // Relative and drive-relative roots are completed from the process's working
        // directory, which this application does not own: the file would be written in one
        // place and looked for in another depending on how the process was started. Refused
        // rather than resolved, because this is the call that creates a file inside a
        // directory the caller names.
        var relative = Path.Combine("packages", "sample", "1.0.0");
        var driveRelative = $"{Path.DirectorySeparatorChar}{relative}";
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "80" };

        foreach (var root in new[] { relative, driveRelative })
        {
            var write = await Store().WriteAsync(Configuration("1.0.0", values), root);
            var read = await Store().ReadAsync(Id("sample"), "1.0.0", root);

            Assert.False(write.IsSuccess);
            Assert.False(read.IsSuccess);
            Assert.Contains(write.Problems, p => p.Code == ProblemCodes.PackageConfigurationPathOutsideRoot);
            Assert.Contains(read.Problems, p => p.Code == ProblemCodes.PackageConfigurationPathOutsideRoot);
        }

        // Nothing was created anywhere the test can see.
        Assert.Empty(Directory.GetFiles(_directory.Path));
    }

    [Fact]
    public async Task Two_versions_of_one_package_keep_independent_values()
    {
        // `03`'s isolation at the configuration level, and the reason CR-5 puts the file
        // inside the root. One shared file would mean changing the newer version's port
        // silently changes the older one's, and the user would discover it by starting a
        // Package that refuses to bind.
        var first = Root("8.3");
        var second = Root("8.3.14");

        await Store().WriteAsync(
            Configuration("8.3", new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "8080" }),
            first);

        await Store().WriteAsync(
            Configuration("8.3.14", new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "9090" }),
            second);

        var older = await Store().ReadAsync(Id("sample"), "8.3", first);
        var newer = await Store().ReadAsync(Id("sample"), "8.3.14", second);

        Assert.Equal("8080", older.Value!.Values["port"]);
        Assert.Equal("9090", newer.Value!.Values["port"]);
        Assert.Single(Directory.GetFiles(first));
        Assert.Single(Directory.GetFiles(second));
    }

    [Fact]
    public async Task Two_packages_never_reach_each_others_values()
    {
        // `05`'s acceptance criterion in its own words: changes to one Package do not affect
        // unrelated Packages. The property is held by the layout and not by caller
        // discipline — each Package's file is inside its own root — so what is checked is
        // that neither write is visible from the other's root, in either direction.
        var sample = Root("1.0.0");
        var other = Root("1.0.0", packageId: "other");

        await Store().WriteAsync(
            Configuration("1.0.0", new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "8080" }),
            sample);

        await Store().WriteAsync(
            Configuration(
                "1.0.0",
                new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "3306" },
                packageId: "other"),
            other);

        var read = await Store().ReadAsync(Id("sample"), "1.0.0", sample);
        var readOther = await Store().ReadAsync(Id("other"), "1.0.0", other);

        Assert.Equal("8080", read.Value!.Values["port"]);
        Assert.Equal("3306", readOther.Value!.Values["port"]);

        // And the identity written inside the file refuses the one mix-up the layout
        // cannot: a root asked for under another Package's name is reported, not answered.
        var crossed = await Store().ReadAsync(Id("other"), "1.0.0", sample);

        Assert.False(crossed.IsSuccess);
        Assert.Contains(crossed.Problems, p => p.Code == ProblemCodes.PackageConfigurationIdentityMismatch);
    }

    [Fact]
    public async Task A_file_from_a_later_build_is_refused_rather_than_read_under_this_builds_meaning()
    {
        // `14` §10.6 requires configuration to carry a version marker so that a file written
        // by one build can be recognized by another. Recognized and then guessed at, a key
        // whose meaning moved would be substituted anyway — and that arrives as a Package
        // running on the wrong port, which nobody traces back to a file they never opened.
        var root = Root("1.0.0");

        await Store().WriteAsync(
            Configuration("1.0.0", new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "80" }),
            root);

        var path = OnlyFileIn(root);

        await File.WriteAllTextAsync(path, """
            {
              "schemaVersion": 99,
              "packageId": "sample",
              "version": "1.0.0",
              "declarationRevision": "1",
              "values": { "port": "80" }
            }
            """);

        var read = await Store().ReadAsync(Id("sample"), "1.0.0", root);

        Assert.False(read.IsSuccess);
        Assert.Null(read.Value);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.PackageConfigurationUnsupportedVersion);

        // Left in place, like every other file this store refuses. The newer build that
        // wrote it is the one that has to read it again.
        Assert.True(File.Exists(path));
    }

    [Fact]
    public async Task A_setting_a_hand_edit_emptied_is_reported_rather_than_rendered_as_a_blank()
    {
        // The file is edited by hand (CR-5), so a value can lose its right-hand side. Read
        // as a setting, it would substitute nothing into the technology's own configuration
        // file — the setting would appear present and would not be in force, which is the
        // failure CR-25 refuses for a carried-over key and refuses here for the same reason.
        var root = Root("1.0.0");

        await Store().WriteAsync(
            Configuration("1.0.0", new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "80" }),
            root);

        var path = OnlyFileIn(root);

        await File.WriteAllTextAsync(path, """
            {
              "schemaVersion": 1,
              "packageId": "sample",
              "version": "1.0.0",
              "declarationRevision": "1",
              "values": { "port": null }
            }
            """);

        var read = await Store().ReadAsync(Id("sample"), "1.0.0", root);

        Assert.False(read.IsSuccess);
        Assert.Null(read.Value);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.PackageConfigurationCorrupt);
    }

    [Fact]
    public async Task The_declaration_revision_round_trips_and_a_caller_can_see_it_differs_from_what_it_expected()
    {
        // The contract takes no expected revision, so the store does not judge: it carries
        // the stored value back and the caller compares. That is deliberate — only the
        // caller knows which declaration it is about to render from, and a store that
        // refused a mismatch would make an installation unreadable at exactly the moment a
        // shipped declaration changed.
        var root = Root("1.0.0");
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "80" };

        await Store().WriteAsync(Configuration("1.0.0", values, declarationRevision: "3"), root);

        var read = await Store().ReadAsync(Id("sample"), "1.0.0", root);

        Assert.True(read.IsSuccess);
        Assert.Equal("3", read.Value!.DeclarationRevision);
        Assert.NotEqual("4", read.Value!.DeclarationRevision);
    }

    [Fact]
    public async Task A_file_describing_another_installation_is_reported_rather_than_used()
    {
        // A root copied instead of installed carries the original's file. Read as this
        // version's own, it would apply one version's port to another — arriving as a
        // Package running on the wrong port rather than as anything reported.
        var root = Root("1.0.0");
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "8080" };

        await Store().WriteAsync(Configuration("1.0.0", values), root);

        var read = await Store().ReadAsync(Id("sample"), "2.0.0", root);

        Assert.False(read.IsSuccess);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.PackageConfigurationIdentityMismatch);
    }

    [Fact]
    public async Task Writing_twice_leaves_exactly_one_valid_file_and_no_temporary()
    {
        // The temporary file is how the write stays atomic; one left behind inside the
        // versioned root would be captured by the next restore point and put back later as
        // a file nothing accounts for. And the second write must replace the first
        // completely: a shorter document written over a longer one leaves a tail behind,
        // which parses as neither.
        var root = Root("1.0.0");

        await Store().WriteAsync(
            Configuration(
                "1.0.0",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["port"] = "8080",
                    ["dataDir"] = AwkwardValue,
                    ["extra"] = "a value long enough to make the first document the larger one",
                }),
            root);

        await Store().WriteAsync(
            Configuration("1.0.0", new Dictionary<string, string>(StringComparer.Ordinal) { ["port"] = "80" }),
            root);

        Assert.Single(Directory.GetFiles(root));
        Assert.Empty(Directory.GetFiles(root, "*.tmp"));

        var read = await Store().ReadAsync(Id("sample"), "1.0.0", root);

        Assert.True(read.IsSuccess);
        Assert.Equal("80", read.Value!.Values["port"]);
        Assert.False(read.Value!.Values.ContainsKey("extra"));
    }
}
