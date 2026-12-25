using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Projects;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>What the shipped list recognises, on real folders (CR-26).</summary>
public sealed class ShippedProjectTypesTests : IDisposable
{
    private const string LaravelManifest = """{ "require": { "php": "^8.3", "laravel/framework": "^13.0" } }""";

    private readonly TemporaryDirectory _directory = new();
    private readonly FileSystemProjectInspector _inspector = new(NullLogger<FileSystemProjectInspector>.Instance);

    public void Dispose() => _directory.Dispose();

    [Theory]
    [InlineData("laravel", "artisan", "composer.json=laravel", "package.json", "public/index.php")]
    [InlineData("wordpress", "index.php", "wp-load.php", "wp-includes/version.php")]
    [InlineData("php", "index.php")]
    [InlineData("php", "public/index.php")]
    [InlineData("php", "composer.json", "package.json")]          // PHP with a front end is PHP
    [InlineData("php", "artisan", "composer.json")]               // another framework's artisan
    [InlineData("php", "artisan", "composer.json=broken")]        // unreadable proves nothing
    [InlineData("php", "index.php", "wp-load.php")]               // half of WordPress
    [InlineData("node", "package.json", "index.html")]            // a front end's own page
    [InlineData("laravel-rust", "Cargo.toml=rust", "package.json")]
    [InlineData("node", "Cargo.toml=other", "package.json")]
    [InlineData("app", "manage.py", "requirements.txt")]
    [InlineData("app", "go.mod")]
    [InlineData("static", "index.html")]
    [InlineData(null, "notes.txt")]
    [InlineData(null, "shop/artisan", "shop/composer.json=laravel")] // the folder above the project
    public async Task A_folder_is_recognised_by_its_files(string? expected, params string[] files)
    {
        foreach (var file in files)
        {
            var parts = file.Split('=');
            var path = _directory.File(parts[0]);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, parts.ElementAtOrDefault(1) switch
            {
                "laravel" => LaravelManifest,
                "rust" => "[package]\nname = \"shop\"\n\n[dependencies]\nlaravel-rust = { version = \"0.5\" }\n",
                "other" => "[package]\nname = \"laravel-rust\"\n\n[dependencies]\naxum = \"0.8\"\n",
                "broken" => "{ not json",
                _ => "{}",
            });
        }

