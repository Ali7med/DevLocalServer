using System.Net;
using System.Security.Cryptography;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Projects;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Projects;

/// <summary>Making a new Project's folder and filling it (CR-65).</summary>
public sealed class ProjectBuilderTests
{
    private static ProjectBuilder Builder(HttpMessageHandler? web = null) =>
        new(new HttpClient(web ?? new Answers([])), NullLogger<ProjectBuilder>.Instance);

    [Theory]
    [InlineData("My Shop", "my-shop")]
    [InlineData("  Ali's & Co.  ", "ali-s-co")]
    [InlineData("متجر", "متجر")]
    [InlineData(@"..\..\evil", "evil")]
    [InlineData("C:", "c")]
    [InlineData("con", "site-con")]
    [InlineData("???", "site")]
    public void A_name_becomes_a_folder_that_every_tool_accepts(string name, string folder) =>
        Assert.Equal(folder, ProjectBuilder.FolderName(name));

    [Fact]
    public async Task A_folder_with_something_in_it_is_refused()
    {
        using var directory = new TemporaryDirectory();
        Directory.CreateDirectory(Path.Combine(directory.Path, "shop"));
        File.WriteAllText(Path.Combine(directory.Path, "shop", "mine.txt"), "mine");

        var result = await Builder().ClaimFolderAsync(directory.Path, "Shop");

        Assert.Equal(ProblemCodes.ProjectFolderTaken, Assert.Single(result.Problems).Code);
    }

    [Fact]
    public async Task Only_a_folder_made_here_is_deleted()
    {
        using var directory = new TemporaryDirectory();
        var builder = Builder();
        var made = (await builder.ClaimFolderAsync(directory.Path, "New one")).Value!;
        File.WriteAllText(Path.Combine(made, "locked.txt"), "x");
        File.SetAttributes(Path.Combine(made, "locked.txt"), FileAttributes.ReadOnly);

        var empty = Directory.CreateDirectory(Path.Combine(directory.Path, "empty")).FullName;
        Assert.Equal(empty, (await builder.ClaimFolderAsync(directory.Path, "empty")).Value);

        await builder.DiscardAsync(made);
        await builder.DiscardAsync(empty);
        await builder.DiscardAsync(directory.Path);

        Assert.False(Directory.Exists(made));
        Assert.True(Directory.Exists(empty));
    }

    [Fact]
    public async Task A_folder_that_a_stopped_program_has_not_let_go_of_yet_is_tried_again()
    {
        using var directory = new TemporaryDirectory();
        var builder = Builder();
        var made = (await builder.ClaimFolderAsync(directory.Path, "New one")).Value!;
        var held = new FileStream(Path.Combine(made, "held.txt"), FileMode.Create, FileAccess.ReadWrite, FileShare.None);

        var discarding = builder.DiscardAsync(made);
        await Task.Delay(100);
        Assert.False(discarding.IsCompleted);

        await held.DisposeAsync();
        await discarding;
        Assert.False(Directory.Exists(made));
    }

    [Fact]
    public async Task What_git_leaves_is_deleted_too_and_what_a_link_leads_to_is_not()
    {
        using var directory = new TemporaryDirectory();
        var builder = Builder();
        var project = (await builder.ClaimFolderAsync(directory.Path, "shop")).Value!;
        var objects = Directory.CreateDirectory(Path.Combine(project, ".git", "objects")).FullName;
        File.WriteAllText(Path.Combine(objects, "pack"), "x");
        File.SetAttributes(Path.Combine(objects, "pack"), FileAttributes.ReadOnly | FileAttributes.Hidden);

        var elsewhere = Directory.CreateDirectory(Path.Combine(directory.Path, "elsewhere")).FullName;
        File.WriteAllText(Path.Combine(elsewhere, "mine.txt"), "mine");
        File.SetAttributes(Path.Combine(elsewhere, "mine.txt"), FileAttributes.ReadOnly);
        using (var link = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", ["/c", "mklink", "/J", Path.Combine(project, "link"), elsewhere])
        {
            CreateNoWindow = true, RedirectStandardOutput = true,
        })!)
        {
            await link.WaitForExitAsync();
        }

