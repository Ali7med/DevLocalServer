using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Infrastructure.Packages;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>
/// Verifies the removal boundary answered as CR-14: one versioned root, nothing outside
/// it, and never the user's data.
/// </summary>
/// <remarks>
/// These tests write to a real temporary directory because the defect they guard against
/// is a real deletion. A test that asserted against an in-memory file system would prove
/// the intention and not the behaviour, and the behaviour is the whole point — this is the
/// only class in the application that removes a user's files.
/// </remarks>
public sealed class InstallationRemoverTests : IDisposable
{
    private readonly string _scratch =
        Path.Combine(Path.GetTempPath(), "devserver-removal-" + Guid.NewGuid().ToString("N"));

    public InstallationRemoverTests() => Directory.CreateDirectory(_scratch);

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

    private static FileInstallationRemover Remover() =>
        new(NullLogger<FileInstallationRemover>.Instance);

    private static PackageId Id(string value)
    {
        Assert.True(PackageId.TryCreate(value, out var id));
        return id.Value;
    }

    private string CreateFile(string relativePath, string content = "x")
    {
        var full = Path.Combine(_scratch, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
        return full;
    }

    private InstallationRecord Record(
        string installRoot,
        IReadOnlyList<string> createdPaths,
        string? dataDirectory = null) => new()
        {
            PackageId = Id("sample"),
            Version = "1.0.0",
            InstallRoot = installRoot,
            DataDirectory = dataDirectory,
            DeclarationRevision = "1",
            InstalledAt = DateTimeOffset.UnixEpoch,
            CreatedPaths = createdPaths,
        };

    [Fact]
    public async Task A_folder_that_is_only_linked_into_the_installation_keeps_its_files()
    {
        // As "npm link" leaves it: the developer's own program, linked into the installed runtime.
        var root = Path.Combine(_scratch, "packages", "sample", "1.0.0");
        CreateFile(Path.Combine("packages", "sample", "1.0.0", "modules", "other", "index.js"));
        var own = CreateFile(Path.Combine("projects", "mine", "index.js"));
        var empty = Directory.CreateDirectory(Path.Combine(_scratch, "projects", "mine", "empty")).FullName;
        var link = Path.Combine(root, "modules", "mine");

        using (var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/c mklink /J \"{link}\" \"{Path.GetDirectoryName(own)}\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!)
        {
            await made.WaitForExitAsync();
        }

        Assert.True(File.Exists(Path.Combine(link, "index.js")));

        var outcome = await Remover().DeleteAsync(Record(root, []));

        Assert.True(outcome.IsComplete);
        Assert.False(Directory.Exists(root));
        Assert.True(File.Exists(own));
        Assert.True(Directory.Exists(empty));
    }

    [Fact]
    public async Task Removal_deletes_the_versioned_root_and_everything_the_record_created()
    {
        var root = Path.Combine(_scratch, "packages", "sample", "1.0.0");
        var binary = CreateFile(Path.Combine("packages", "sample", "1.0.0", "bin", "tool.exe"));
        var configuration = CreateFile(Path.Combine("packages", "sample", "1.0.0", "settings.ini"));

        var outcome = await Remover().DeleteAsync(Record(root, [binary, configuration]));

        Assert.True(outcome.IsComplete);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task A_folder_a_program_is_just_leaving_is_waited_for()
    {
        var root = Path.Combine(_scratch, "packages", "sample", "1.0.0");
        var binary = CreateFile(Path.Combine("packages", "sample", "1.0.0", "tool.exe"));

        // Works in the folder for about a second, as a server does that was told to stop.
        using var leaving = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("ping.exe", "-n 2 127.0.0.1")
        {
            WorkingDirectory = root, CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true,
        })!;

        // It is in the folder once it has said something.
        while (string.IsNullOrWhiteSpace(await leaving.StandardOutput.ReadLineAsync()))
        {
        }

        var outcome = await Remover().DeleteAsync(Record(root, [binary]));
        await leaving.WaitForExitAsync();

        Assert.True(outcome.IsComplete);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task A_data_directory_outside_the_root_is_never_touched()
    {
        // The failure this prevents destroys the only thing on the machine that cannot be
        // downloaded again. Everything else a removal deletes can be reinstalled.
        var root = Path.Combine(_scratch, "packages", "server", "11.4.4");
        var data = Path.Combine(_scratch, "data", "server");
        var database = CreateFile(Path.Combine("data", "server", "user.ibd"));
        var binary = CreateFile(Path.Combine("packages", "server", "11.4.4", "bin", "server.exe"));

        var outcome = await Remover().DeleteAsync(Record(root, [binary, database], data));

        Assert.True(File.Exists(database));
        Assert.False(outcome.IsComplete);
        Assert.Contains(outcome.Retained, r => r.Reason == RetentionReason.DataDirectory);
    }

    [Fact]
    public async Task A_data_directory_inside_the_root_survives_and_so_does_the_root()
    {
        // CR-14 rule 3. The containment check alone would authorize this deletion, which
        // is why retention is tested first — a declaration that puts its data inside its
        // own program directory must not turn removal into data loss.
        var root = Path.Combine(_scratch, "packages", "server", "11.4.4");
        var data = Path.Combine(root, "data");
        var database = CreateFile(Path.Combine("packages", "server", "11.4.4", "data", "user.ibd"));
        var binary = CreateFile(Path.Combine("packages", "server", "11.4.4", "bin", "server.exe"));

        var outcome = await Remover().DeleteAsync(Record(root, [binary, database], data));

        Assert.True(File.Exists(database));
        Assert.True(Directory.Exists(root));
        Assert.False(File.Exists(binary));
        Assert.Contains(outcome.Retained, r => r.Reason == RetentionReason.DataDirectory);
        Assert.Contains(outcome.Retained, r => r.Reason == RetentionReason.NotEmpty);
    }

    [Fact]
    public async Task A_recorded_path_outside_the_install_root_is_refused()
    {
        // The installation record outlives the build that wrote it and is editable by
        // anyone who can reach the store. Trusting it unconditionally would make removal
        // a delete-anything primitive with a database row for an argument.
        var root = Path.Combine(_scratch, "packages", "sample", "1.0.0");
        var inside = CreateFile(Path.Combine("packages", "sample", "1.0.0", "tool.exe"));
        var outside = CreateFile(Path.Combine("elsewhere", "important.txt"));

        var outcome = await Remover().DeleteAsync(Record(root, [inside, outside]));

        Assert.True(File.Exists(outside));
        Assert.Contains(outcome.Retained, r => r.Reason == RetentionReason.OutsideInstallRoot);
    }

    [Fact]
    public async Task A_neighbouring_version_whose_name_shares_a_prefix_is_not_deleted()
    {
        // "8.3" is a prefix of "8.3.14" as text. A containment check written without a
        // trailing separator would treat the neighbour as contained and delete the version
        // the user did not ask to remove — breaking the isolation `03` requires, silently.
        var root = Path.Combine(_scratch, "packages", "sample", "8.3");
        Directory.CreateDirectory(root);
        var neighbour = CreateFile(Path.Combine("packages", "sample", "8.3.14", "tool.exe"));

        var outcome = await Remover().DeleteAsync(Record(root, [neighbour]));

        Assert.True(File.Exists(neighbour));
        Assert.Contains(outcome.Retained, r => r.Reason == RetentionReason.OutsideInstallRoot);
    }

    [Fact]
    public async Task A_path_that_is_already_gone_is_not_a_failure()
    {
        // Removal has to be retryable. A second attempt after a partial first one would
        // otherwise report failure for the paths the first attempt succeeded on.
        var root = Path.Combine(_scratch, "packages", "sample", "1.0.0");
        Directory.CreateDirectory(root);
        var absent = Path.Combine(root, "never-existed.txt");

        var outcome = await Remover().DeleteAsync(Record(root, [absent]));

        Assert.True(outcome.IsComplete);
        Assert.Empty(outcome.Problems);
    }

    [Fact]
    public async Task Files_the_record_never_listed_are_still_removed_with_the_root()
    {
        // The case that made the earlier implementation wrong in practice while passing
        // every test. An archive extraction writes hundreds of files and the record lists
        // none of them individually — deleting only what is listed leaves the root full,
        // so the root is never removed and every archive-shaped Package is unremovable.
        var root = Path.Combine(_scratch, "packages", "sample", "1.0.0");
        var listed = CreateFile(Path.Combine("packages", "sample", "1.0.0", "tool.exe"));
        CreateFile(Path.Combine("packages", "sample", "1.0.0", "ext", "one.dll"));
        CreateFile(Path.Combine("packages", "sample", "1.0.0", "ext", "two.dll"));

        var outcome = await Remover().DeleteAsync(Record(root, [listed]));

        Assert.True(outcome.IsComplete);
        Assert.False(Directory.Exists(root));
    }

    [Fact]
    public async Task An_unlisted_file_beside_the_data_directory_goes_but_the_data_stays()
    {
        // The recursive delete has to make one exception, and only one. A recursive delete
        // that cannot make an exception is a recursive delete that takes the databases.
        var root = Path.Combine(_scratch, "packages", "server", "11.4.4");
        var data = Path.Combine(root, "data");
        var database = CreateFile(Path.Combine("packages", "server", "11.4.4", "data", "user.ibd"));
        var unlisted = CreateFile(Path.Combine("packages", "server", "11.4.4", "bin", "server.exe"));

        var outcome = await Remover().DeleteAsync(Record(root, [], data));

        Assert.True(File.Exists(database));
        Assert.False(File.Exists(unlisted));
        Assert.True(Directory.Exists(root));
        Assert.False(outcome.IsComplete);
    }

    [Fact]
    public async Task A_removal_that_left_something_behind_does_not_report_success()
    {
        // Rule 13: a partial outcome is reported as partial. A user told "removed" who
        // then finds gigabytes still on disk has been given the one report that is worse
        // than no report.
        var root = Path.Combine(_scratch, "packages", "server", "1.0.0");
        var data = Path.Combine(_scratch, "data");
        var database = CreateFile(Path.Combine("data", "user.ibd"));
        Directory.CreateDirectory(root);

        var outcome = await Remover().DeleteAsync(Record(root, [database], data));

        Assert.False(outcome.IsComplete);
        Assert.NotEmpty(outcome.Retained);
    }
}
