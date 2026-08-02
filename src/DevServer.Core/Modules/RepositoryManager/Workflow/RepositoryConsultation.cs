using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.RepositoryManager.Workflow;

/// <summary>
/// One pass over the configured repositories, in which a repository that cannot answer is
/// reported by name and the remaining ones still do.
/// </summary>
/// <remarks>
/// <para>
/// <b>Why this type exists.</b> `06` requires an unavailable repository to be notified to
/// the user, and Section 12.4 makes it "a reported condition, not a failure of the
/// application". A condition that is <em>reported</em> is a condition the operation
/// survives. Before this type, a collaborator that threw took the whole search or version
/// listing with it: the user got an exception instead of a list, and nothing said which
/// repository had been at fault. Both workflows now consult through here, so the isolation
/// is one piece of code rather than a habit each workflow has to remember.
/// </para>
/// <para>
/// <b>What `06` says, and what is read into it (Rule 10).</b> `06`'s Repository
/// Availability clause states exactly two things: an unavailable repository is notified,
/// and the failure of one repository must not corrupt previously installed Packages. It
/// does <em>not</em> say in terms that the other repositories must still answer. That is
/// the reading taken here, and it is taken because it is the only one under which §12.4's
/// "a reported condition, not a failure of the application" has any content — an
/// unavailability that aborts the operation is a failure of the application by any
/// definition the user would recognize. Section 13.1 rule 4 already settles the identical
/// question on the diagnostics side: a failing detector does not abort the run, and the
/// failure is itself reported.
/// </para>
/// <para>
/// <b>Isolation is per configured repository, and one backing may serve several of
/// them.</b> CR-6 answers that the Local Cache Repository is the application's own
/// download directory — one directory, one cache contract. The definitions file may
/// nonetheless name more than one repository of that kind, and when the cache cannot
/// answer, <em>every</em> repository resting on it is reported unavailable rather than
/// one chosen arbitrarily. Naming only the first would tell the user a repository is
/// healthy while the thing behind it is not. The Official Repository is the shipped
/// catalog by the same answer, and its failures are attributed the same way.
/// </para>
/// <para>
/// <b>A repository that is down is not a repository that is switched off.</b> The two
/// stay separate everywhere in this type, because they are opposite advice: one is a
/// setting the user changes, the other is a condition they cannot. Nothing here probes
/// the network or the file system to <em>discover</em> unavailability — that would turn
/// opening a screen into traffic and IO nobody asked for (Section 12.2). It reports the
/// failures the work of answering actually ran into.
/// </para>
/// <para>
/// <b>Cancellation is never a repository failure.</b> An <see cref="OperationCanceledException"/>
/// travels out untouched. Swallowing it would report a user who closed a screen as a
/// broken repository, and the report would look permanent.
/// </para>
/// </remarks>
internal sealed class RepositoryConsultation
{
    private readonly IArtifactCache _cache;
    private readonly ILogger _log;

    /// <summary>Every condition met while consulting, in the order it was met.</summary>
    private readonly List<Problem> _problems;

    private readonly IReadOnlyList<RepositoryDefinition> _definitions;

    /// <summary>Developer-facing reason the catalog threw, or null when it did not.</summary>
    private readonly string? _catalogFailure;

    /// <summary>Developer-facing reason the cache threw, or null while it is answering.</summary>
    private string? _cacheFailure;

    private RepositoryConsultation(
        IArtifactCache cache,
        ILogger log,
        List<Problem> problems,
        IReadOnlyList<RepositoryDefinition> definitions,
        OperationResult<IReadOnlyList<PackageSummary>> catalog,
        string? catalogFailure)
    {
        _cache = cache;
        _log = log;
        _problems = problems;
        _definitions = definitions;
        _catalogFailure = catalogFailure;

        Catalog = catalog;
    }

    /// <summary>What the shipped catalog answered, or the reported reason it did not.</summary>
    /// <remarks>
    /// The whole result rather than the summaries, because "the catalog is empty" and "the
    /// catalog could not be read" are different answers and only one of them means the
    /// user should try again (§12.1).
    /// </remarks>
    public OperationResult<IReadOnlyList<PackageSummary>> Catalog { get; }

    /// <summary>The configured repositories, in the order they are consulted.</summary>
    /// <remarks>
    /// Empty when the definitions could not be read. Substituting the shipped defaults
    /// would report a configuration that is not the one in force, which is worse than
    /// reporting none.
    /// </remarks>
    public IReadOnlyList<RepositoryDefinition> Definitions => _definitions;

    /// <summary>Whether a Local Cache Repository is switched on.</summary>
    /// <remarks>
    /// A property of the configuration, not of a version and not of today: it says the user
    /// wants the cache consulted, and says nothing about whether it answered. Whether it
    /// answered is <see cref="CacheUnavailable"/>, and the two are kept apart because
    /// merging them would tell a user who switched the cache off that it was broken.
    /// </remarks>
    public bool IsCacheEnabled =>
        _definitions.Any(definition => definition.Kind == RepositoryKind.LocalCache && definition.Enabled);