        Assert.Equal(expected, (await _inspector.RecogniseAsync(_directory.Path, Shipped()))?.Type.Value);
    }

    [Theory]
    [InlineData("[dependencies]\nlaravel-rust = \"0.5\"", true)]
    [InlineData("[dependencies] # what it uses\r\n  \"laravel-rust\"={ path = \"../rust\" }", true)]
    [InlineData("[dependencies]\nlaravel-rust.workspace = true", true)]
    [InlineData("[dependencies.laravel-rust]\nversion = \"0.5\"", true)]
    [InlineData("[dependencies]\nlaravel-rust-core = \"0.5\"", false)]
    [InlineData("[dependencies]\n# laravel-rust = \"0.5\"", false)]
    [InlineData("[dev-dependencies]\nlaravel-rust = \"0.5\"", false)]
    [InlineData("[features]\nlaravel-rust = []\n[dependencies]\naxum = \"0.8\"", false)]
    [InlineData("", false)]
    public void A_dependency_is_found_in_toml(string manifest, bool expected) =>
        Assert.Equal(expected, FileSystemProjectInspector.NamesInToml(manifest.Split('\n'), "laravel-rust"));

    [Theory]
    [InlineData("""{ "scripts": { "dev": "vite" }, "devDependencies": { "vite": "^7" } }""", "npm run dev -- --port {port} --strictPort --host 127.0.0.1")]
    [InlineData("""{ "scripts": { "dev": "next dev" }, "dependencies": { "next": "^16" } }""", "npm run dev")]
    [InlineData("""{ "scripts": { "start": "node server.js" } }""", "npm start")]
    [InlineData("""{ "scripts": { "start": "ng serve" }, "dependencies": { "@angular/core": "^21" } }""", "npm start -- --port {port} --host 127.0.0.1")]
    [InlineData("""{ "scripts": { "build": "tsc" } }""", null)]
    [InlineData("{ not json", null)]
    public async Task What_starts_a_node_project_is_read_from_its_own_list(string manifest, string? expected)
    {
        File.WriteAllText(_directory.File("package.json"), manifest);
        var node = Shipped().Single(type => type.Type.Value == "node");

        Assert.True(node.IsApp);
        Assert.Equal("{port}", node.Environment["PORT"]);
        Assert.Equal(expected, (await _inspector.ProcessesAsync(_directory.Path, node)).SingleOrDefault()?.Command);
    }

    [Fact]
    public async Task A_laravel_project_can_have_a_worker_and_nothing_of_it_is_on_by_itself()
    {
        File.WriteAllText(_directory.File("package.json"), """{ "scripts": { "dev": "vite" } }""");
        File.WriteAllText(_directory.File("composer.json"), LaravelManifest);
        var laravel = Shipped().Single(type => type.Type.Value == "laravel");

        var processes = await _inspector.ProcessesAsync(_directory.Path, laravel);

        Assert.False(laravel.IsApp);
        Assert.Equal(["queue", "schedule", "vite"], processes.Select(process => process.Id));
        Assert.DoesNotContain(processes, process => process.IsOn);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "processes": [ { "id": "../x", "command": "y" } ] } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "processes": [ { "id": "x", "command": "" } ] } ] }""")]
    [InlineData("""{ "types": [] }""")]
    [InlineData("""{ "types": [ { "id": "any", "name": "Fits everything" } ] }""")]
    [InlineData("""{ "types": [ { "id": "Bad Id", "name": "x", "all": ["a"] } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["../secret"] } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "any": ["C:/Windows/win.ini"] } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "requires": { "file": "a.json" } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "needs": [[]] } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "uses": [["Not An Id"]] } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "create": { "fetch": [] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "create": { "fetch": [{ "download": "http://example.test/a.zip" }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "create": { "fetch": [{ "run": "../evil" }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "create": { "fetch": [{ "run": "a", "download": "https://example.test/a.zip" }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "create": { "fetch": [{ "run": "a", "with": [] }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "create": { "fetch": [{ "run": "a", "makes": "../b" }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "create": { "fetch": [{ "run": "a", "makes": "b/c" }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "create": { "fetch": [{ "run": "a", "minutes": 999 }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "create": { "fetch": [{ "run": "a" }], "finish": [{ "run": "a", "with": ["Not An Id"] }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "settings": { "file": "../a", "format": "env" } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "settings": { "file": "a", "format": "xml" } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "restore": { "files": [{ "minutes": 1 }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "restore": { "files": [{ "run": "a", "gives": ["../b"] }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "restore": { "files": [{ "run": "a", "by": "Not An Id" }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "restore": { "files": [{ "run": "a", "where": { "file": "../b" } }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "restore": { "files": [{ "run": "a", "places": [{ "folder": "ApplicationData", "relative": "../b" }] }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "restore": { "finish": [{ "gives": ["b"] }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "restore": { "runs": [{ "program": "../b", "by": "node" }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "restore": { "files": [{ "run": "a", "instead": "b" }] } } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "logs": [{ "file": "../b.log" }] } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "logs": [{ "file": "*/b.log" }] } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "logs": [{ "file": "b.log", "needs": ["X"] }] } ] }""")]
    [InlineData("""{ "types": [ { "id": "x", "name": "x", "all": ["a"], "settings": { "file": "a", "format": "env", "fileDatabases": [{ "file": "b" }] } } ] }""")]
    public void A_wrong_list_is_refused_as_a_whole(string content) =>
        Assert.Equal(ProblemCodes.ProjectTypesUnreadable, Assert.Single(DeclaredProjectTypes.Parse(content).Problems).Code);

    [Fact]
    public void Every_package_a_kind_needs_is_in_the_catalogue()
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "Content", "Declarations");
        var shipped = Directory.GetFiles(folder, "*.json").Select(Path.GetFileNameWithoutExtension).ToHashSet();

        // Or among the servers that have an installer of their own (CR-107).
        shipped.UnionWith(OutsideServersTests.Shipped().Select(kind => kind.Id.Value));

        Assert.All(
            Shipped().SelectMany(type => type.Needs.Concat(type.Uses).Concat(type.Create?.Needs ?? [])
                .Concat(type.Settings?.With.Select(settings => settings.Packages) ?? [])).SelectMany(group => group)
                .Concat(Brought()),
            package => Assert.Contains(package.Value, shipped));

        static IEnumerable<PackageId> Brought() => Shipped().Where(type => type.Restore is not null).SelectMany(type =>
            type.Restore!.Files.Concat(type.Restore.Finish).Select(work => work.By).OfType<PackageId>()
                .Concat(type.Restore.Runs.Select(needed => needed.By)));
    }

    /// <summary>
    /// Laravel puts the address between brackets, so whatever is written behind it becomes a part of the name of a server
    /// that nobody has (CR-107).
    /// </summary>
    [Fact]
    public void The_address_of_a_server_that_somebody_else_installed_is_written_as_it_is()
    {
        var part = Shipped().Single(type => type.Type.Value == "laravel").Settings!.With.Single(settings => settings.Module is not null);

        Assert.Equal("{server}", part.Values["DB_HOST"]);
        Assert.Equal((string.Empty, "{user}", "{password}"), (part.Values["DB_PORT"], part.Values["DB_USERNAME"], part.Values["DB_PASSWORD"]));
        Assert.Equal(("php", "pdo_sqlsrv"), (part.Module!.Package.Value, part.Module.Name));
    }

    private static IReadOnlyList<ProjectTypeMarks> Shipped()
    {
        var parsed = DeclaredProjectTypes.Parse(
            File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "ProjectTypes.json")));

        Assert.True(parsed.IsSuccess);
        return parsed.Value!;
    }
}
