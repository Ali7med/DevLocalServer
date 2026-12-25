using System.Diagnostics;
using System.Formats.Tar;
using System.IO.Compression;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Packages;
using Microsoft.Extensions.Logging.Abstractions;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>
/// Verifies what the step executor does to a real machine, and what it refuses to do.
/// </summary>
/// <remarks>
/// <para>
/// Real files in a real temporary directory, and real processes. Every defect this class
/// guards against — an archive entry written outside its root, a configuration file left
/// half-written, an installer that never exits — is a defect that only exists against a
/// real file system and a real process. A test double would prove the executor's intent
/// and leave its behaviour, which is the entire subject, unexamined.
/// </para>
/// <para>
/// The process tests run only what Windows itself ships, from
/// <see cref="Environment.SystemDirectory"/> read at runtime. Depending on a developer's
/// installed tools would make this suite pass or fail according to whose machine it ran
/// on, and a security test that is skipped on the build server is a security test that
/// does not exist.
/// </para>
/// </remarks>
public sealed class StepExecutorTests : IDisposable
{
    /// <summary>Unix <c>S_IFLNK</c> in the position a zip's external attributes hold it.</summary>
    private const int SymbolicLinkAttributes = 0xA000 << 16;

    private readonly string _scratch =
        Path.Combine(Path.GetTempPath(), "devserver-steps-" + Guid.NewGuid().ToString("N"));

    /// <summary>Creates the scratch directory this test's files live under.</summary>
    public StepExecutorTests() => Directory.CreateDirectory(_scratch);

