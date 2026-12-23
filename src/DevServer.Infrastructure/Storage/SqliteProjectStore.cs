using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Results;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Storage;

// The conditions this store reports live in DevServer.Core.Results.ProblemCodes, under the
// `project.*` group, alongside the ones the Project Manager raises about the same subject.
// They are not declared here: one registry is what makes "does every code this build can
// report have text in both languages" a question one file answers, and a code that never
// reaches the registry reaches the user as the generic "an unrecognized condition was
// reported" instead — a screen that looks finished while saying nothing.

/// <summary>
/// Registered Projects, on the operational store (10-TECHNOLOGY_STACK.md: SQLite).
/// </summary>
/// <remarks>
/// <para>
/// <b>SQLite because `10` says so by name.</b> Registered Projects is one of the entries on
/// its SQLite list, and CR-5 confirms the rule underneath that list — operational data never
/// in JSON, human-editable configuration never in SQLite. A registration is a record this
/// application creates and deletes through its own interface; the values a developer opens
/// and edits are the Project's configuration, and those are one JSON file per Project,
/// outside this database entirely.
/// </para>
/// <para>
/// <b>No status is stored</b>, for the reason `14` §21 gives about the identical sentence in
/// `05`: a stored status is correct until something stops, and is thereafter a row asserting
/// <c>Running</c> about a Project that is not. Status is reported by the module, computed
/// each time it is asked for. What <see cref="IStartedProjects"/> keeps here is what the user asked
/// for, which no reading of the machine can say.
/// </para>
/// <para>
/// <b>This type cannot touch the user's files.</b> It holds a connection and nothing else —
/// no file system, no remover. `04` requires that removing a Project not delete the project
/// files, and the strongest form of that guarantee is a store whose
/// <see cref="RemoveAsync"/> is a <c>DELETE</c> against one row and has no other capability
/// available to it.
/// </para>
/// <para>
/// The table lives in the same database as the rest of the operational data and is created
/// by the migration list, not by this type. A store that creates its own tables on first use
/// has two schema authorities, and the one that runs second wins by accident
/// (14-SOLUTION_ARCHITECTURE.md §10.6).
/// </para>
/// <para>
/// Nothing here throws for an expected condition. A caller that has to react to a failed
/// write needs a value it can inspect rather than an exception it may not catch (§17.3).
/// </para>
/// <para>
/// Like <see cref="SqliteEnvironmentStore"/> this type holds no open connection: connections
/// are pooled by the provider, so open-use-dispose per operation is correct, and a
/// long-lived connection would serialize every caller through one handle and hold a write
/// lock across idle time. The provider is synchronous underneath, so each asynchronous
/// member hands the synchronous body to <c>Task.Run</c> rather than awaiting inside it —
/// there is no continuation for a caller to configure, and the calling thread is still never
/// blocked.
/// </para>
/// </remarks>
internal sealed class SqliteProjectStore : IProjectStore, IStartedProjects
{
    /// <summary>Names this store in a <see cref="Problem"/>; never a file path.</summary>
    /// <remarks>
    /// 11-NON_FUNCTIONAL_REQUIREMENTS.md forbids surfacing internals, and a component that
    /// reads as a location invites exactly that.
    /// </remarks>
    private const string Component = "ProjectStore";

    /// <summary>ISO-8601, always UTC, always seven fractional digits.</summary>
    /// <remarks>
    /// The same fixed width every other table in this database uses, so everything sorts in
    /// one chronology and a report that interleaves them stays in it. A format that dropped
    /// trailing zeros would sort "…:00.1Z" after "…:00.05Z".
    /// </remarks>
    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    private const string SelectProjects =
        """
        SELECT ProjectId, Name, Location, ProjectType, Origin, RegisteredAt
        FROM RegisteredProject
        """;

