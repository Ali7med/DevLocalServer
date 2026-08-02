using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Repository;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Repository;

/// <summary>
/// The Repository Definitions, against real files in a temporary directory.
/// </summary>
/// <remarks>
/// <para>
/// Driven through the file system rather than through a stub, because every guarantee
/// under test is about a file: that an absent one is a first run, that an unparseable one
/// stays where the user left it, and that what one instance writes another instance reads.
/// A stubbed store would agree with itself about all three.
/// </para>
/// <para>
/// No path is written down here. Everything is rooted in a temporary directory created per
/// test, so nothing depends on which machine the suite runs on.
/// </para>
/// </remarks>
public sealed class RepositoryDefinitionStoreTests
{
    /// <summary>A store over the configuration directory of the given paths.</summary>
    private static JsonRepositoryDefinitionStore CreateStore(IAppPaths paths) =>
        new(paths, NullLogger<JsonRepositoryDefinitionStore>.Instance);

    /// <summary>The definitions file, wherever the paths put it.</summary>
    private static string DefinitionsFile(IAppPaths paths) =>
        Path.Combine(paths.ConfigurationDirectory, JsonRepositoryDefinitionStore.FileName);

    [Fact]
    public async Task First_run_with_no_file_answers_with_the_shipped_defaults()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var store = CreateStore(paths);

        var result = await store.ReadAsync();