    /// <inheritdoc />
    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_scratch))
            {
                Directory.Delete(_scratch, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover temp directory is not a test failure.
        }
    }

    [Fact]
    public async Task Extraction_writes_every_entry_inside_the_root()
    {
        var archive = CreateArchive("payload.zip", ("bin/tool.txt", "tool"), ("readme.txt", "readme"));
        var root = Path.Combine(_scratch, "root");

        var result = await Executor().ExecuteAsync(ExtractStep(archive, root, strip: 0));

        Assert.True(result.IsSuccess);
        Assert.Equal("tool", await File.ReadAllTextAsync(Path.Combine(root, "bin", "tool.txt")));
        Assert.Equal("readme", await File.ReadAllTextAsync(Path.Combine(root, "readme.txt")));
    }

    [Theory]
    [InlineData("a.txt", false)]
    [InlineData("b.txt", true)]
    public async Task An_extraction_that_meets_a_file_in_use_says_whether_it_had_written_anything(string inUse, bool hasWritten)
    {
        var archive = CreateArchive("payload.zip", ("a.txt", "new"), ("b.txt", "new"));
        var root = Directory.CreateDirectory(Path.Combine(_scratch, "root")).FullName;
        await File.WriteAllTextAsync(Path.Combine(root, "a.txt"), "old");
        await File.WriteAllTextAsync(Path.Combine(root, "b.txt"), "old");
        OperationResult result;

        await using (new FileStream(Path.Combine(root, inUse), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            result = await Executor().ExecuteAsync(ExtractStep(archive, root, strip: 0));
        }

        Assert.Equal(ProblemCodes.StepExtractFailed, Only(result).Code);
        Assert.Equal(hasWritten, result.IsPartial);
        Assert.Equal(hasWritten ? "new" : "old", await File.ReadAllTextAsync(Path.Combine(root, "a.txt")));
    }

    [Fact]
    public async Task An_archive_entry_that_climbs_out_of_the_root_is_refused_and_writes_nothing_outside()
    {
        // Zip Slip. An entry name is data an attacker chooses, and this one resolves into
        // the scratch directory's parent — in a real installation, anywhere the user can
        // write, including their startup folder. The archive is built here rather than
        // committed because a repository holding a working exploit is a liability, and one
        // whose entry names a build tool might normalize is not a test.
        var archive = CreateArchive("hostile.zip", ("../escaped.txt", "payload"));
        var root = Path.Combine(_scratch, "root");
        var escaped = Path.Combine(_scratch, "escaped.txt");

        var result = await Executor().ExecuteAsync(ExtractStep(archive, root, strip: 0));

        Assert.Equal(ProblemCodes.StepArchiveEntryEscapesRoot, Only(result).Code);
        Assert.False(File.Exists(escaped));
    }

    [Fact]
    public async Task An_archive_entry_with_an_absolute_name_is_refused()
    {
        // The other half of the same defect, and the half a `..` check alone misses:
        // Path.Combine discards the root it was given when the second argument is rooted,
        // so this entry needs no traversal characters at all to land outside.
        var target = Path.Combine(_scratch, "absolute.txt");
        var archive = CreateArchive("rooted.zip", (target.Replace('\\', '/'), "payload"));
        var root = Path.Combine(_scratch, "root");

        var result = await Executor().ExecuteAsync(ExtractStep(archive, root, strip: 0));

        Assert.Equal(ProblemCodes.StepArchiveEntryEscapesRoot, Only(result).Code);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task An_archive_entry_that_is_a_link_is_refused()
    {
        // A link entry escapes without a single suspicious character in its name: extract
        // it and the root now contains a door to somewhere else, which every later entry
        // written beneath it goes through.
        var archive = CreateArchiveWithLink("linked.zip", "bin/passwd");
        var root = Path.Combine(_scratch, "root");

        var result = await Executor().ExecuteAsync(ExtractStep(archive, root, strip: 0));

        Assert.Equal(ProblemCodes.StepArchiveEntryEscapesRoot, Only(result).Code);
    }

    [Fact]
    public async Task A_tar_packed_with_gzip_is_unpacked_like_a_zip()
    {
        // Longer than the hundred letters a plain tar entry has room for.
        var deep = $"part/lib/{new string('d', 90)}/{new string('f', 90)}.txt";
        var archive = CreateTar("payload.tar.gz", ("wrap/part/bin/tool.txt", TarEntryType.RegularFile, "tool"),
            ("wrap/part/docs/", TarEntryType.Directory, ""), ("wrap/part/docs/much.txt", TarEntryType.RegularFile, "docs"),
            ("wrap/" + deep, TarEntryType.RegularFile, "deep"));
        var root = Path.Combine(_scratch, "root");
        Directory.CreateDirectory(Path.Combine(root, "bin"));
        await File.WriteAllTextAsync(Path.Combine(root, "bin", "tool.txt"), "an older and longer one");

        var step = ExtractStep(archive, root, strip: 2);
        var result = await Executor().ExecuteAsync(
            step with { Parameters = new Dictionary<string, string>(step.Parameters) { ["skip"] = "docs" } });

        Assert.True(result.IsSuccess);
        Assert.Equal("tool", await File.ReadAllTextAsync(Path.Combine(root, "bin", "tool.txt")));
        Assert.Equal("deep", await File.ReadAllTextAsync(Path.Combine(root, deep["part/".Length..].Replace('/', '\\'))));
        Assert.False(Directory.Exists(Path.Combine(root, "docs")));
    }

    [Theory]
    [InlineData("../escaped.txt", TarEntryType.RegularFile)]
    [InlineData("C:/escaped.txt", TarEntryType.RegularFile)]
    [InlineData("bin/link", TarEntryType.SymbolicLink)]
    [InlineData("bin/hard", TarEntryType.HardLink)]
    public async Task What_a_zip_may_not_hold_a_tar_may_not_either(string name, TarEntryType type)
    {
        var archive = CreateTar("hostile.tar.gz", (name, type, "payload"));

        var result = await Executor().ExecuteAsync(ExtractStep(archive, Path.Combine(_scratch, "root"), strip: 0));

        Assert.Equal(ProblemCodes.StepArchiveEntryEscapesRoot, Only(result).Code);
        Assert.False(File.Exists(Path.Combine(_scratch, "escaped.txt")));
    }

    [Fact]
    public async Task A_tar_that_is_cut_off_is_reported()
    {
        var archive = CreateTar("cut.tar.gz", ("tool.txt", TarEntryType.RegularFile, string.Concat(Enumerable.Range(0, 5000))));
        var bytes = await File.ReadAllBytesAsync(archive);
        await File.WriteAllBytesAsync(archive, bytes[..(bytes.Length / 2)]);

        var result = await Executor().ExecuteAsync(ExtractStep(archive, Path.Combine(_scratch, "root"), strip: 0));

        Assert.Equal(ProblemCodes.StepArchiveUnreadable, Only(result).Code);
    }

    private string CreateTar(string name, params (string Entry, TarEntryType Type, string Content)[] entries)
    {
        var path = Path.Combine(_scratch, name);

        using var packed = new GZipStream(File.Create(path), CompressionLevel.Fastest);
        using var tar = new TarWriter(packed, TarEntryFormat.Pax);

        foreach (var (entryName, type, content) in entries)
        {
            var entry = new PaxTarEntry(type, entryName);

            if (type is TarEntryType.RegularFile)
            {
                entry.DataStream = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(content));
            }
            else if (type is TarEntryType.SymbolicLink or TarEntryType.HardLink)
            {
                entry.LinkName = "../../elsewhere";
            }

            tar.WriteEntry(entry);
        }

        return path;
    }

    [Fact]
    public async Task Strip_drops_the_wrapper_directory_the_declaration_named()
    {
        // The MariaDB archive unpacks inside `mariadb-11.4.4-winx64/`, and every path the
        // declaration resolves is relative to the root. Without strip, every one of them
        // would have to spell a directory name that changes with each release.
        var archive = CreateArchive(
            "wrapped.zip",
            ("mariadb-11.4.4-winx64/bin/server.txt", "server"),
            ("mariadb-11.4.4-winx64/my.ini", "config"));

        var root = Path.Combine(_scratch, "root");

        var result = await Executor().ExecuteAsync(ExtractStep(archive, root, strip: 1));

        Assert.True(result.IsSuccess);
        Assert.True(File.Exists(Path.Combine(root, "bin", "server.txt")));
        Assert.True(File.Exists(Path.Combine(root, "my.ini")));
        Assert.False(Directory.Exists(Path.Combine(root, "mariadb-11.4.4-winx64")));
    }

    [Fact]
    public async Task A_folder_the_declaration_leaves_out_stays_in_the_archive()
    {
        // A database vendor packs a second program, nine times its size, into the same archive.
        var archive = CreateArchive(
            "packed.zip",
            ("pgsql/bin/server.txt", "server"),
            ("pgsql/Admin Tool/tool.txt", "tool"),
            ("pgsql/Admin Tool notes.txt", "kept"));

        var root = Path.Combine(_scratch, "root");
        var step = ExtractStep(archive, root, strip: 1);

        var result = await Executor().ExecuteAsync(step with
        {
            Parameters = new Dictionary<string, string>(step.Parameters) { ["skip"] = "Admin Tool|doc" },
        });

        Assert.True(result.IsSuccess);
        Assert.True(File.Exists(Path.Combine(root, "bin", "server.txt")));
        Assert.False(Directory.Exists(Path.Combine(root, "Admin Tool")));
        Assert.True(File.Exists(Path.Combine(root, "Admin Tool notes.txt")));
    }

    [Fact]
    public async Task Placing_the_artifact_copies_it_into_the_root_and_runs_nothing()
    {
        // The seventh kind, for a tool that ships as one already-runnable file. What makes
        // it safe is the negative: the artifact is copied and never started. The file
        // written here is not a program, so a step that tried to run it would have failed
        // with a start error — success is evidence that nothing was launched rather than
        // merely an absence of evidence that something was.
        var artifact = Path.Combine(_scratch, "downloaded.bin");
        await File.WriteAllTextAsync(artifact, "#!/usr/bin/env php");

        var root = Path.Combine(_scratch, "root");

        var result = await Executor().ExecuteAsync(Step(
            "placeArtifact",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = root,
                ["artifact"] = artifact,
                ["target"] = Path.Combine(root, "composer.phar"),
            }));

        Assert.True(result.IsSuccess);
        Assert.Equal("#!/usr/bin/env php", await File.ReadAllTextAsync(Path.Combine(root, "composer.phar")));

        // And the artifact stays where the retrieval left it: it is cached content, and a
        // step that moved it would empty the cache as a side effect of installing.
        Assert.True(File.Exists(artifact));
    }

    [Theory]
    [InlineData("tool-*.dll", 1, true)]
    [InlineData("tool-*.dll", 2, false)]
    [InlineData("other-*.dll", 1, false)]
    public async Task One_file_is_taken_out_of_an_archive_when_it_is_the_only_one_of_its_name(string entry, int files, bool works)
    {
        var artifact = Path.Combine(_scratch, "downloaded.zip");

        using (var archive = System.IO.Compression.ZipFile.Open(artifact, System.IO.Compression.ZipArchiveMode.Create))
        {
            await using (var readme = new StreamWriter(archive.CreateEntry("README.md").Open()))
            {
                await readme.WriteAsync("read me");
            }

            for (var number = 1; number <= files; number++)
            {
                await using var file = new StreamWriter(archive.CreateEntry($"../folder/tool-{number}.0.dll").Open());
                await file.WriteAsync("library");
            }
        }

        var root = Path.Combine(_scratch, "root");
        var target = Path.Combine(root, "ext", "tool.dll");
        var result = await Executor().ExecuteAsync(Step(
            "placeArtifact",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = root, ["artifact"] = artifact, ["target"] = target, ["entry"] = entry,
            }));

        Assert.Equal(works, result.IsSuccess);
        Assert.Equal(works, File.Exists(target));

        // Its folder in the archive decides nothing.
        Assert.False(Directory.Exists(Path.Combine(_scratch, "folder")));

        if (works)
        {
            Assert.Equal("library", await File.ReadAllTextAsync(target));
        }
        else
        {
            Assert.Equal(ProblemCodes.StepArchiveUnreadable, Assert.Single(result.Problems).Code);
        }
    }

    [Fact]
    public async Task Placing_the_artifact_over_an_existing_file_succeeds()
    {
        // Repair exists for an installation whose file is damaged. A copy that refused an
        // existing destination would fail on exactly the installations that need it.
        var artifact = Path.Combine(_scratch, "downloaded.bin");
        await File.WriteAllTextAsync(artifact, "good");

        var root = Path.Combine(_scratch, "root");
        Directory.CreateDirectory(root);
        await File.WriteAllTextAsync(Path.Combine(root, "composer.phar"), "damaged");

        var step = Step(
            "placeArtifact",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = root,
                ["artifact"] = artifact,
                ["target"] = Path.Combine(root, "composer.phar"),
            });

        Assert.True((await Executor().ExecuteAsync(step)).IsSuccess);
        Assert.Equal("good", await File.ReadAllTextAsync(Path.Combine(root, "composer.phar")));
    }

    [Fact]
    public async Task Placing_the_artifact_outside_the_root_is_refused_and_writes_nothing()
    {
        // The validator already refuses a rooted or escaping target in the declaration's
        // text. This is the runtime half: the validator checks text, and only this checks
        // where the bytes would actually land. Without it, a step that copies rather than
        // executes could still drop a verified-but-arbitrary file anywhere the user can
        // write — a startup folder, for instance.
        var artifact = Path.Combine(_scratch, "downloaded.bin");
        await File.WriteAllTextAsync(artifact, "payload");

        var root = Path.Combine(_scratch, "root");
        var outside = Path.Combine(_scratch, "elsewhere", "composer.phar");

        var result = await Executor().ExecuteAsync(Step(
            "placeArtifact",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = root,
                ["artifact"] = artifact,
                ["target"] = outside,
            }));

        Assert.Equal(ProblemCodes.StepPathOutsideRoot, Only(result).Code);
        Assert.False(File.Exists(outside));
    }

    [Fact]
    public async Task Placing_an_artifact_that_is_not_on_disk_is_reported_rather_than_creating_an_empty_file()
    {
        // An empty composer.phar is worse than none: the tool appears installed, the
        // Package's state says so, and the failure surfaces the first time the developer
        // runs it — with a message from PHP about a corrupt archive rather than from this
        // application about a retrieval that did not happen.
        var root = Path.Combine(_scratch, "root");
        var target = Path.Combine(root, "composer.phar");

        var result = await Executor().ExecuteAsync(Step(
            "placeArtifact",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = root,
                ["artifact"] = Path.Combine(_scratch, "never-retrieved.bin"),
                ["target"] = target,
            }));

        Assert.Equal(ProblemCodes.StepArtifactMissing, Only(result).Code);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task Ensuring_a_directory_twice_succeeds_both_times()
    {
        // Install, update and repair all run this step. A second run that failed because
        // the directory already existed would make repair impossible on exactly the
        // installations that need it.
        var root = Path.Combine(_scratch, "root");
        var target = Path.Combine(root, "data");
        var step = Step(
            "ensureDirectory",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = root,
                ["path"] = target,
            });

        var executor = Executor();

        Assert.True((await executor.ExecuteAsync(step)).IsSuccess);
        Assert.True((await executor.ExecuteAsync(step)).IsSuccess);
        Assert.True(Directory.Exists(target));
    }

    [Fact]
    public async Task Ensuring_a_directory_outside_the_root_is_refused()
    {
        var root = Path.Combine(_scratch, "root");
        var outside = Path.Combine(_scratch, "elsewhere");

        var result = await Executor().ExecuteAsync(Step(
            "ensureDirectory",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = root,
                ["path"] = outside,
            }));

        Assert.Equal(ProblemCodes.StepPathOutsideRoot, Only(result).Code);
        Assert.False(Directory.Exists(outside));
    }

    [Fact]
    public async Task Rendering_substitutes_the_declared_values_and_leaves_everything_else_alone()
    {
        var root = Path.Combine(_scratch, "root");
        var target = Path.Combine(root, "my.ini");

        var result = await Executor(("my.ini.template", "datadir = \"{dataDir}\"\nport = {port}\nbind = 127.0.0.1\n"))
            .ExecuteAsync(Step(
                "renderTemplate",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["root"] = root,
                    ["template"] = "my.ini.template",
                    ["target"] = target,
                    ["values.dataDir"] = Path.Combine(_scratch, "data"),
                    ["values.port"] = "3307",
                }));

        Assert.True(result.IsSuccess);

        var written = await File.ReadAllTextAsync(target);

        Assert.Contains("port = 3307", written, StringComparison.Ordinal);
        Assert.Contains("bind = 127.0.0.1", written, StringComparison.Ordinal);
        Assert.DoesNotContain("{", written, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rendering_writes_no_file_at_all_when_a_placeholder_resolves_to_nothing()
    {
        // The failure this prevents is silent and arrives late. A literal `{dataDir}`
        // written into my.ini produces a database that will not start, with a message
        // pointing at a configuration file instead of at the step that wrote it — and the
        // operation that caused it reported success half an hour earlier.
        var root = Path.Combine(_scratch, "root");
        var target = Path.Combine(root, "my.ini");

        var result = await Executor(("my.ini.template", "datadir = \"{dataDir}\"\nport = {port}\n"))
            .ExecuteAsync(Step(
                "renderTemplate",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["root"] = root,
                    ["template"] = "my.ini.template",
                    ["target"] = target,
                    ["values.port"] = "3307",
                }));

        var problem = Only(result);

        Assert.Equal(ProblemCodes.StepTemplatePlaceholderUnresolved, problem.Code);
        Assert.Contains("dataDir", problem.Detail ?? string.Empty, StringComparison.Ordinal);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task Rendering_a_template_that_is_not_shipped_is_reported()
    {
        var root = Path.Combine(_scratch, "root");

        var result = await Executor().ExecuteAsync(Step(
            "renderTemplate",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = root,
                ["template"] = "absent.template",
                ["target"] = Path.Combine(root, "php.ini"),
            }));

        Assert.Equal(ProblemCodes.StepTemplateMissing, Only(result).Code);
    }

    [Fact]
    public async Task Rendering_to_a_target_outside_the_root_is_refused()
    {
        var root = Path.Combine(_scratch, "root");
        var target = Path.Combine(_scratch, "elsewhere", "php.ini");

        var result = await Executor(("php.ini.template", "extension_dir = \"{extensionDir}\"\n"))
            .ExecuteAsync(Step(
                "renderTemplate",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["root"] = root,
                    ["template"] = "php.ini.template",
                    ["target"] = target,
                    ["values.extensionDir"] = Path.Combine(root, "ext"),
                }));

        Assert.Equal(ProblemCodes.StepPathOutsideRoot, Only(result).Code);
        Assert.False(File.Exists(target));
    }

    [Fact]
    public async Task Invoking_a_process_that_exits_zero_succeeds()
    {
        var result = await Executor().ExecuteAsync(Step(
            "invoke",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = Environment.SystemDirectory,
                ["executable"] = "cmd.exe",
            },
            ["/c", "exit", "0"]));

        Assert.True(result.IsSuccess);
    }

    [Theory]
    [InlineData("a folder", true)]
    [InlineData("a file", true)]
    [InlineData("neither", false)]
    public async Task A_step_whose_work_is_already_there_is_not_run(string found, bool skipped)
    {
        using var temporary = new TemporaryDirectory();
        var marker = temporary.File("data");

        if (found == "a folder")
        {
            Directory.CreateDirectory(marker);
        }
        else if (found == "a file")
        {
            await File.WriteAllTextAsync(marker, "the user's");
        }

        // Fails when it runs, so success means that it did not.
        var result = await Executor().ExecuteAsync(Step(
            "invoke",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = Environment.SystemDirectory,
                ["executable"] = "cmd.exe",
                ["unless"] = marker,
            },
            ["/c", "exit", "3"]));

        Assert.Equal(skipped, result.IsSuccess);
    }

    [Fact]
    public async Task A_non_zero_exit_code_fails_the_step_and_appears_only_in_the_developer_facing_detail()
    {
        // A vendor's exit code is a number from someone else's numbering scheme. `11`
        // forbids surfacing it to the user, and the Problem code is what the presentation
        // layer localizes — so the code must be stable text and the number must be in the
        // detail, which reaches the log alone.
        var result = await Executor().ExecuteAsync(Step(
            "invoke",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = Environment.SystemDirectory,
                ["executable"] = "cmd.exe",
            },
            ["/c", "exit", "3"]));

        var problem = Only(result);

        Assert.Equal(ProblemCodes.StepProcessExitCode, problem.Code);
        Assert.DoesNotContain("3", problem.Code, StringComparison.Ordinal);
        Assert.Contains("code 3", problem.Detail ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Invoking_an_executable_outside_the_package_root_is_refused()
    {
        // §3.5 rule 1 confines invoke to the package's own installed root. The validator
        // already rejects a declaration that escapes; this proves the runtime check is
        // there too, because the validator checks text and only this checks the path the
        // process would actually be started from.
        var root = Path.Combine(_scratch, "root");
        Directory.CreateDirectory(root);

        var result = await Executor().ExecuteAsync(Step(
            "invoke",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = root,
                ["executable"] = Path.Combine(Environment.SystemDirectory, "cmd.exe"),
            },
            ["/c", "exit", "0"]));

        Assert.Equal(ProblemCodes.StepPathOutsideRoot, Only(result).Code);
    }

    [Fact]
    public async Task A_process_that_outlives_its_timeout_is_stopped_and_reported_as_a_timeout()
    {
        // The bound §15.3 rule 4 requires. Without it a vendor installer waiting on a
        // dialog nobody can see holds the operation open forever, and the user is left
        // with a progress indicator that will never move.
        var step = Step(
            "invoke",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = Environment.SystemDirectory,
                ["executable"] = "ping.exe",
            },
            ["-n", "30", "127.0.0.1"],
            TimeSpan.FromSeconds(1));

        var clock = Stopwatch.StartNew();
        var result = await Executor().ExecuteAsync(step);
        clock.Stop();

        Assert.Equal(ProblemCodes.StepProcessTimedOut, Only(result).Code);

        // The process would have run for roughly thirty seconds. Returning promptly is
        // half the requirement: a timeout that reports correctly after waiting for the
        // process anyway has bounded nothing.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"took {clock.Elapsed}");
    }

    [Fact]
    public async Task A_process_that_writes_far_more_than_a_pipe_holds_does_not_deadlock()
    {
        // A redirected pipe holds a few kilobytes. A parent that waits for exit before
        // reading never drains it, the child blocks writing and never exits, and the step
        // burns its entire timeout — on every tool verbose enough to be worth logging.
        var noisy = Path.Combine(_scratch, "noisy.txt");
        await File.WriteAllTextAsync(noisy, string.Concat(Enumerable.Repeat(new string('x', 512) + "\n", 2000)));

        var result = await Executor().ExecuteAsync(Step(
            "invoke",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = Environment.SystemDirectory,
                ["executable"] = "cmd.exe",
            },
            ["/c", "type", noisy],
            TimeSpan.FromSeconds(60)));

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task A_kind_this_build_does_not_implement_is_a_reported_failure()
    {
        // The set of kinds is closed (`17` §3.5). An executor that shrugged at an
        // unrecognized kind would install a Package while omitting a step the declaration
        // said it needed, and would report that installation as complete.
        var result = await Executor().ExecuteAsync(Step(
            "runScript",
            new Dictionary<string, string>(StringComparer.Ordinal)));

        var problem = Only(result);

        Assert.Equal(ProblemCodes.StepUnknownKind, problem.Code);
        Assert.Contains("runScript", problem.Detail ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Defining_a_service_records_it_and_starts_nothing()
    {
        // The executable here is a text file, not a program. Windows cannot start it, so a
        // step that tried would have failed with a start error — success is therefore
        // evidence that nothing was launched, not merely an absence of evidence that
        // something was. The Service Manager arrives in Phase 3 (§6.13); until then
        // starting a service would be this layer deciding something no workflow asked for.
        var root = Path.Combine(_scratch, "root");
        var executable = Path.Combine(root, "bin", "server.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
        await File.WriteAllTextAsync(executable, "this is not a program");

        var executor = Executor();

        var result = await executor.ExecuteAsync(Step(
            "defineService",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = root,
                ["executable"] = "bin/server.exe",
                ["readiness.kind"] = "port",
                ["readiness.port"] = "3307",
                ["readiness.timeout"] = "00:00:30",
            },
            [$"--defaults-file={Path.Combine(root, "my.ini")}"]));

        Assert.True(result.IsSuccess);

        var definition = Assert.Single(executor.DefinedServices);

        Assert.Equal(executable, definition.Executable);
        Assert.Equal("port", definition.ReadinessKind);
        Assert.Equal("3307", definition.ReadinessPort);
        Assert.Equal(TimeSpan.FromSeconds(30), definition.ReadinessTimeout);
        Assert.Single(definition.Arguments);
    }

    [Fact]
    public async Task A_defined_service_carries_its_declared_environment_into_the_definition()
    {
        // CR-42. The environment map arrives under the environment prefix, the same shape
        // renderTemplate's values do, and is reassembled onto the recorded definition so the
        // workflow that registers can reach the child the one variable that decides whether it
        // recycles itself out of existence. Recorded, not applied: this starts nothing.
        var root = Path.Combine(_scratch, "root");
        var executable = Path.Combine(root, "bin", "server.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
        await File.WriteAllTextAsync(executable, "this is not a program");

        var executor = Executor();

        var result = await executor.ExecuteAsync(Step(
            "defineService",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = root,
                ["executable"] = "bin/server.exe",
                ["readiness.kind"] = "processAlive",
                ["environment.PHP_FCGI_MAX_REQUESTS"] = "0",
                ["environment.WORKER_ADDRESS"] = "127.0.0.1:9000",
            }));

        Assert.True(result.IsSuccess);

        var definition = Assert.Single(executor.DefinedServices);

        Assert.Equal("0", definition.Environment["PHP_FCGI_MAX_REQUESTS"]);
        Assert.Equal("127.0.0.1:9000", definition.Environment["WORKER_ADDRESS"]);
    }

    [Fact]
    public async Task Defining_a_service_on_a_port_with_no_port_is_refused()
    {
        // A port readiness check with no port observes nothing, and would report every
        // service ready the instant it was defined.
        var root = Path.Combine(_scratch, "root");
        var executable = Path.Combine(root, "bin", "server.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
        await File.WriteAllTextAsync(executable, "this is not a program");

        var executor = Executor();

        var result = await executor.ExecuteAsync(Step(
            "defineService",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = root,
                ["executable"] = "bin/server.exe",
                ["readiness.kind"] = "port",
            }));

        Assert.Equal(ProblemCodes.StepServiceDefinitionInvalid, Only(result).Code);
        Assert.Empty(executor.DefinedServices);
    }

    [Fact]
    public async Task A_step_missing_a_parameter_its_kind_requires_is_reported_rather_than_guessed()
    {
        var result = await Executor().ExecuteAsync(Step(
            "extractArchive",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["root"] = Path.Combine(_scratch, "root"),
            }));

        Assert.Equal(ProblemCodes.StepParameterMissing, Only(result).Code);
    }

    /// <summary>Builds an executor over a set of in-memory templates.</summary>
    /// <param name="templates">Template names and their text.</param>
    /// <returns>The executor under test.</returns>
    private static StepExecutor Executor(params (string Name, string Content)[] templates) =>
        new(new ShippedTemplates(templates), NullLogger<StepExecutor>.Instance);

    /// <summary>Builds a resolved step.</summary>
    /// <param name="kind">The step kind.</param>
    /// <param name="parameters">Its resolved parameters.</param>
    /// <param name="arguments">Its resolved arguments, one element each.</param>
    /// <param name="timeout">How long it may take.</param>
    /// <returns>The step to execute.</returns>
    private static ResolvedStep Step(
        string kind,
        Dictionary<string, string> parameters,
        IReadOnlyList<string>? arguments = null,
        TimeSpan? timeout = null) => new()
        {
            Kind = kind,
            Label = kind + "-1",
            Parameters = parameters,
            Arguments = arguments ?? [],
            Timeout = timeout ?? TimeSpan.FromMinutes(1),
        };

    /// <summary>Builds an <c>extractArchive</c> step.</summary>
    /// <param name="archive">The archive to expand.</param>
    /// <param name="root">The only directory it may write into.</param>
    /// <param name="strip">Leading components to drop.</param>
    /// <returns>The step to execute.</returns>
    private static ResolvedStep ExtractStep(string archive, string root, int strip) => Step(
        "extractArchive",
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["root"] = root,
            ["archive"] = archive,
            ["strip"] = strip.ToString(System.Globalization.CultureInfo.InvariantCulture),
        });

    /// <summary>Asserts the result failed and returns its single problem.</summary>
    /// <param name="result">The result under test.</param>
    /// <returns>The one problem reported.</returns>
    private static Problem Only(OperationResult result)
    {
        Assert.False(result.IsSuccess);
        return Assert.Single(result.Problems);
    }

    /// <summary>Writes an archive with the given entries into the scratch directory.</summary>
    /// <param name="name">The archive file name.</param>
    /// <param name="entries">Entry names — verbatim, including hostile ones — and content.</param>
    /// <returns>The absolute path of the archive.</returns>
    private string CreateArchive(string name, params (string Entry, string Content)[] entries)
    {
        var path = Path.Combine(_scratch, name);

        using var stream = File.Create(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);

        foreach (var (entryName, content) in entries)
        {
            var entry = archive.CreateEntry(entryName);
            using var writer = new StreamWriter(entry.Open());
            writer.Write(content);
        }

        return path;
    }

    /// <summary>Writes an archive whose single entry claims to be a symbolic link.</summary>
    /// <param name="name">The archive file name.</param>
    /// <param name="entryName">The entry name.</param>
    /// <returns>The absolute path of the archive.</returns>
    private string CreateArchiveWithLink(string name, string entryName)
    {
        var path = Path.Combine(_scratch, name);

        using var stream = File.Create(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Create);

        var entry = archive.CreateEntry(entryName);
        entry.ExternalAttributes = SymbolicLinkAttributes;

        using var writer = new StreamWriter(entry.Open());
        writer.Write("/windows/system32/config");

        return path;
    }

    /// <summary>
    /// Stands in for the shipped content directory.
    /// </summary>
    /// <remarks>
    /// A stub rather than the real source, because what these tests examine is what the
    /// executor does with a template's text — not whether a file can be read, which
    /// <c>FileDeclarationSource</c> owns and tests separately.
    /// </remarks>
    /// <param name="templates">The templates this source offers.</param>
    private sealed class ShippedTemplates(params (string Name, string Content)[] templates) : IDeclarationSource
    {
        private readonly Dictionary<string, string> _templates =
            templates.ToDictionary(t => t.Name, t => t.Content, StringComparer.Ordinal);

        /// <inheritdoc />
        public Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(
                new Dictionary<string, string>(StringComparer.Ordinal));

        /// <inheritdoc />
        public Task<string?> ReadProjectTypesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task<string?> ReadTemplateAsync(string name, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(_templates.TryGetValue(name, out var content) ? content : null);
    }
}