    /// <summary>Every Project, by name.</summary>
    /// <remarks>
    /// The identifier breaks the tie, because `04` lets two Projects share a name and two
    /// rows the engine considers equal may arrive in either order. Rule 12: the same store
    /// answers the same question the same way, so the order is fixed here rather than left
    /// to the engine.
    /// </remarks>
    private const string SelectAll = SelectProjects + "\nORDER BY Name, ProjectId;";

    private const string SelectOne = SelectProjects + "\nWHERE ProjectId = $ProjectId;";

    private readonly IAppPaths _paths;
    private readonly IOperationalStore _store;
    private readonly ILogger<SqliteProjectStore> _log;

    /// <summary>Creates the store over the application's operational database.</summary>
    public SqliteProjectStore(
        IAppPaths paths,
        IOperationalStore store,
        ILogger<SqliteProjectStore> log)
    {
        _paths = paths;
        _store = store;
        _log = log;
    }

    /// <inheritdoc />
    public Task<OperationResult<Project>> GetAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Get(projectId), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<Project>> GetAllAsync(CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<Project>>(() => GetAll(), cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult> AddAsync(
        Project project,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);

        return Task.Run(() => Add(project), cancellationToken);
    }

    /// <inheritdoc />
    public Task<OperationResult> RemoveAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Remove(projectId), cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult<IReadOnlyList<PackageRequirement>>> GetRequirementsAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => GetRequirements(projectId), cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult> SetRequirementsAsync(
        ProjectId projectId,
        IReadOnlyList<PackageRequirement> requirements,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(requirements);

        return Task.Run(() => SetRequirements(projectId, requirements), cancellationToken);
    }

    /// <inheritdoc />
    public Task<OperationResult<EnvironmentId?>> GetAssignedEnvironmentAsync(
        ProjectId projectId,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => GetAssignedEnvironment(projectId), cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult> SetAssignedEnvironmentAsync(
        ProjectId projectId,
        EnvironmentId? environmentId,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => SetAssignedEnvironment(projectId, environmentId), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlySet<ProjectId>> StartedAsync(CancellationToken cancellationToken = default) =>
        Task.Run(Started, cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult> SetStartedAsync(
        ProjectId projectId,
        bool started,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => SetStarted(projectId, started), cancellationToken);

    private IReadOnlySet<ProjectId> Started()
    {
        var started = new HashSet<ProjectId>();

        if (!_store.IsInitialized)
        {
            return started;
        }

        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT ProjectId FROM RegisteredProject WHERE StartRequested = 1;";
            using var reader = command.ExecuteReader();

            while (reader.Read())
            {
                if (ProjectId.TryCreate(reader.GetString(0), out var projectId))
                {
                    started.Add(projectId.Value);
                }
            }
        }
        catch (SqliteException ex)
        {
            _log.LogError(ex, "Which projects were started could not be read");
        }

        return started;
    }

    private OperationResult SetStarted(ProjectId projectId, bool started)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult.Failure(Unavailable(ProblemCodes.ProjectWriteFailed));
        }

        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "UPDATE RegisteredProject SET StartRequested = $Started WHERE ProjectId = $ProjectId;";
            command.Parameters.AddWithValue("$ProjectId", projectId.Value);
            command.Parameters.AddWithValue("$Started", started ? 1 : 0);
            command.ExecuteNonQuery();

            return OperationResult.Success();
        }
        catch (SqliteException ex)
        {
            _log.LogError(ex, "Whether project {ProjectId} was started could not be written", projectId.Value);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectWriteFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    /// <summary>The Packages a Project requires, in the order they were set.</summary>
    /// <remarks>
    /// The registration is confirmed first, so an unknown identifier is reported rather than
    /// answered with an empty list. Both are "no rows" in this table and only one of them
    /// means the caller is holding an identifier nothing answers to — and what a caller does
    /// with "this Project requires nothing" is start it.
    /// </remarks>
    private OperationResult<IReadOnlyList<PackageRequirement>> GetRequirements(ProjectId projectId)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult<IReadOnlyList<PackageRequirement>>.Failure(
                Unavailable(ProblemCodes.ProjectReadFailed));
        }

        try
        {
            using var connection = Open();

            if (!Exists(connection, transaction: null, projectId))
            {
                return OperationResult<IReadOnlyList<PackageRequirement>>.Failure(Problem.Error(
                    ProblemCodes.ProjectNotFound,
                    component: Component,
                    detail: projectId.Value));
            }

            using var command = connection.CreateCommand();

            command.CommandText =
                """
                SELECT PackageId, MinimumVersion, MaximumVersion
                FROM ProjectRequiredPackage
                WHERE ProjectId = $ProjectId
                ORDER BY Ordinal;
                """;

            command.Parameters.AddWithValue("$ProjectId", projectId.Value);

            using var reader = command.ExecuteReader();

            var requirements = new List<PackageRequirement>();

            while (reader.Read())
            {
                var storedPackage = reader.GetString(0);

                if (!PackageId.TryCreate(storedPackage, out var packageId))
                {
                    // Surfaced as a read failure rather than skipped, for the reason a row
                    // with an unparseable project type is: a requirement that quietly
                    // disappears makes an unsatisfiable Project verify clean, which is the
                    // one wrong answer this whole operation exists to prevent.
                    throw new FormatException(
                        $"Stored required package identifier is not valid: '{storedPackage}'.");
                }

                requirements.Add(new PackageRequirement
                {
                    PackageId = packageId.Value,

                    // Null and absent are the same thing here: an unbounded end of the range.
                    Minimum = reader.IsDBNull(1) ? null : reader.GetString(1),
                    Maximum = reader.IsDBNull(2) ? null : reader.GetString(2),
                });
            }

            return OperationResult<IReadOnlyList<PackageRequirement>>.Success(requirements);
        }
        catch (Exception ex) when (ex is SqliteException or FormatException)
        {
            _log.LogError(ex, "Requirements for project {ProjectId} could not be read", projectId.Value);

            return OperationResult<IReadOnlyList<PackageRequirement>>.Failure(Problem.Error(
                ProblemCodes.ProjectReadFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    /// <summary>Replaces a Project's requirements, whole or not at all.</summary>
    /// <remarks>
    /// Delete-then-insert inside one transaction. It is a replacement rather than a merge
    /// because the contract is, and it is transactional because the failure mode otherwise
    /// is the worst one available: the delete succeeding and the insert failing would leave
    /// a Project that requires nothing, which verifies clean and starts against software
    /// that is not there.
    /// </remarks>
    private OperationResult SetRequirements(
        ProjectId projectId,
        IReadOnlyList<PackageRequirement> requirements)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult.Failure(Unavailable(ProblemCodes.ProjectWriteFailed));
        }

        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();

            if (!Exists(connection, transaction, projectId))
            {
                // Refused rather than written. The foreign key would refuse it too, but as a
                // constraint failure that reaches the caller as "the write failed" — and a
                // caller retrying a write that can never succeed is worse than one told the
                // Project is not registered.
                return OperationResult.Failure(Problem.Error(
                    ProblemCodes.ProjectNotFound,
                    component: Component,
                    detail: projectId.Value));
            }

            using (var delete = connection.CreateCommand())
            {
                delete.Transaction = transaction;

                delete.CommandText =
                    """
                    DELETE FROM ProjectRequiredPackage
                    WHERE ProjectId = $ProjectId;
                    """;

                delete.Parameters.AddWithValue("$ProjectId", projectId.Value);
                delete.ExecuteNonQuery();
            }

            for (var ordinal = 0; ordinal < requirements.Count; ordinal++)
            {
                Insert(connection, transaction, projectId, requirements[ordinal], ordinal);
            }

            transaction.Commit();

            return OperationResult.Success();
        }
        catch (SqliteException ex)
        {
            _log.LogError(ex, "Requirements for project {ProjectId} could not be written", projectId.Value);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectWriteFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    /// <summary>The Environment a Project is assigned to, or a reported absence of the Project.</summary>
    /// <remarks>
    /// A single <c>SELECT</c> answers both questions <see cref="Exists"/> and a column read
    /// would otherwise split into two round trips: <see cref="SqliteDataReader"/>'s absence of
    /// rows means the Project is not registered, while a present row whose column is
    /// <see cref="DBNull"/> means it is registered and unassigned. The two must not collapse
    /// into one "nothing" the way <see cref="ProblemCodes.ProjectNotFound"/> and "no
    /// Environment yet" would if this returned a bare nullable instead of a result.
    /// </remarks>
    private OperationResult<EnvironmentId?> GetAssignedEnvironment(ProjectId projectId)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult<EnvironmentId?>.Failure(Unavailable(ProblemCodes.ProjectReadFailed));
        }

        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();

            command.CommandText =
                """
                SELECT EnvironmentId FROM RegisteredProject
                WHERE ProjectId = $ProjectId;
                """;

            command.Parameters.AddWithValue("$ProjectId", projectId.Value);

            var result = command.ExecuteScalar();

            if (result is null)
            {
                return OperationResult<EnvironmentId?>.Failure(Problem.Error(
                    ProblemCodes.ProjectNotFound,
                    component: Component,
                    detail: projectId.Value));
            }

            if (result is DBNull)
            {
                return OperationResult<EnvironmentId?>.Success(null);
            }

            var stored = (string)result;

            if (!EnvironmentId.TryCreate(stored, out var environmentId))
            {
                throw new FormatException($"Stored environment identifier is not valid: '{stored}'.");
            }

            return OperationResult<EnvironmentId?>.Success(environmentId.Value);
        }
        catch (Exception ex) when (ex is SqliteException or FormatException)
        {
            _log.LogError(
                ex,
                "Assigned environment for project {ProjectId} could not be read",
                projectId.Value);

            return OperationResult<EnvironmentId?>.Failure(Problem.Error(
                ProblemCodes.ProjectReadFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    /// <summary>Records, or clears, the Environment a Project is assigned to.</summary>
    /// <remarks>
    /// Whether <paramref name="environmentId"/> names an Environment that exists is not
    /// checked here — <c>ProjectEnvironmentAssigner</c> confirms that through the Environment
    /// Manager, using <c>CanAssignAsync</c>, before this is ever reached. Checking it again
    /// here would be a second definition of "assignable" answering the same question the
    /// module already asked, and the two would eventually disagree.
    /// </remarks>
    private OperationResult SetAssignedEnvironment(ProjectId projectId, EnvironmentId? environmentId)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult.Failure(Unavailable(ProblemCodes.ProjectWriteFailed));
        }

        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();

            if (!Exists(connection, transaction, projectId))
            {
                return OperationResult.Failure(Problem.Error(
                    ProblemCodes.ProjectNotFound,
                    component: Component,
                    detail: projectId.Value));
            }

            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;

                command.CommandText =
                    """
                    UPDATE RegisteredProject
                    SET EnvironmentId = $EnvironmentId
                    WHERE ProjectId = $ProjectId;
                    """;

                command.Parameters.AddWithValue("$ProjectId", projectId.Value);
                command.Parameters.AddWithValue(
                    "$EnvironmentId",
                    (object?)environmentId?.Value ?? DBNull.Value);

                command.ExecuteNonQuery();
            }

            transaction.Commit();

            return OperationResult.Success();
        }
        catch (SqliteException ex)
        {
            _log.LogError(
                ex,
                "Assigned environment for project {ProjectId} could not be written",
                projectId.Value);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectWriteFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    private static void Insert(
        SqliteConnection connection,
        SqliteTransaction transaction,
        ProjectId projectId,
        PackageRequirement requirement,
        int ordinal)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;

        command.CommandText =
            """
            INSERT INTO ProjectRequiredPackage
                (ProjectId, PackageId, MinimumVersion, MaximumVersion, Ordinal)
            VALUES
                ($ProjectId, $PackageId, $MinimumVersion, $MaximumVersion, $Ordinal);
            """;

        command.Parameters.AddWithValue("$ProjectId", projectId.Value);
        command.Parameters.AddWithValue("$PackageId", requirement.PackageId.Value);

        // An absent bound is stored as NULL rather than as an empty string, so that "no
        // lower bound" and "a lower bound that is the empty string" cannot both read back as
        // the same value — the second is not a version and must never look like one.
        command.Parameters.AddWithValue("$MinimumVersion", (object?)requirement.Minimum ?? DBNull.Value);
        command.Parameters.AddWithValue("$MaximumVersion", (object?)requirement.Maximum ?? DBNull.Value);
        command.Parameters.AddWithValue("$Ordinal", ordinal);

        command.ExecuteNonQuery();
    }

    /// <summary>One Project, or a reported absence, or a reported read failure.</summary>
    /// <remarks>
    /// Three outcomes rather than two, because a caller acts differently on each. Merging
    /// "could not be read" into "not there" would have a registration treated as gone on the
    /// strength of a locked file — and what follows a gone registration is a removal.
    /// </remarks>
    private OperationResult<Project> Get(ProjectId projectId)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult<Project>.Failure(Unavailable(ProblemCodes.ProjectReadFailed));
        }

