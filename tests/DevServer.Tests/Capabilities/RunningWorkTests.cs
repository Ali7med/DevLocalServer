using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>The one list of what must not be cut off (14-SOLUTION_ARCHITECTURE.md section 15.2).</summary>
public sealed class RunningWorkTests
{
    private static readonly PackageId Acme = PackageId.TryCreate("acme", out var id) ? id.Value : default;

    private readonly PackageActivity _packages = new();
    private readonly RunningWork _work;
    private int _changes;

    public RunningWorkTests()
    {
        _work = new RunningWork(
            _packages, new FakePackageIndexSource { Packages = [FakePackageIndexSource.Summary("acme", PackageType.Runtime, "1") with { Name = "Acme Server" }] });
        _work.Changed += (_, _) => _changes++;
    }

    [Fact]
    public void What_is_done_with_a_package_is_in_it_under_the_name_the_user_knows()
    {
        using (var installing = _packages.Begin(Acme, PackageWorkKind.Install))
        {
            var only = Assert.Single(_work.Current);
            Assert.Equal((RunningWorkKind.InstallPackage, "Acme Server", true, Acme), (only.Kind, only.Name, only.CanStop, only.Package!.Value));

            _work.Stop(only.Id);
            Assert.True(installing.Token.IsCancellationRequested);

            // It has ended when it says so, not when it was asked.
            Assert.Single(_work.Current);
        }

        Assert.Empty(_work.Current);
        Assert.Equal(2, _changes);
    }

    [Fact]
    public void Each_is_stopped_by_itself()
    {
        using var backup = _work.Begin(RunningWorkKind.BackUpDatabase, "shop");
        using var import = _work.Begin(RunningWorkKind.Import, "Old tool");

        _work.Stop(_work.Current.Single(work => work.Name == "shop").Id);

        Assert.True(backup.Token.IsCancellationRequested);
        Assert.False(import.Token.IsCancellationRequested);
        Assert.Equal(["shop", "Old tool"], _work.Current.Select(work => work.Name));
    }

    [Fact]
    public void After_its_point_of_no_return_nothing_stops_it()
    {
        using var restore = _work.Begin(RunningWorkKind.RestoreDatabase, "shop");
        Assert.True(Assert.Single(_work.Current).CanStop);
        var before = _changes;

        Assert.True(restore.Commit());
        Assert.False(Assert.Single(_work.Current).CanStop);
        Assert.Equal(before + 1, _changes);

        _work.Stop(_work.Current[0].Id);
        Assert.False(restore.Token.IsCancellationRequested);
    }

    [Fact]
    public void What_was_stopped_first_does_not_pass_that_point()
    {
        using var restore = _work.Begin(RunningWorkKind.RestoreDatabase, "shop");

        _work.Stop(_work.Current[0].Id);

        Assert.False(restore.Commit());
    }

    [Fact]
    public async Task Setting_up_a_project_from_its_own_file_is_in_it()
    {
        var project = new Project
        {
            Id = ProjectId.New(), Name = "Shop", Location = "shop", Type = ProjectType.TryCreate("acme", out var type) ? type.Value : default,
            Origin = ProjectOrigin.Imported, RegisteredAt = DateTimeOffset.UnixEpoch,
        };
        var file = new Unreadable(() => _work.Current);

        // It ends at once, because its file says nothing. Until then it is in the list.
        await new ProjectBlueprints(
            file, new FakeProjectOperations().With(project), null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, null!, new ProjectActivity(), _work)
            .BuildAsync(project.Id);

        Assert.Equal((RunningWorkKind.PrepareProject, "Shop"), Assert.Single(file.Seen.Select(work => (work.Kind, work.Name))));
        Assert.Empty(_work.Current);
    }

    private sealed class Unreadable(Func<IReadOnlyList<RunningWorkItem>> running) : IProjectBlueprintFile
    {
        public IReadOnlyList<RunningWorkItem> Seen { get; private set; } = [];

        public string Name => "file";

        public Task<OperationResult<ProjectBlueprint?>> ReadAsync(string folder, CancellationToken cancellationToken = default)
        {
            Seen = running();
            return Task.FromResult(OperationResult<ProjectBlueprint?>.Success(null));
        }

        public Task<OperationResult<string>> WriteAsync(string folder, ProjectBlueprint blueprint, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }

    [Fact]
    public void Stopping_what_is_over_does_nothing()
    {
        var backup = _work.Begin(RunningWorkKind.BackUpDatabase, "shop");
        var id = _work.Current[0].Id;
        backup.Dispose();
        backup.Dispose();

        _work.Stop(id);

        Assert.Empty(_work.Current);
        Assert.Equal(2, _changes);
    }
}