        Assert.True(File.Exists(Path.Combine(project, "link", "mine.txt")));

        await builder.DiscardAsync(project);

        Assert.False(Directory.Exists(project));
        Assert.True(File.GetAttributes(Path.Combine(elsewhere, "mine.txt")).HasFlag(FileAttributes.ReadOnly));
        File.SetAttributes(Path.Combine(elsewhere, "mine.txt"), FileAttributes.Normal);
    }

    [Theory]
    [InlineData("my-shop", "my-shop")]
    [InlineData("shop_2.0", "shop_2-0")]
    [InlineData("2nd shop", "site-2nd-shop")]
    [InlineData("متجر", "site")]
    [InlineData("متجر-new", "new")]
    public void A_folder_becomes_a_name_that_a_program_may_have(string folder, string name) =>
        Assert.Equal(name, ProjectBuilder.ProgramName(folder));

    [Fact]
    public async Task What_a_program_puts_into_a_folder_of_its_own_becomes_the_projects()
    {
        using var directory = new TemporaryDirectory();
        var tools = Directory.CreateDirectory(Path.Combine(directory.Path, "tools")).FullName;
        File.WriteAllText(
            Path.Combine(tools, "maker.bat"),
            "@mkdir %1\\%1\\deep\r\n@echo x> %1\\one.txt\r\n@echo x> %1\\.hidden\r\n@echo x> %1\\%1\\deep\\two.txt\r\n");
        var folder = Directory.CreateDirectory(Path.Combine(directory.Path, "2nd shop")).FullName;
        var toolset = new ProjectToolset { Location = folder, Tools = [new ProjectTool("Maker", "1", tools)] };

        var done = await Builder().WorkAsync(toolset, new ProjectWork { Run = "maker", Arguments = ["{folder}"], Makes = "{folder}" });

        // A folder in it that is called as it is itself is kept.
        Assert.True(done.IsSuccess);
        Assert.Equal(
            [".hidden", "one.txt", @"site-2nd-shop\deep\two.txt"],
            Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Select(file => Path.GetRelativePath(folder, file)).Order(StringComparer.Ordinal));
        Assert.Single(Directory.GetDirectories(folder));

        var nothing = await Builder().WorkAsync(toolset, new ProjectWork { Run = "maker", Arguments = ["other"], Makes = "absent" });
        Assert.Equal(ProblemCodes.ProjectFolderNotCreated, Assert.Single(nothing.Problems).Code);
    }

    [Fact]
    public async Task A_program_that_answers_in_json_is_understood_and_a_silent_one_ends()
    {
        using var directory = new TemporaryDirectory();
        File.WriteAllText(
            Path.Combine(directory.Path, "maker.bat"),
            """
            @if "%1"=="wait" ping -n 30 127.0.0.1 > nul
            @echo {"success":false,"error":"it did not compile","tail":"line one\nline two"}
            @exit /b 1
            """);
        var toolset = new ProjectToolset { Location = directory.Path, Tools = [new ProjectTool("Maker", "1", directory.Path)] };

        var failed = await Builder().WorkAsync(toolset, new ProjectWork { Run = "maker" });
        var silent = await Builder().WorkAsync(
            toolset, new ProjectWork { Run = "maker", Arguments = ["wait"], Patience = TimeSpan.FromMilliseconds(300) });

        Assert.Equal(["it did not compile", "line one", "line two"], Assert.Single(failed.Problems).Detail!.Split(Environment.NewLine));
        Assert.Equal("no answer", Assert.Single(silent.Problems).Detail);
    }

    [Fact]
    public async Task A_program_runs_in_the_folder_with_the_projects_tools_first()
    {
        using var directory = new TemporaryDirectory();
        var tools = Directory.CreateDirectory(Path.Combine(directory.Path, "my tools")).FullName;
        File.WriteAllText(Path.Combine(tools, "maker.bat"), "@echo %1> made.txt\r\n@echo it says %1\r\n@exit /b %2\r\n");
        var folder = Directory.CreateDirectory(Path.Combine(directory.Path, "shop")).FullName;
        var toolset = new ProjectToolset { Location = folder, Tools = [new ProjectTool("Maker", "1", tools)] };
        var said = new Said();

        var done = await Builder().WorkAsync(toolset, new ProjectWork { Run = "maker", Arguments = ["one", "0"] }, said);
        var failed = await Builder().WorkAsync(toolset, new ProjectWork { Run = "maker", Arguments = ["two", "3"] });
        var absent = await Builder().WorkAsync(toolset, new ProjectWork { Run = "cmd" });

        Assert.True(done.IsSuccess);
        Assert.Contains("it says one", said.Lines);
        Assert.Equal("two", File.ReadAllText(Path.Combine(folder, "made.txt")).Trim());
        Assert.Contains("it says two", Assert.Single(failed.Problems).Detail);
        Assert.Equal(ProblemCodes.ProjectWorkFailed, Assert.Single(absent.Problems).Code);
    }

    [Fact]
    public async Task An_archive_is_unpacked_only_when_it_matches_what_the_provider_published()
    {
        using var directory = new TemporaryDirectory();
        var archive = Zip(("site/index.php", "hello"));
#pragma warning disable CA5350
        var sum = Convert.ToHexString(SHA1.HashData(archive)).ToLowerInvariant();
#pragma warning restore CA5350
        var tools = new ProjectToolset { Location = directory.Path, Tools = [] };
        var work = new ProjectWork
        {
            Download = new Uri("https://example.test/site.zip"),
            Checksum = new Uri("https://example.test/site.zip.sha1"),
            Strip = 1,
        };

        var damaged = await Builder(new Answers(new() { ["/site.zip"] = archive, ["/site.zip.sha1"] = "00"u8.ToArray() })).WorkAsync(tools, work);

        Assert.Equal(ProblemCodes.ProjectDownloadFailed, Assert.Single(damaged.Problems).Code);
        Assert.Empty(Directory.EnumerateFileSystemEntries(directory.Path));

        var whole = await Builder(new Answers(new()
        {
            ["/site.zip"] = archive, ["/site.zip.sha1"] = System.Text.Encoding.ASCII.GetBytes(sum + "\n"),
        })).WorkAsync(tools, work);

        Assert.True(whole.IsSuccess);
        Assert.Equal("hello", File.ReadAllText(Path.Combine(directory.Path, "index.php")));
    }

    [Fact]
    public async Task Settings_start_from_the_example_and_later_from_themselves()
    {
        using var directory = new TemporaryDirectory();
        File.WriteAllText(Path.Combine(directory.Path, ".env.example"), "A=1\nB=2\n");
        var file = new ProjectSettingsFile { File = ".env", From = ".env.example", Format = ProjectSettingsFormat.Env };

        await Builder().WriteSettingsAsync(directory.Path, file, new Dictionary<string, string> { ["A"] = "x" });
        await Builder().WriteSettingsAsync(directory.Path, file, new Dictionary<string, string> { ["B"] = "y" });

        Assert.Equal("A=x\nB=y\n", File.ReadAllText(Path.Combine(directory.Path, ".env")));
        Assert.Equal("A=1\nB=2\n", File.ReadAllText(Path.Combine(directory.Path, ".env.example")));
        Assert.Equal(2, Directory.GetFiles(directory.Path).Length);
    }

    private static readonly ProjectSettingsFile Env = new() { File = ".env", From = ".env.example", Format = ProjectSettingsFormat.Env };

    [Fact]
    public async Task Letters_of_an_older_Windows_in_a_settings_file_stay_as_they_are()
    {
        using var directory = new TemporaryDirectory();
        static byte[] With(char port) => System.Text.Encoding.Latin1.GetBytes($"# \u00E3\u00CA\u00CC\u00D1\r\nDB_PORT={port}\r\n");
        await File.WriteAllBytesAsync(directory.File(".env"), With('1'));

        Assert.True((await Builder().WriteSettingsAsync(directory.Path, Env, new Dictionary<string, string> { ["DB_PORT"] = "2" })).IsSuccess);
        Assert.Equal(With('2'), await File.ReadAllBytesAsync(directory.File(".env")));

        // What it cannot hold is refused, and the file is what it was.
        var before = await File.ReadAllBytesAsync(directory.File(".env"));
        Assert.False((await Builder().WriteSettingsAsync(directory.Path, Env, new Dictionary<string, string> { ["DB_PORT"] = "متجر" })).IsSuccess);
        Assert.Equal(before, await File.ReadAllBytesAsync(directory.File(".env")));
    }

    [Fact]
    public async Task What_a_link_leads_to_outside_the_project_is_neither_read_nor_written()
    {
        using var directory = new TemporaryDirectory();
        var project = Directory.CreateDirectory(directory.File("project")).FullName;
        var elsewhere = Directory.CreateDirectory(directory.File("elsewhere")).FullName;
        await File.WriteAllTextAsync(Path.Combine(elsewhere, "mine"), "SECRET=1\n");
        await File.WriteAllTextAsync(Path.Combine(project, "example"), "A=\n");

        // Everybody may make one of these. An archive can hold one.
        using (var link = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
            "cmd.exe", ["/c", "mklink", "/J", Path.Combine(project, "link"), elsewhere]) { CreateNoWindow = true, RedirectStandardOutput = true })!)
        {
            await link.WaitForExitAsync();
        }

        var values = new Dictionary<string, string> { ["A"] = "1" };
        var mine = Env with { File = "link/mine", From = null };
        Assert.Empty(await Builder().ReadSettingsAsync(project, mine, ["SECRET"]));
        Assert.False((await Builder().WriteSettingsAsync(project, mine, values)).IsSuccess);
        Assert.False((await Builder().WriteSettingsAsync(project, Env with { From = "link/mine" }, values)).IsSuccess);
        Assert.False((await Builder().WriteSettingsAsync(project, Env with { File = "link/new", From = "example" }, values)).IsSuccess);

        Assert.False(File.Exists(Path.Combine(project, ".env")));
        Assert.Equal("SECRET=1\n", await File.ReadAllTextAsync(Path.Combine(elsewhere, "mine")));
        Assert.Single(Directory.GetFiles(elsewhere));
        Directory.Delete(Path.Combine(project, "link"));
    }

    [Fact]
    public async Task What_was_left_when_DevServer_ended_while_writing_goes_with_the_next_write()
    {
        using var directory = new TemporaryDirectory();
        await File.WriteAllTextAsync(directory.File(".env"), "A=1\n");
        var old = directory.File(".env.devserver-0123.tmp");
        var fresh = directory.File(".env.devserver-4567.tmp");
        await File.WriteAllTextAsync(old, "A=half");
        await File.WriteAllTextAsync(fresh, "A=other");
        File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddMinutes(-5));

        Assert.True((await Builder().WriteSettingsAsync(directory.Path, Env, new Dictionary<string, string> { ["A"] = "2" })).IsSuccess);

        Assert.Equal("A=2\n", await File.ReadAllTextAsync(directory.File(".env")));
        Assert.False(File.Exists(old));

        // Another program of DevServer may be writing that one now.
        Assert.True(File.Exists(fresh));
    }

    [Fact]
    public async Task A_file_that_is_too_long_for_settings_is_not_searched()
    {
        using var directory = new TemporaryDirectory();
        await File.WriteAllTextAsync(directory.File(".env"), "A=1\n" + new string('x', SettingsFile.MostBytes));

        Assert.Empty(await Builder().ReadSettingsAsync(directory.Path, Env, ["A"]));
    }

    [Fact]
    public async Task A_site_is_copied_whole_and_the_original_stays()
    {
        using var directory = new TemporaryDirectory();
        var from = Path.Combine(directory.Path, "from");
        Directory.CreateDirectory(Path.Combine(from, "a", "empty"));
        File.WriteAllText(Path.Combine(from, "a", ".hidden"), "one");
        File.SetAttributes(Path.Combine(from, "a", ".hidden"), FileAttributes.Hidden);
        File.WriteAllText(Path.Combine(from, "index.php"), "two");
        var to = Path.Combine(directory.Path, "to");

        Assert.True((await Builder().CopyAsync(from, to)).IsSuccess);

        Assert.Equal("one", File.ReadAllText(Path.Combine(to, "a", ".hidden")));
        Assert.True(Directory.Exists(Path.Combine(to, "a", "empty")));
        Assert.Equal("two", File.ReadAllText(Path.Combine(from, "index.php")));
        Assert.Equal(ProblemCodes.ImportCopyFailed, Assert.Single((await Builder().CopyAsync(from, to)).Problems).Code);
    }

    [Fact]
    public async Task A_folder_that_cannot_be_opened_and_a_link_are_named_and_the_rest_is_copied()
    {
        using var directory = new TemporaryDirectory();
        var from = Path.Combine(directory.Path, "from");
        var closed = Path.Combine(from, "storage", "private");
        Directory.CreateDirectory(closed);
        File.WriteAllText(Path.Combine(closed, "secret.txt"), "one");
        File.WriteAllText(Path.Combine(from, "index.php"), "two");
        Directory.CreateDirectory(Path.Combine(from, "public"));

        // Back to the folder itself: followed, it would never end.
        using (var made = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe")
        {
            ArgumentList = { "/c", "mklink", "/J", Path.Combine(from, "public", "storage"), from },
            CreateNoWindow = true, RedirectStandardOutput = true,
        })!)
        {
            await made.WaitForExitAsync();
        }

        var to = Path.Combine(directory.Path, "to");

        using (new DeniedDirectory(closed))
        {
            var left = (await Builder().CopyAsync(from, to)).Value!;

            Assert.Equal([Path.Combine("storage", "private")], left.Folders);
            Assert.Equal([Path.Combine("public", "storage")], left.Links);
        }

        Assert.Equal("two", File.ReadAllText(Path.Combine(to, "index.php")));
        Assert.False(Directory.Exists(Path.Combine(to, "public", "storage")));

        // Of a site that cannot be opened at all, there is nothing to call a copy.
        using (new DeniedDirectory(from))
        {
            Assert.Equal(
                ProblemCodes.ImportCopyFailed,
                Assert.Single((await Builder().CopyAsync(from, Path.Combine(directory.Path, "again"))).Problems).Code);
        }

        Directory.Delete(Path.Combine(from, "public", "storage"));
    }

    private static byte[] Zip(params (string Name, string Text)[] files)
    {
        using var stream = new MemoryStream();

        using (var archive = new System.IO.Compression.ZipArchive(stream, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in files)
            {
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(text);
            }
        }

        return stream.ToArray();
    }

    private sealed class Said : IProgress<string>
    {
        public System.Collections.Concurrent.ConcurrentQueue<string> Lines { get; } = [];

        public void Report(string value) => Lines.Enqueue(value);
    }

    private sealed class Answers(Dictionary<string, byte[]> content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(content.TryGetValue(request.RequestUri!.AbsolutePath, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(body), RequestMessage = request }
                : new HttpResponseMessage(HttpStatusCode.NotFound) { RequestMessage = request });
    }
}
