using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Projects;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Projects;

/// <summary>The file in a Project's folder that describes its environment (CR-69).</summary>
public sealed class ProjectBlueprintFileTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly ProjectBlueprintFile _file = new(NullLogger<ProjectBlueprintFile>.Instance);

    public void Dispose() => _directory.Dispose();

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    [Fact]
    public async Task It_is_read_back_as_it_was_written_and_people_can_read_it()
    {
        Assert.Null((await _file.ReadAsync(_directory.Path)).Value);

        var path = (await _file.WriteAsync(_directory.Path, new ProjectBlueprint
        {
            Name = "متجر & Co",
            Type = ProjectType.TryCreate("laravel", out var type) ? type : null,
            Packages = [new WantedPackage(Id("php"), "8.5.9"), new WantedPackage(Id("nginx"), "1.31.11")],
            Modules = new Dictionary<PackageId, IReadOnlyList<string>> { [Id("php")] = ["gd", "intl"] },
            Database = "my_shop",
            Settings = new Dictionary<string, string> { ["publicFolder"] = "web" },
        })).Value!;

        Assert.Contains("متجر & Co", File.ReadAllText(path));
        Assert.Single(Directory.GetFiles(_directory.Path));

        var read = (await _file.ReadAsync(_directory.Path)).Value!;
        Assert.Equal([new WantedPackage(Id("php"), "8.5.9"), new WantedPackage(Id("nginx"), "1.31.11")], read.Packages);
        Assert.Equal(["gd", "intl"], read.Modules[Id("php")]);
        Assert.Equal(("متجر & Co", "laravel", "my_shop", "web"), (read.Name, read.Type?.Value, read.Database, read.Settings["publicFolder"]));
    }

    [Theory]
    [InlineData("not json", ProblemCodes.BlueprintUnreadable)]
    [InlineData("""{ "packages": { "php": "8.5.9" } }""", ProblemCodes.BlueprintUnreadable)]
    [InlineData("""{ "devserver": 9, "packages": {} }""", ProblemCodes.BlueprintTooNew)]
    [InlineData("""{ "devserver": 1, "packages": { "../php": "8.5.9" } }""", ProblemCodes.BlueprintUnreadable)]
    [InlineData("""{ "devserver": 1, "packages": { "php": "https://example.test/php.zip" } }""", ProblemCodes.BlueprintUnreadable)]
    [InlineData("""{ "devserver": 1, "extensions": { "php": ["gd\nauto_prepend_file=x"] } }""", ProblemCodes.BlueprintUnreadable)]
    public async Task One_that_says_something_else_is_refused_as_a_whole(string text, string code)
    {
        File.WriteAllText(_directory.File(_file.Name), text);

        Assert.Equal(code, Assert.Single((await _file.ReadAsync(_directory.Path)).Problems).Code);
    }
}