        // A missing file is a machine nobody has configured yet, not a damaged
        // installation. A problem attached here would tell every new user on their first
        // launch that something had gone wrong.
        Assert.True(result.IsSuccess);
        Assert.Empty(result.Problems);
        Assert.Equal(2, result.Value!.Count);
    }

    [Fact]
    public async Task The_defaults_put_the_cache_before_the_official_repository()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var store = CreateStore(paths);

        var result = await store.ReadAsync();

        // Section 12.6: a previously retrieved artifact is reused rather than fetched
        // again. Reversed, every install would go to the network on a machine that already
        // held the file — and nothing would fail, so nothing would say so.
        Assert.Equal(RepositoryKind.LocalCache, result.Value![0].Kind);
        Assert.Equal(RepositoryKind.Official, result.Value[1].Kind);
    }

    [Fact]
    public async Task The_default_cache_directory_comes_from_the_application_paths()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var store = CreateStore(paths);

        var result = await store.ReadAsync();
        var cache = result.Value!.Single(definition => definition.Kind == RepositoryKind.LocalCache);

        Assert.Equal(paths.DefaultDownloadDirectory, cache.Directory);
    }

    [Fact]
    public async Task The_default_official_repository_carries_no_location()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var store = CreateStore(paths);

        var result = await store.ReadAsync();
        var official = result.Value!.Single(definition => definition.Kind == RepositoryKind.Official);

        // CR-6: each version names its own vendor location inside its declaration. A
        // location configured here would be the application deciding where code comes from.
        Assert.Null(official.Directory);
        Assert.True(official.Enabled);
    }

    [Fact]
    public async Task Reading_does_not_create_the_file()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var store = CreateStore(paths);

        await store.ReadAsync();

        // Answering with defaults is not the same as adopting them. A read that wrote
        // would turn "this machine has never been configured" into "this machine chose the
        // defaults", and the difference is invisible afterwards.
        Assert.False(File.Exists(DefinitionsFile(paths)));
    }

    [Fact]
    public async Task Definitions_round_trip_with_their_order_and_the_cache_directory()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var store = CreateStore(paths);

        // The application's own download directory, because that is the only cache a Local
        // Cache Repository may name (CR-6). Any other folder is now a reported condition,
        // which is the point of the test below it.
        var cacheDirectory = paths.DefaultDownloadDirectory;

        IReadOnlyList<RepositoryDefinition> written =
        [
            new RepositoryDefinition { Id = "official", Kind = RepositoryKind.Official },
            new RepositoryDefinition
            {
                Id = "local-cache",
                Kind = RepositoryKind.LocalCache,
                Directory = cacheDirectory,
            },
        ];

        var write = await store.WriteAsync(written);
        var read = await store.ReadAsync();

        Assert.True(write.IsSuccess);
        Assert.True(read.IsSuccess);

        // Order is data, not a rule in code: it is the order the repositories are
        // consulted in, so a store free to reorder would change which one answers first.
        Assert.Equal(
            new[] { "official", "local-cache" },
            read.Value!.Select(definition => definition.Id).ToArray());

        Assert.Equal(cacheDirectory, read.Value![1].Directory);
    }

    [Fact]
    public async Task A_new_store_over_the_same_directory_reads_what_the_previous_one_wrote()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        IReadOnlyList<RepositoryDefinition> written =
        [
            new RepositoryDefinition
            {
                Id = "local-cache",
                Kind = RepositoryKind.LocalCache,
                Directory = Path.Combine(directory.Path, "cache"),
            },
        ];

        await CreateStore(paths).WriteAsync(written);

        // A second instance is what the next launch of the application is. Anything the
        // first instance held in memory is gone by then.
        var read = await CreateStore(paths).ReadAsync();

        Assert.True(read.IsSuccess);
        Assert.Equal("local-cache", Assert.Single(read.Value!).Id);
    }

    [Fact]
    public async Task Disabling_the_official_repository_survives_a_restart()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        IReadOnlyList<RepositoryDefinition> written =
        [
            new RepositoryDefinition
            {
                Id = "local-cache",
                Kind = RepositoryKind.LocalCache,
                Directory = Path.Combine(directory.Path, "cache"),
            },
            new RepositoryDefinition { Id = "official", Kind = RepositoryKind.Official, Enabled = false },
        ];

        await CreateStore(paths).WriteAsync(written);
        var read = await CreateStore(paths).ReadAsync();

        // The setting that makes offline work possible. A developer on a train switches
        // the official repository off and installs from the cache; if it came back on at
        // the next start, every install would stall on a network that is not there, and
        // the report would blame the network rather than the setting.
        var official = read.Value!.Single(definition => definition.Kind == RepositoryKind.Official);
        Assert.False(official.Enabled);
    }

    [Fact]
    public async Task An_absent_enabled_flag_means_the_repository_is_consulted()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        await WriteFileAsync(paths, """
            { "version": 1, "repositories": [ { "id": "official", "kind": "Official" } ] }
            """);

        var read = await CreateStore(paths).ReadAsync();

        // The file is edited by hand. A user who deletes a line they consider noise must
        // not thereby switch a repository off.
        Assert.True(read.IsSuccess);
        Assert.True(Assert.Single(read.Value!).Enabled);
    }

    [Fact]
    public async Task The_kind_is_written_by_name_so_the_file_stays_hand_editable()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        await CreateStore(paths).WriteAsync(
        [
            new RepositoryDefinition
            {
                Id = "local-cache",
                Kind = RepositoryKind.LocalCache,
                Directory = Path.Combine(directory.Path, "cache"),
            },
        ]);

        var text = await File.ReadAllTextAsync(DefinitionsFile(paths));

        // `10` puts this file in JSON because a human edits it. A numeric kind is
        // unreadable, and it would silently change meaning if the enum were ever reordered.
        Assert.Contains("LocalCache", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_write_leaves_no_temporary_file_behind()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        await CreateStore(paths).WriteAsync(
        [
            new RepositoryDefinition { Id = "official", Kind = RepositoryKind.Official },
        ]);

        Assert.True(File.Exists(DefinitionsFile(paths)));
        Assert.Empty(Directory.GetFiles(paths.ConfigurationDirectory, "*.tmp"));
    }

    [Fact]
    public async Task A_corrupt_file_is_reported_and_defaults_are_not_substituted()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        await WriteFileAsync(paths, "{ this is not json");

        var read = await CreateStore(paths).ReadAsync();

        Assert.False(read.IsSuccess);
        Assert.Null(read.Value);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.RepositoryDefinitionsFileCorrupt);
    }

    [Fact]
    public async Task A_corrupt_file_is_left_exactly_where_the_user_wrote_it()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        const string Content = "{ this is not json";
        await WriteFileAsync(paths, Content);

        await CreateStore(paths).ReadAsync();
        var second = await CreateStore(paths).ReadAsync();

        // Moving it aside — which is right for Application Configuration, whose values are
        // re-chosen in seconds — would mean the next start finds no file, answers with the
        // shipped defaults, and reports nothing. The user's disabled official repository
        // would be back on with no trace of either event.
        Assert.Equal(Content, await File.ReadAllTextAsync(DefinitionsFile(paths)));
        Assert.Empty(Directory.GetFiles(paths.ConfigurationDirectory, "*.bak"));

        // And the condition is still reported on the second read rather than healing
        // itself into a silent success.
        Assert.False(second.IsSuccess);
    }

    [Fact]
    public async Task A_document_with_no_repositories_list_is_reported()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        await WriteFileAsync(paths, """{ "version": 1 }""");

        var read = await CreateStore(paths).ReadAsync();

        // A file that says nothing about which repositories are consulted is a file
        // something truncated, not a user who deliberately defined none.
        Assert.False(read.IsSuccess);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.RepositoryDefinitionsFileCorrupt);
    }

    [Fact]
    public async Task An_unknown_kind_is_reported()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        await WriteFileAsync(paths, """
            { "version": 1, "repositories": [ { "id": "mirror", "kind": "Mirror" } ] }
            """);

        var read = await CreateStore(paths).ReadAsync();

        // `06` closes the set for Version 1. Skipping the entry would silently drop a
        // repository the user believed they had configured.
        Assert.False(read.IsSuccess);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.RepositoryDefinitionsUnknownKind);
    }

    [Fact]
    public async Task A_numeric_kind_is_reported_rather_than_read_as_an_ordinal()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        await WriteFileAsync(paths, """
            { "version": 1, "repositories": [ { "id": "official", "kind": "0" } ] }
            """);

        var read = await CreateStore(paths).ReadAsync();

        // Accepted, it would change meaning the day the enum is reordered — without anyone
        // touching the file.
        Assert.False(read.IsSuccess);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.RepositoryDefinitionsUnknownKind);
    }

    [Fact]
    public async Task A_duplicate_identifier_is_reported()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        await WriteFileAsync(paths, """
            {
              "version": 1,
              "repositories": [
                { "id": "official", "kind": "Official" },
                { "id": "Official", "kind": "Official" }
              ]
            }
            """);

        var read = await CreateStore(paths).ReadAsync();

        // Compared without regard to case: one repository to every human who reads the
        // file, and keeping the first would silently disable the second.
        Assert.False(read.IsSuccess);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.RepositoryDefinitionsDuplicateId);
    }

    [Fact]
    public async Task An_empty_identifier_is_reported()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        await WriteFileAsync(paths, """
            { "version": 1, "repositories": [ { "id": "  ", "kind": "Official" } ] }
            """);

        var read = await CreateStore(paths).ReadAsync();

        // The identifier is what a report names when a repository fails. Generated, it
        // would name something the user cannot find in the file they wrote.
        Assert.False(read.IsSuccess);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.RepositoryDefinitionsIdMissing);
    }

    [Fact]
    public async Task An_official_repository_carrying_a_location_is_reported()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        await WriteFileAsync(paths, """
            {
              "version": 1,
              "repositories": [
                { "id": "official", "kind": "Official", "directory": "somewhere" }
              ]
            }
            """);

        var read = await CreateStore(paths).ReadAsync();

        // CR-6 forbids exactly this: honouring it would put location composition back in
        // the application, which is the application deciding where code comes from.
        Assert.False(read.IsSuccess);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.RepositoryDefinitionsOfficialHasDirectory);
    }

    [Fact]
    public async Task A_local_cache_with_no_directory_is_reported()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        await WriteFileAsync(paths, """
            { "version": 1, "repositories": [ { "id": "local-cache", "kind": "LocalCache" } ] }
            """);

        var read = await CreateStore(paths).ReadAsync();

        // Filled in from IAppPaths, it would send artifacts somewhere the user did not
        // name and look identical to a working cache until they went looking for them.
        Assert.False(read.IsSuccess);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.RepositoryDefinitionsCacheDirectoryMissing);
    }

    [Fact]
    public async Task A_local_cache_pointed_at_another_folder_is_reported_rather_than_ignored()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var elsewhere = Path.Combine(directory.Path, "elsewhere");

        await WriteFileAsync(paths, $$"""
            {
              "version": 1,
              "repositories": [
                { "id": "local-cache", "kind": "LocalCache", "directory": {{Json(elsewhere)}} }
              ]
            }
            """);

        var read = await CreateStore(paths).ReadAsync();

        // The defect this test closes. The value used to be accepted, stored, read back —
        // and never reached the cache, which composes its root from IAppPaths alone. A user
        // who pointed the cache at another folder was silently ignored: every artifact was
        // downloaded again into the folder they thought they had left, nothing failed, and
        // so nothing said anything. §17.4 rule 1 and Rule 12 make that a defect rather than
        // a limitation, and CR-6 gives this build one cache — the application's own
        // download directory — so the answer is to report, not to guess.
        Assert.False(read.IsSuccess);
        Assert.Null(read.Value);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.RepositoryDefinitionsCacheDirectoryUnsupported);
    }

    [Fact]
    public async Task The_report_names_the_definition_and_never_the_file()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        var rejected = await CreateStore(paths).WriteAsync(
        [
            new RepositoryDefinition
            {
                Id = "moved-cache",
                Kind = RepositoryKind.LocalCache,
                Directory = Path.Combine(directory.Path, "elsewhere"),
            },
        ]);

        var problem = Assert.Single(rejected.Problems);

        // The identifier is what the user finds in the file they edited. A report naming
        // repositories.json would tell them which file and not which line, and the file has
        // as many sources in it as they chose to write.
        Assert.Equal("moved-cache", problem.Component);

        // The folder they typed and the only accepted one both go to the log, never to the
        // screen (`11`, §17.3 rule 5): a rejection that does not say what would be accepted
        // is one the user cannot act on.
        Assert.Contains("elsewhere", problem.Detail, StringComparison.Ordinal);
        Assert.Contains(paths.DefaultDownloadDirectory, problem.Detail, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_download_directory_written_differently_is_still_the_download_directory()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        // The same folder, spelled the four ways a person editing JSON by hand actually
        // spells it. Compared as text rather than as paths, every one of these would be
        // rejected — and a rejection of the correct answer is worse than the silence being
        // fixed, because there is nothing the user could change to satisfy it.
        string[] spellings =
        [
            paths.DefaultDownloadDirectory + Path.DirectorySeparatorChar,
            paths.DefaultDownloadDirectory.Replace('\\', '/'),
            paths.DefaultDownloadDirectory.ToUpperInvariant(),
            Path.Combine(paths.DefaultDownloadDirectory, "sub", ".."),
        ];

        foreach (var spelling in spellings)
        {
            var write = await CreateStore(paths).WriteAsync(
            [
                new RepositoryDefinition
                {
                    Id = "local-cache",
                    Kind = RepositoryKind.LocalCache,
                    Directory = spelling,
                },
            ]);

            Assert.True(write.IsSuccess, spelling);
        }
    }

    [Fact]
    public async Task A_cache_directory_that_is_not_a_path_at_all_is_reported_and_never_thrown()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        await WriteFileAsync(paths, """
            {
              "version": 1,
              "repositories": [
                { "id": "local-cache", "kind": "LocalCache", "directory": "C:\\bad|name" }
              ]
            }
            """);

        var read = await CreateStore(paths).ReadAsync();

        // A mistyped folder is a configuration value the user can correct, so it is a
        // reported condition (§17.2 class 1) and not an unhandled defect. Validation runs
        // on the path that reads and the path that writes; letting it throw would take the
        // whole repository list down over one bad character.
        Assert.False(read.IsSuccess);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.RepositoryDefinitionsCacheDirectoryUnsupported);
    }

    [Fact]
    public async Task Writing_a_relocated_cache_is_refused_and_the_stored_file_is_unchanged()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var store = CreateStore(paths);

        await store.WriteAsync(
        [
            new RepositoryDefinition
            {
                Id = "local-cache",
                Kind = RepositoryKind.LocalCache,
                Directory = paths.DefaultDownloadDirectory,
            },
        ]);

        var rejected = await store.WriteAsync(
        [
            new RepositoryDefinition
            {
                Id = "local-cache",
                Kind = RepositoryKind.LocalCache,
                Directory = Path.Combine(directory.Path, "elsewhere"),
            },
        ]);

        var read = await store.ReadAsync();

        // Refused on the way in as well as on the way out, and by the same rule. A store
        // that wrote what it would later refuse to read would produce an installation whose
        // repositories stop resolving at the next start, with the failure appearing nowhere
        // near the change that caused it.
        Assert.False(rejected.IsSuccess);
        Assert.Contains(rejected.Problems, p => p.Code == ProblemCodes.RepositoryDefinitionsCacheDirectoryUnsupported);
        Assert.True(read.IsSuccess);
        Assert.Equal(paths.DefaultDownloadDirectory, Assert.Single(read.Value!).Directory);
    }

    [Fact]
    public async Task A_file_from_a_newer_build_is_reported_as_a_warning_and_still_read()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        await WriteFileAsync(paths, """
            { "version": 99, "repositories": [ { "id": "official", "kind": "Official" } ] }
            """);

        var read = await CreateStore(paths).ReadAsync();

        // Refusing outright would take the repositories away from a user whose only fault
        // was opening this build again after trying a newer one.
        Assert.True(read.IsSuccess);
        Assert.Contains(read.Problems, p => p.Code == ProblemCodes.RepositoryDefinitionsUnsupportedVersion);
        Assert.Equal(ProblemSeverity.Warning, read.Problems[0].Severity);
    }

    [Fact]
    public async Task Writing_an_invalid_set_is_refused_and_the_stored_file_is_unchanged()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var store = CreateStore(paths);

        await store.WriteAsync(
        [
            new RepositoryDefinition { Id = "official", Kind = RepositoryKind.Official },
        ]);

        var rejected = await store.WriteAsync(
        [
            new RepositoryDefinition { Id = "official", Kind = RepositoryKind.Official, Directory = "anywhere" },
        ]);

        var read = await store.ReadAsync();

        // A store that accepted what it would later refuse to read would produce an
        // installation whose repositories stop resolving at the next start, and the
        // failure would appear nowhere near the change that caused it.
        Assert.False(rejected.IsSuccess);
        Assert.Contains(rejected.Problems, p => p.Code == ProblemCodes.RepositoryDefinitionsOfficialHasDirectory);
        Assert.True(read.IsSuccess);
        Assert.Null(Assert.Single(read.Value!).Directory);
    }

    [Fact]
    public async Task Writing_replaces_the_previous_definitions_completely()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var store = CreateStore(paths);

        await store.WriteAsync(
        [
            new RepositoryDefinition
            {
                Id = "local-cache",
                Kind = RepositoryKind.LocalCache,
                Directory = paths.DefaultDownloadDirectory,
            },
            new RepositoryDefinition { Id = "official", Kind = RepositoryKind.Official },
        ]);

        await store.WriteAsync(
        [
            new RepositoryDefinition { Id = "official", Kind = RepositoryKind.Official },
        ]);

        var read = await store.ReadAsync();

        // WriteAsync replaces. A definition that survived a set it was not part of would
        // be a repository nobody could remove.
        Assert.Equal("official", Assert.Single(read.Value!).Id);
    }

    /// <summary>A path as a JSON string literal, with its separators escaped.</summary>
    /// <remarks>
    /// The directory is a temporary one obtained at run time, so it cannot be written into
    /// the JSON by hand — and a Windows path embedded raw would turn every backslash into
    /// an escape sequence and make the document unparseable for a reason that has nothing
    /// to do with what is under test.
    /// </remarks>
    private static string Json(string value) => JsonSerializer.Serialize(value);

    /// <summary>Puts content at the definitions path, creating the directory if needed.</summary>
    private static async Task WriteFileAsync(IAppPaths paths, string content)
    {
        Directory.CreateDirectory(paths.ConfigurationDirectory);
        await File.WriteAllTextAsync(DefinitionsFile(paths), content);
    }
}