        try
        {
            var found = Query(projectId);

            if (found.Count == 0)
            {
                return OperationResult<Project>.Failure(Problem.Error(
                    ProblemCodes.ProjectNotFound,
                    component: Component,
                    detail: projectId.Value));
            }

            return OperationResult<Project>.Success(found[0]);
        }
        catch (Exception ex) when (ex is SqliteException or FormatException)
        {
            _log.LogError(ex, "Project {ProjectId} could not be read", projectId.Value);

            return OperationResult<Project>.Failure(Problem.Error(
                ProblemCodes.ProjectReadFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    /// <summary>
    /// Every Project, by name.
    /// </summary>
    /// <remarks>
    /// A read that fails has no channel to report on — the contract returns the list itself —
    /// so it is logged and answered as empty, exactly as the installed-package and
    /// Environment stores answer the same question. That is this member's weakest point: a
    /// caller cannot distinguish "none registered" from "the store could not be read". It is
    /// left this way rather than thrown because the alternative is an exception crossing a
    /// boundary the callers do not guard, and anything that has to tell the two apart asks
    /// <see cref="GetAsync"/> about a specific Project, which reports both.
    /// </remarks>
    private List<Project> GetAll()
    {
        if (!_store.IsInitialized)
        {
            _log.LogError(
                "Projects could not be read: the operational store is not initialized ({Code})",
                ProblemCodes.ProjectUnavailable);

            return [];
        }

        try
        {
            return Query(projectId: null);
        }
        catch (Exception ex) when (ex is SqliteException or FormatException)
        {
            _log.LogError(ex, "Projects could not be read");

            return [];
        }
    }

    /// <summary>Runs the read, for one Project or for all of them.</summary>
    /// <remarks>
    /// Deliberately catches nothing. The two callers need different answers to the same
    /// failure — one can report it, the other cannot — so the decision is theirs and not this
    /// method's.
    /// </remarks>
    private List<Project> Query(ProjectId? projectId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();

        if (projectId is { } id)
        {
            command.CommandText = SelectOne;
            command.Parameters.AddWithValue("$ProjectId", id.Value);
        }
        else
        {
            command.CommandText = SelectAll;
        }

        using var reader = command.ExecuteReader();

        var projects = new List<Project>();

        while (reader.Read())
        {
            projects.Add(ReadProject(reader));
        }

        return projects;
    }

    /// <summary>Rebuilds one Project from a row, refusing to guess at anything it cannot parse.</summary>
    /// <remarks>
    /// A row whose identity, type or origin no longer parses is surfaced as a read failure
    /// rather than repaired or skipped. Durable data outlives the build that wrote it: a row
    /// written by a later version, or edited by hand, must not be quietly dropped — a Project
    /// that disappears from the list is a Project the user re-registers, and they would then
    /// have two.
    /// </remarks>
    private static Project ReadProject(SqliteDataReader reader)
    {
        var storedId = reader.GetString(0);

        if (!ProjectId.TryCreate(storedId, out var projectId))
        {
            throw new FormatException($"Stored project identifier is not valid: '{storedId}'.");
        }

        var storedType = reader.GetString(3);

        if (!ProjectType.TryCreate(storedType, out var projectType))
        {
            throw new FormatException($"Stored project type is not valid: '{storedType}'.");
        }

        var storedOrigin = reader.GetString(4);

        // Parsed by name and never by number, so a renumbered enumeration cannot reinterpret
        // rows already written. An unrecognized name is a read failure for the reason above:
        // defaulting it would record a Project as registered when it was imported, which is
        // the one fact about it that cannot be recovered from anywhere else.
        if (!Enum.TryParse<ProjectOrigin>(storedOrigin, ignoreCase: false, out var origin))
        {
            throw new FormatException($"Stored project origin is not valid: '{storedOrigin}'.");
        }

        return new Project
        {
            Id = projectId.Value,
            Name = reader.GetString(1),
            Location = reader.GetString(2),
            Type = projectType.Value,
            Origin = origin,
            RegisteredAt = FromStorage(reader.GetString(5)),
        };
    }

    /// <summary>Writes one newly registered or imported Project.</summary>
    private OperationResult Add(Project project)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult.Failure(Unavailable(ProblemCodes.ProjectWriteFailed));
        }

        if (string.IsNullOrEmpty(project.Type.Value))
        {
            // Refused before the connection is opened. `04` requires every Project to
            // contain a Project Type, and a row that carries none would read back as a
            // format failure for the rest of that Project's life — a registration the user
            // can see and the application can never open.
            return OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectTypeUnsupported,
                component: Component,
                detail: project.Id.Value));
        }

        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();