    /// <summary>Whether the Official Repository is switched on.</summary>
    public bool IsOfficialEnabled =>
        _definitions.Any(definition => definition.Kind == RepositoryKind.Official && definition.Enabled);

    /// <summary>True once the cache has failed to answer during this consultation.</summary>
    public bool CacheUnavailable => _cacheFailure is not null;

    /// <summary>
    /// Everything reported while consulting: the definitions' own problems, the catalog's,
    /// and one entry naming each repository that could not answer.
    /// </summary>
    /// <remarks>
    /// A snapshot, and meant to be taken at the end. Repository failures are discovered by
    /// the work of answering — a cache that throws does so on the first version it is asked
    /// about — so a caller that copied this list before doing the work would report a clean
    /// consultation and hand back a result the failure had already shaped.
    /// </remarks>
    public IReadOnlyList<Problem> Problems => [.. _problems];

    /// <summary>Reads the definitions and the catalog, surviving either failing.</summary>
    /// <remarks>
    /// <para>
    /// Both reads are guarded, because both are contracts rather than code this module
    /// owns: a realization of either may be backed by a file, a network share or something
    /// that has not been written yet, and a module that assumes its collaborators never
    /// throw is a module whose isolation holds only against the realizations that exist
    /// today.
    /// </para>
    /// <para>
    /// A failure of the <em>definitions</em> names no repository, and deliberately: at that
    /// point this application does not know which repositories exist, and inventing a name
    /// to attach the report to would be inventing configuration.
    /// </para>
    /// </remarks>
    /// <param name="repositories">The configured repository definitions.</param>
    /// <param name="index">The shipped catalog, projected into summaries.</param>
    /// <param name="cache">Answers whether an artifact is already on this machine.</param>
    /// <param name="log">Where the developer-facing account of a failure goes.</param>
    /// <param name="cancellationToken">Cancels the reads; never reported as a failure.</param>
    /// <returns>A consultation the caller then draws its answers from.</returns>
    public static async Task<RepositoryConsultation> OpenAsync(
        IRepositoryDefinitionStore repositories,
        IPackageIndexSource index,
        IArtifactCache cache,
        ILogger log,
        CancellationToken cancellationToken)
    {
        var problems = new List<Problem>();

        OperationResult<IReadOnlyList<RepositoryDefinition>> definitions;

        try
        {
            definitions = await repositories.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            log.LogWarning(ex, "The repository definitions could not be read; no repository is consulted");

            definitions = OperationResult<IReadOnlyList<RepositoryDefinition>>.Failure(Problem.Error(
                ProblemCodes.RepositoryDefinitionsFileUnreadable,
                detail: ex.Message));
        }

        problems.AddRange(definitions.Problems);

        var defined = definitions.IsSuccess && definitions.Value is not null
            ? definitions.Value
            : [];

        OperationResult<IReadOnlyList<PackageSummary>> catalog;
        string? catalogFailure = null;

        try
        {
            catalog = await index.ReadAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // The Official Repository IS the shipped catalog (CR-6), so a catalog this
            // application cannot read is an unavailable repository and is reported as one,
            // named. The alternative — letting the exception out — takes the Local Cache
            // Repository's answer down with it for a fault that was never its.
            log.LogWarning(ex, "The shipped catalog could not be read; the official repository is unavailable");

            catalogFailure = ex.Message;

            var official = defined
                .Where(definition => definition.Kind == RepositoryKind.Official)
                .Select(definition => Unavailable(definition, ex.Message))
                .ToArray();

            // A configuration that defines no official repository leaves nothing to name,
            // and the condition still has to be reported: silence here would lose the one
            // record that the catalog could not be read. It falls back to the code that
            // means exactly that rather than to an unavailability naming no repository,
            // which would be a report the user cannot act on.
            catalog = OperationResult<IReadOnlyList<PackageSummary>>.Failure(
                official.Length > 0
                    ? official
                    : [Problem.Error(ProblemCodes.ConfigurationFileUnreadable, detail: ex.Message)]);
        }

        problems.AddRange(catalog.Problems);

        return new RepositoryConsultation(cache, log, problems, defined, catalog, catalogFailure);
    }

