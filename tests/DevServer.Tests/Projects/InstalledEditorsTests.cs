using DevServer.Core.Abstractions;
using DevServer.Infrastructure.Projects;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Projects;

/// <summary>The programs people write code in: what is shipped about them, and finding them.</summary>
public sealed class InstalledEditorsTests
{
    private static string Shipped() => File.ReadAllText(RepositoryFiles.Path("src", "DevServer.App", "Content", "ProjectTypes.json"));

    [Fact]
    public void The_shipped_list_can_be_read_and_knows_the_three()
    {
        var editors = DeclaredEditors.Parse(Shipped());

        Assert.Equal(["Visual Studio Code", "PhpStorm", "Cursor"], editors!.Select(editor => editor.Name));
    }

    [Theory]
    [InlineData("""{"editors":[{"id":"a","name":"A","program":"..\\a.exe","places":["%X%/a"]}]}""")]
    [InlineData("""{"editors":[{"id":"a","name":"A","program":"a.cmd","places":["%X%/a"]}]}""")]
    [InlineData("""{"editors":[{"id":"a","name":"A","program":"a.exe","places":["C:/a"]}]}""")]
    [InlineData("""{"editors":[{"id":"a","name":"A","program":"a.exe","places":["%X%/../a"]}]}""")]
    [InlineData("""{"editors":[{"id":"a","name":"A","program":"a.exe","places":[]}]}""")]
    [InlineData("not json")]
    public void A_list_that_leads_somewhere_else_is_refused(string content) => Assert.Null(DeclaredEditors.Parse(content));

    [Fact]
    public async Task Each_is_found_where_its_installer_puts_it_and_the_newest_of_several()
    {
        using var directory = new TemporaryDirectory();
        var code = Program(directory, "Local/Programs/Microsoft VS Code/Code.exe", 1);
        Program(directory, "Files/JetBrains/PhpStorm 2025.3/bin/phpstorm64.exe", 2);
        var storm = Program(directory, "Files/JetBrains/PhpStorm 2026.2/bin/phpstorm64.exe", 3);

        var found = await Finder(directory, _ => null).FindAsync();

        Assert.Equal([("vscode", code), ("phpstorm", storm)], found.Select(editor => (editor.Id, editor.Path)));
    }

    [Fact]
    public async Task One_in_a_folder_of_its_own_is_found_through_Windows_and_only_when_it_is_that_one()
    {
        using var directory = new TemporaryDirectory();
        var cursor = Program(directory, "my tools/Cursor.exe", 1);
        var other = Program(directory, "my tools/else.exe", 1);

        var found = await Finder(directory, program => program switch
        {
            "Cursor.exe" => $"\"{cursor}\" \"%1\"",
            "Code.exe" => $"\"{other}\" \"%1\"",
            _ => "\"C:\\nowhere\\phpstorm64.exe\" \"%1\"",
        }).FindAsync();

        Assert.Equal(cursor, Assert.Single(found).Path);
    }

    [Fact]
    public void The_folder_is_one_argument_and_one_that_is_gone_starts_nothing()
    {
        var editor = new Editor("a", "A", @"C:\a.exe");
        var start = InstalledEditors.Compose(editor, @"D:\my work & more\shop");

        Assert.Equal([@"D:\my work & more\shop"], start.ArgumentList);
        Assert.False(start.UseShellExecute);

        using var directory = new TemporaryDirectory();
        Assert.False(Finder(directory, _ => null).Open(editor, Path.Combine(directory.Path, "gone")));
        Assert.False(Finder(directory, _ => null).Open(editor with { Path = Path.Combine(directory.Path, "gone.exe") }, directory.Path));
    }

    private static string Program(TemporaryDirectory directory, string path, int day)
    {
        var full = Path.GetFullPath(Path.Combine(directory.Path, path));
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, string.Empty);
        File.SetLastWriteTimeUtc(full, new DateTime(2026, 1, day, 0, 0, 0, DateTimeKind.Utc));
        return full;
    }

    private static InstalledEditors Finder(TemporaryDirectory directory, Func<string, string?> command) => new(
        new Known(DeclaredEditors.Parse(Shipped())!),
        NullLogger<InstalledEditors>.Instance,
        command,
        place => place
            .Replace("%LOCALAPPDATA%", Path.Combine(directory.Path, "Local"), StringComparison.Ordinal)
            .Replace("%ProgramFiles%", Path.Combine(directory.Path, "Files"), StringComparison.Ordinal));

    private sealed class Known(IReadOnlyList<KnownEditor> editors) : IEditorSource
    {
        public Task<IReadOnlyList<KnownEditor>> ReadAsync(CancellationToken cancellationToken = default) => Task.FromResult(editors);
    }
}