            if (Exists(connection, transaction, project.Id))
            {
                // Reported as its own condition rather than as a write failure, and never
                // overwritten. The user's next step differs: an identity already registered
                // is opened, whereas a failed write is retried. Overwriting would repoint an
                // existing Project at a different directory from a call that believed it was
                // creating a new one.
                return OperationResult.Failure(Problem.Error(
                    ProblemCodes.ProjectAlreadyRegistered,
                    component: Component,
                    detail: project.Id.Value));
            }

            Insert(connection, transaction, project);

            transaction.Commit();

            return OperationResult.Success();
        }
        catch (SqliteException ex)
        {
            // Logged as well as returned. The two records answer different questions: the
            // caller gets the failure, the log gets the reason.
            _log.LogError(ex, "Project {ProjectId} could not be written", project.Id.Value);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectWriteFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    /// <summary>Whether a Project is already registered under this identity.</summary>
    /// <remarks>
    /// Checked explicitly inside the transaction rather than left to the primary key alone,
    /// for the reason the other stores check the same thing: the caller has to be told that
    /// the identity is taken, not that a write failed.
    /// </remarks>
    private static bool Exists(
        SqliteConnection connection,
        SqliteTransaction? transaction,
        ProjectId projectId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;

        command.CommandText =
            """
            SELECT COUNT(*) FROM RegisteredProject
            WHERE ProjectId = $ProjectId;
            """;

        command.Parameters.AddWithValue("$ProjectId", projectId.Value);

        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    private static void Insert(
        SqliteConnection connection,
        SqliteTransaction transaction,
        Project project)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;

        command.CommandText =
            """
            INSERT INTO RegisteredProject
                (ProjectId, Name, Location, ProjectType, Origin, RegisteredAt)
            VALUES
                ($ProjectId, $Name, $Location, $ProjectType, $Origin, $RegisteredAt);
            """;

        // Every value travels as a parameter, so no character in a name or a path — a quote,
        // a separator, a letter outside ASCII — can change the statement. A project directory
        // is user-chosen text, which makes it exactly the value that must never be
        // concatenated.
        command.Parameters.AddWithValue("$ProjectId", project.Id.Value);
        command.Parameters.AddWithValue("$Name", project.Name);
        command.Parameters.AddWithValue("$Location", project.Location);
        command.Parameters.AddWithValue("$ProjectType", project.Type.Value);
        command.Parameters.AddWithValue("$Origin", project.Origin.ToString());
        command.Parameters.AddWithValue("$RegisteredAt", ToStorage(project.RegisteredAt));

        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Removes a Project's registration.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>One row, and nothing else in the world.</b> The directory the row named is not
    /// touched and cannot be: this type has no file system. That is `04`'s "removing a
    /// Project shall not delete the project files" expressed as a capability rather than as a
    /// promise.
    /// </para>
    /// <para>
    /// Removing one that is not there succeeds. Rule 12 makes the same operation under the
    /// same conditions produce the same result, and a removal resumed after an interrupted
    /// run reaches this call with the row already gone — reporting that as a failure would
    /// turn finished work into work the user is told to investigate.
    /// </para>
    /// </remarks>
    private OperationResult Remove(ProjectId projectId)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult.Failure(Unavailable(ProblemCodes.ProjectWriteFailed));
        }

        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();

            command.CommandText =
                """
                DELETE FROM RegisteredProject
                WHERE ProjectId = $ProjectId;
                """;

            command.Parameters.AddWithValue("$ProjectId", projectId.Value);

            if (command.ExecuteNonQuery() == 0)
            {
                _log.LogDebug("No project {ProjectId} to remove", projectId.Value);
            }

            return OperationResult.Success();
        }
        catch (SqliteException ex)
        {
            _log.LogError(ex, "Project {ProjectId} could not be removed", projectId.Value);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.ProjectWriteFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    private SqliteConnection Open()
    {
        // ReadWrite, not ReadWriteCreate: the schema is the migrator's to create. Opening
        // with Create would silently produce an empty database beside a store that failed to
        // open, and every subsequent write would report a missing table instead of the real
        // fault.
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _paths.OperationalStoreFile,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Default,
        }.ToString();

        var connection = new SqliteConnection(connectionString);
        connection.Open();

        // Foreign keys are OFF by default in SQLite and the setting is per connection. No
        // table here has one yet; the pragma is applied anyway so that every connection in
        // this database behaves the same way, and so the first table that does have one is
        // not relying on whoever opened it.
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "PRAGMA foreign_keys = ON;";
            command.ExecuteNonQuery();
        }

        return connection;
    }

    private static Problem Unavailable(string code) =>
        Problem.Error(
            code,
            component: Component,
            detail: $"The operational store is not initialized ({ProblemCodes.ProjectUnavailable}).");

    /// <summary>Converts to the stored form: UTC, always.</summary>
    /// <remarks>
    /// The offset is discarded deliberately. Two Projects registered either side of a
    /// daylight-saving change must still order by when they happened, and an offset kept in
    /// the text would make the sort depend on where the machine was.
    /// </remarks>
    private static string ToStorage(DateTimeOffset value) =>
        value.ToUniversalTime().ToString(TimestampFormat, CultureInfo.InvariantCulture);

    private static DateTimeOffset FromStorage(string value)
    {
        var utc = DateTime.ParseExact(
            value,
            TimestampFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal);

        return new DateTimeOffset(utc, TimeSpan.Zero);
    }
}