    /// <summary>
    /// Whether an artifact for this version is already on this machine, or false when the
    /// cache could not say.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Presence, never validity — the cache contract cannot answer more and neither can
    /// this (§12.6). What is added here is that a cache which throws is reported rather
    /// than propagated: the version list still comes back, every declared version is still
    /// in it, and the repositories that could not be consulted are named.
    /// </para>
    /// <para>
    /// <b>Asked once per consultation after it fails.</b> A cache that threw on the first
    /// version will throw on the fortieth, and asking again would multiply one condition
    /// into forty identical reports and pay the same timeout for each. So the failure is
    /// recorded once, and every later question is answered "not present" without a call.
    /// </para>
    /// </remarks>
    /// <param name="packageId">The Package the artifact belongs to.</param>
    /// <param name="version">The version being asked about.</param>
    /// <param name="location">The artifact location, as the declaration names it.</param>
    /// <param name="cancellationToken">Cancels the probe; never reported as a failure.</param>
    /// <returns>True when the artifact is present; false when it is not, or was unaskable.</returns>
    public async Task<bool> IsCachedAsync(
        PackageId packageId,
        string version,
        string location,
        CancellationToken cancellationToken)
    {
        if (CacheUnavailable)
        {
            return false;
        }

        try
        {
            return await _cache
                .ContainsAsync(packageId, version, location, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _cacheFailure = ex.Message;

            _log.LogWarning(
                ex,
                "The local cache could not be consulted for {Package} {Version}; the remaining repositories still answer",
                packageId.Value,
                version);

            foreach (var definition in _definitions.Where(entry => entry.Kind == RepositoryKind.LocalCache))
            {
                _problems.Add(Unavailable(definition, ex.Message));
            }

            return false;
        }
    }

    /// <summary>
    /// Turns the definitions and everything this consultation ran into into one status per
    /// repository.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="RepositoryStatus.Enabled"/> and <see cref="RepositoryStatus.Reachable"/>
    /// are computed from different things and never from each other. Disabled is a choice
    /// and unreachable is a condition: a disabled repository whose catalog reads perfectly
    /// well is reported enabled-false and reachable-true, because merging them would tell a
    /// user their network had failed when they had switched the repository off themselves.
    /// </para>
    /// <para>
    /// The local cache is judged on whether the definition names a directory and on whether
    /// the cache answered when it was asked. This layer still asks the file system nothing
    /// of its own (Rule 3) — a cache directory that has gone missing without throwing
    /// surfaces per version, as an artifact that is not present, rather than as a repository
    /// this application claims to have inspected.
    /// </para>
    /// <para>
    /// Idempotent, and a pure function of what has been recorded. It may be called before or
    /// after the answers are drawn without changing what the other call would have said.
    /// </para>
    /// </remarks>
    /// <returns>One status per configured repository, in configured order.</returns>
    public IReadOnlyList<RepositoryStatus> Describe()
    {
        if (_definitions.Count == 0)
        {
            // No definitions read means no repositories to describe. Inventing the two the
            // application ships with would report a configuration that was not the one in
            // force, which is worse than reporting none.
            return [];
        }

        var catalogReadable = Catalog.IsSuccess && Catalog.Value is not null;
        var catalogProblem = Catalog.Problems.Count > 0 ? Catalog.Problems[0] : null;

        var described = new List<RepositoryStatus>(_definitions.Count);

        foreach (var definition in _definitions)
        {
            var reachable = definition.Kind switch
            {
                RepositoryKind.Official => catalogReadable,
                RepositoryKind.LocalCache =>
                    !string.IsNullOrWhiteSpace(definition.Directory) && !CacheUnavailable,
                _ => false,
            };

            described.Add(new RepositoryStatus
            {
                Id = definition.Id,
                Kind = definition.Kind,
                Enabled = definition.Enabled,
                Reachable = reachable,
                Problem = reachable ? null : Explain(definition, catalogProblem),
            });
        }

        return described;
    }

    /// <summary>The condition behind an unreachable repository.</summary>
    /// <remarks>
    /// A repository that threw is explained with the code `06`'s availability clause calls
    /// for, naming itself. Everything else keeps the account the failing part already gave:
    /// a generic substitute would replace the one sentence in the log that says which file
    /// could not be read.
    /// </remarks>
    private Problem Explain(RepositoryDefinition definition, Problem? catalogProblem) =>
        definition.Kind switch
        {
            RepositoryKind.Official when _catalogFailure is not null =>
                Unavailable(definition, _catalogFailure),

            RepositoryKind.Official => catalogProblem ?? Problem.Error(
                ProblemCodes.ConfigurationFileUnreadable,
                component: definition.Id,
                detail: "The shipped catalog could not be read."),

            RepositoryKind.LocalCache when _cacheFailure is not null =>
                Unavailable(definition, _cacheFailure),

            RepositoryKind.LocalCache => Problem.Error(
                ProblemCodes.RepositoryCachePathRejected,
                component: definition.Id,
                detail: "The definition names no directory, so no cache path can be formed."),

            _ => Problem.Error(
                ProblemCodes.ConfigurationFileCorrupt,
                component: definition.Id,
                detail: "The definition names a repository kind this build does not consult."),
        };

    /// <summary>One repository, named, that could not be consulted.</summary>
    /// <remarks>
    /// The identifier goes in <see cref="Problem.Component"/> and the exception's account
    /// goes in <see cref="Problem.Detail"/>, which never reaches the screen (`11`). A report
    /// that named no repository would satisfy the letter of "notify the user" and leave them
    /// with nothing to act on.
    /// </remarks>
    private static Problem Unavailable(RepositoryDefinition definition, string detail) =>
        Problem.Error(
            ProblemCodes.RepositoryUnavailable,
            component: definition.Id,
            detail: detail);
}
