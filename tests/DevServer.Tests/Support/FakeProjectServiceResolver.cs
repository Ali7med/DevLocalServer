using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>
/// CR-43's Category A resolver, arranged: what a Project's Environment supplies, already
/// resolved into startable subjects.
/// </summary>
/// <remarks>
/// <para>
/// Stated rather than derived. The real resolver reads an assignment, an Environment, an
/// installation record per supplied Package and that installation's configuration values —
/// four readings whose correctness is <c>ProjectServiceResolverTests</c>'s subject. A test of
/// what a Project <em>start</em> does with the answer has no business re-deriving it, and a
/// double that did would fail for reasons that have nothing to do with starting.
/// </para>
/// <para>
/// Insertion order is preserved, because it is a fact under test: CR-46(a) settles ties in the
/// derived order by the order the Environment lists what it supplies, and a resolver that
/// reordered would hide the bug it exists to expose.
/// </para>
/// </remarks>
internal sealed class FakeProjectServiceResolver : IProjectServiceResolver
{
    private readonly Dictionary<ProjectId, List<ServiceSubject>> _subjects = [];

    /// <summary>When set, every resolution refuses with it and answers nothing.</summary>
    public Problem? Refusal { get; init; }

    /// <summary>How many times a resolution was asked for.</summary>
    public int Resolutions { get; private set; }

    /// <summary>Adds one startable subject to what a Project resolves to.</summary>
    public FakeProjectServiceResolver Supplying(
        ProjectId projectId,
        PackageId packageId,
        string version = "1.0.0")
    {
        if (!_subjects.TryGetValue(projectId, out var list))
        {
            list = [];
            _subjects[projectId] = list;
        }

        list.Add(new ServiceSubject
        {
            Installation = new InstallationRecord
            {
                PackageId = packageId,
                Version = version,
                InstallRoot = Path.Combine(Path.GetTempPath(), packageId.Value, version),
                DeclarationRevision = "1",
                InstalledAt = DateTimeOffset.UnixEpoch,
                CreatedPaths = [],
            },
        });

        return this;
    }

    public Task<OperationResult<IReadOnlyList<ServiceSubject>>> ResolveAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default)
    {
        Resolutions++;

        if (Refusal is { } refusal)
        {
            return Task.FromResult(OperationResult<IReadOnlyList<ServiceSubject>>.Failure(refusal));
        }

        IReadOnlyList<ServiceSubject> resolved =
            _subjects.TryGetValue(projectId, out var list) ? [.. list] : [];

        return Task.FromResult(OperationResult<IReadOnlyList<ServiceSubject>>.Success(resolved));
    }
}
