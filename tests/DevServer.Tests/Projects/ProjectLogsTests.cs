using System.Diagnostics;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Projects;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Projects;

/// <summary>The logs a Project's own code writes, with the kinds that are shipped and real files.</summary>
public sealed class ProjectLogsTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly string _folder;
    private readonly ProjectLogs _logs = new(new Shipped(), new ProjectLogFiles(NullLogger<ProjectLogFiles>.Instance));

    public ProjectLogsTests() => _folder = Directory.CreateDirectory(_directory.File("shop")).FullName;

    public void Dispose() => _directory.Dispose();

    private Project Of(string kind) => new()
    {
        Id = ProjectId.New(), Name = "Shop", Location = _folder, Type = ProjectType.TryCreate(kind, out var type) ? type.Value : default,
        Origin = ProjectOrigin.Registered, RegisteredAt = DateTimeOffset.UnixEpoch,
    };

    private string Write(string file, string text = "x", int minutesAgo = 0)
    {
        var path = Path.Combine(_folder, file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddMinutes(-minutesAgo));
        return path;
    }

    private static async Task LinkAsync(string link, string target)
    {
        using var made = Process.Start(new ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", link, target]) { CreateNoWindow = true, RedirectStandardOutput = true })!;
        await made.WaitForExitAsync();
        Assert.True(Directory.Exists(link));
    }

    [Fact]
    public async Task Of_a_set_with_a_file_for_each_day_the_newest_is_shown_and_each_set_has_its_own()
    {
        Write("storage/logs/laravel-2026-12-22.log", minutesAgo: 3000);
        var newest = Write("storage/logs/laravel-2026-12-24.log", minutesAgo: 1);
        Write("storage/logs/laravel-2026-12-23.log", minutesAgo: 1500);
        Write("storage/logs/payments.log", minutesAgo: 20);
        Write("storage/logs/notes.txt");

        var logs = await _logs.OfAsync(Of("laravel"));

        Assert.Equal(["storage/logs/laravel-2026-12-24.log", "storage/logs/payments.log"], logs.Select(log => log.Name));
        Assert.Equal((Path.GetFullPath(newest), true), (logs[0].Path, logs[0].IsThere));
        Assert.Equal("storage/logs/laravel.log", logs[0].Set);
        Assert.Equal(logs, await _logs.OfAsync(Of("laravel")));
    }

    [Fact]
    public async Task A_log_that_is_not_there_yet_is_listed_and_found_as_soon_as_it_is()
    {
        var project = Of("laravel");

        var log = Assert.Single(await _logs.OfAsync(project));
        Assert.Equal((ProjectLogState.NotYet, "storage/logs"), (log.State, log.Name));

        Write("storage/logs/laravel.log");
        Assert.True(Assert.Single(await _logs.OfAsync(project)).IsThere);
    }

    [Fact]
    public async Task A_link_out_of_the_folder_is_not_followed_and_one_inside_is()
    {
        var elsewhere = Directory.CreateDirectory(_directory.File("elsewhere")).FullName;
        File.WriteAllText(Path.Combine(elsewhere, "secret.log"), "secret");
        Directory.CreateDirectory(Path.Combine(_folder, "storage"));
        await LinkAsync(Path.Combine(_folder, "storage", "logs"), elsewhere);

        Assert.False(Assert.Single(await _logs.OfAsync(Of("laravel"))).IsThere);

        // A folder whose name only begins alike is outside too.
        Directory.Delete(Path.Combine(_folder, "storage", "logs"));
        var beside = Directory.CreateDirectory(_directory.File("shop-2")).FullName;
        File.WriteAllText(Path.Combine(beside, "secret.log"), "secret");
        await LinkAsync(Path.Combine(_folder, "storage", "logs"), beside);
        Assert.False(Assert.Single(await _logs.OfAsync(Of("laravel"))).IsThere);

        Directory.Delete(Path.Combine(_folder, "storage", "logs"));
        Write("data/laravel.log");
        await LinkAsync(Path.Combine(_folder, "storage", "logs"), Path.Combine(_folder, "data"));
        Assert.True(Assert.Single(await _logs.OfAsync(Of("laravel"))).IsThere);
    }

    [Fact]
    public async Task A_project_that_is_reached_by_a_link_itself_has_its_logs()
    {
        Write("storage/logs/laravel.log");
        var link = _directory.File("linked");
        await LinkAsync(link, _folder);

        Assert.True(Assert.Single(await _logs.OfAsync(Of("laravel") with { Location = link })).IsThere);
        Directory.Delete(link);
    }

    [Fact]
    public async Task One_that_another_program_holds_is_found()
    {
        using var held = new FileStream(Write("storage/logs/laravel.log"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);

        Assert.True(Assert.Single(await _logs.OfAsync(Of("laravel"))).IsThere);
    }

    [Fact]
    public async Task Kinds_that_write_none_have_none() => Assert.Empty(await _logs.OfAsync(Of("node")));

    // ----- WordPress ----------------------------------------------------------------------

    private const string AsShipped = "<?php\r\n/**\r\n * It's on: define( 'WP_DEBUG', true );\r\n */\r\ndefine( 'DB_NAME', 'shop' ); // 'WP_DEBUG'\r\n\r\ndefine( 'WP_DEBUG', false );\r\n\r\nif ( ! defined( 'ABSPATH' ) ) {\r\n\tdefine( 'ABSPATH', __DIR__ . '/' );\r\n}\r\n\r\n/** Sets up WordPress. */\r\nrequire_once ABSPATH . 'wp-settings.php';\r\n";

    [Fact]
    public async Task WordPress_writes_its_log_only_when_it_is_told_to_and_that_is_said_and_can_be_done()
    {
        var file = Write("wp-config.php", AsShipped);
        var project = Of("wordpress");

        var log = Assert.Single(await _logs.OfAsync(project));
        Assert.Equal((ProjectLogState.Off, "wp-config.php", "wp-content/debug.log"), (log.State, log.SetIn, log.Name));
        Assert.Equal(["WP_DEBUG", "WP_DEBUG_LOG"], log.Off);

        Assert.True((await _logs.TurnOnAsync(project)).IsSuccess);

        // One word changed, two lines came, and every other byte is what it was.
        Assert.Equal(
            AsShipped.Replace("define( 'WP_DEBUG', false );", "define( 'WP_DEBUG', true );")
                .Replace("require_once", "define( 'WP_DEBUG_LOG', true );\r\ndefine( 'WP_DEBUG_DISPLAY', false );\r\nrequire_once"),
            File.ReadAllText(file));
        Assert.Equal(ProjectLogState.NotYet, Assert.Single(await _logs.OfAsync(project)).State);

        Assert.True((await _logs.TurnOnAsync(project)).IsSuccess);
        Assert.Equal(1, File.ReadAllText(file).Split("WP_DEBUG_LOG").Length - 1);
    }

    [Fact]
    public async Task Whoever_sees_errors_on_the_page_goes_on_seeing_them()
    {
        var file = Write("wp-config.php", AsShipped.Replace("'WP_DEBUG', false", "'WP_DEBUG', TRUE"));

        Assert.True((await _logs.TurnOnAsync(Of("wordpress"))).IsSuccess);

        Assert.DoesNotContain("WP_DEBUG_DISPLAY", File.ReadAllText(file));
        Assert.Contains("define( 'WP_DEBUG_LOG', true );", File.ReadAllText(file));
    }

    [Theory]
    [InlineData("if ( getenv( 'X' ) ) {\n\tdefine( 'WP_DEBUG', false );\n}\nrequire_once 'a.php';\n")]
    [InlineData("if ( ! defined( 'WP_DEBUG' ) ) define( 'WP_DEBUG', false );\nrequire_once 'a.php';\n")]
    [InlineData("define( 'WP_DEBUG', false );\ndefine( 'WP_DEBUG', false );\nrequire_once 'a.php';\n")]
    [InlineData("const WP_DEBUG = false;\nrequire_once 'a.php';\n")]
    [InlineData("define( 'DB_NAME', 'x' );\n")]
    [InlineData("function f() {\n\trequire_once 'a.php';\n}\n")]
    [InlineData("if ( getenv( 'X' ) )\n\tdefine( 'WP_DEBUG', false );\nrequire_once 'a.php';\n")]
    [InlineData("if ( getenv( 'X' ) )\n\trequire_once 'a.php';\n")]
    [InlineData("if ( getenv( 'X' ) ):\n\t$a = 1;\n\tdefine( 'WP_DEBUG', false );\nendif;\nrequire_once 'a.php';\n")]
    [InlineData("$a = <<<TEXT\ndefine( 'WP_DEBUG', false );\nTEXT;\nrequire_once 'a.php';\n")]
    public async Task What_the_file_does_in_a_way_of_its_own_is_left_to_the_user(string code)
    {
        var file = Write("wp-config.php", "<?php\n" + code);

        var result = await _logs.TurnOnAsync(Of("wordpress"));

        Assert.Equal(ProblemCodes.ProjectLogNotTurnedOn, Assert.Single(result.Problems).Code);
        Assert.Equal("<?php\n" + code, File.ReadAllText(file));
    }

    [Fact]
    public async Task Letters_of_another_encoding_come_through_as_they_are()
    {
        byte[] arabic = [0xE3, 0xCA, 0xCC, 0xD1];
        var file = Path.Combine(_folder, "wp-config.php");
        await File.WriteAllBytesAsync(file, [.. Encoding.ASCII.GetBytes("<?php\n// "), .. arabic, .. Encoding.ASCII.GetBytes("\nrequire_once 'a.php';\n")]);

        Assert.True((await _logs.TurnOnAsync(Of("wordpress"))).IsSuccess);

        Assert.Contains("mtjr", Encoding.ASCII.GetString((await File.ReadAllBytesAsync(file)).Select(letter => letter switch { 0xE3 => (byte)'m', 0xCA => (byte)'t', 0xCC => (byte)'j', 0xD1 => (byte)'r', _ => letter }).ToArray()));
    }

    [Theory]
    [InlineData("define('WP_DEBUG', true);", true)]
    [InlineData("define( \"WP_DEBUG\", 1 );", true)]
    [InlineData("define('WP_DEBUG', (bool) getenv('X'));", true)]
    [InlineData("define('WP_DEBUG', false);", false)]
    [InlineData("define('WP_DEBUG', '');", false)]
    [InlineData("// define('WP_DEBUG', true);", false)]
    [InlineData("# define('WP_DEBUG', true);", false)]
    [InlineData("/* define('WP_DEBUG', true); */", false)]
    [InlineData("$a = 'it''s // no comment'; define('WP_DEBUG', true);", true)]
    public void What_is_on_is_read_past_comments(string code, bool expected) =>
        Assert.Equal(expected, DefinedSwitches.IsOn("<?php\n" + code, "WP_DEBUG"));

    [Theory]
    [InlineData("a{0}b")]
    [InlineData("{0}b")]
    public void A_line_made_to_keep_the_search_busy_does_not(string value)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();

        Assert.False(DefinedSwitches.IsOn("<?php\ndefine('WP_DEBUG', " + value.Replace("{0}", new string(' ', 400_000)), "WP_DEBUG"));

        Assert.InRange(clock.ElapsedMilliseconds, 0, 5_000);
    }

    private sealed class Shipped : IProjectTypeSource
    {
        public Task<OperationResult<IReadOnlyList<ProjectTypeMarks>>> ReadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(DeclaredProjectTypes.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "ProjectTypes.json"))));
    }
}
