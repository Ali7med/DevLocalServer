using DevServer.Core.Domain;
using DevServer.Infrastructure.Sharing;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Projects;

/// <summary>The window and the program AI tools start know the same public names (CR-73, CR-74).</summary>
public sealed class PublicNamesTests : IDisposable
{
    private const string Name = "quiet-river.trycloudflare.com";

    private readonly TemporaryDirectory _directory = new();
    private readonly ProjectId _project = ProjectId.New();

    public void Dispose() => _directory.Dispose();

    /// <summary>Another one knows nothing but the folder, as another process does.</summary>
    private PublicNames Process() => new(TestAppPaths.At(_directory.Path), NullLogger<PublicNames>.Instance);

    private string FileOf(ProjectId project) => Path.Combine(TestAppPaths.At(_directory.Path).DataDirectory, "shared", project.Value + ".name");

    [Fact]
    public void Another_process_sees_a_name_for_as_long_as_it_is_used()
    {
        using var window = Process();
        using var other = Process();
        Assert.Null(other.NameOf(_project));

        Assert.True(window.Set(_project, Name));
        Assert.Equal((Name, Name), (window.NameOf(_project), other.NameOf(_project)));
        Assert.Null(other.NameOf(ProjectId.New()));

        Assert.True(window.Set(_project, "other-hill.trycloudflare.com"));
        Assert.Equal("other-hill.trycloudflare.com", other.NameOf(_project));

        // Only who set it can end it.
        other.Remove(_project);
        Assert.NotNull(other.NameOf(_project));

        window.Remove(_project);
        Assert.Null(window.NameOf(_project));
        Assert.Null(other.NameOf(_project));
        Assert.False(File.Exists(FileOf(_project)));
    }

    [Fact]
    public void A_name_ends_with_the_process_that_set_it()
    {
        var window = Process();
        using var other = Process();
        window.Set(_project, Name);

        window.Dispose();

        Assert.Null(other.NameOf(_project));
        Assert.False(File.Exists(FileOf(_project)));
    }

    [Fact]
    public void One_that_was_left_behind_is_ignored_and_deleted()
    {
        // As after a power cut: the file is there and nobody holds it.
        Directory.CreateDirectory(Path.GetDirectoryName(FileOf(_project))!);
        File.WriteAllText(FileOf(_project), Name);
        using var window = Process();

        Assert.Null(window.NameOf(_project));
        Assert.False(File.Exists(FileOf(_project)));

        File.WriteAllText(FileOf(_project), Name);
        Assert.True(window.Set(_project, "other-hill.trycloudflare.com"));
        Assert.Equal("other-hill.trycloudflare.com", Process().NameOf(_project));
    }

    [Fact]
    public void Two_windows_cannot_name_one_project_and_what_is_no_name_is_not_used()
    {
        using var window = Process();
        using var other = Process();
        window.Set(_project, Name);
        Assert.False(other.Set(_project, "other-hill.trycloudflare.com"));
        Assert.Equal(Name, other.NameOf(_project));

        window.Set(_project, "a; } server { listen 80");
        Assert.Null(other.NameOf(_project));
    }
}
