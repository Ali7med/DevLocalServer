using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.EnvironmentManager;
using DevServer.Core.Results;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Storage;

// The conditions this store reports live in DevServer.Core.Results.ProblemCodes, under the
// `environment.*` group, alongside the ones the Environment Manager raises about the same
// subject. They are not declared here: one registry is what makes "does every code this
// build can report have text in both languages" a question one file answers, and a code
// that never reaches the registry reaches the user as the generic "an unrecognized
// condition was reported" instead — a screen that looks finished while saying nothing.

/// <summary>
/// Development Environments, on the operational store (10-TECHNOLOGY_STACK.md: SQLite).
/// </summary>
/// <remarks>
/// <para>
/// <b>SQLite rather than JSON, and `10` does not say so directly.</b> `10` lists neither
/// Environments nor their supplied Packages, so the rule that decides is the one CR-5 used
/// to settle the same silence for configuration: the storage lists are not split by
/// subject, they are split by <em>editability</em> — operational data never in JSON,
/// human-editable configuration never in SQLite. An Environment is created, named and
/// deleted by this application through its own interface and nobody opens it in an editor,
/// which is precisely what "Registered Projects" is; `10` puts that in SQLite.
/// </para>
/// <para>
/// <b>No status is stored</b> (§21, CR-24's answer). `05` lists "Current Status" under
/// Environment Identity and it reads like a column; a stored one is correct until someone
/// removes a Package, and is thereafter a record asserting <c>Ready</c> about an
/// Environment that is not. Status is derived by
/// <see cref="IEnvironmentOperations.ValidateAsync"/> from what is stored plus what is
/// installed. <b>No column names a Project</b> either: CR-24 makes the reference run
/// Project → Environment and only that way.
/// </para>
/// <para>
/// The tables live in the same database as the rest of the operational data and are
/// created by the migration list, not by this type. A store that creates its own tables on
/// first use has two schema authorities, and the one that runs second wins by accident
/// (14-SOLUTION_ARCHITECTURE.md §10.6).
/// </para>
/// <para>
/// Nothing here throws for an expected condition. A caller that has to react to a failed
/// write needs a value it can inspect rather than an exception it may not catch (§17.3).
/// </para>
/// <para>
/// Like <see cref="SqliteInstalledPackageStore"/> this type holds no open connection:
/// connections are pooled by the provider, so open-use-dispose per operation is correct,
/// and a long-lived connection would serialize every caller through one handle and hold a
/// write lock across idle time. The provider is synchronous underneath, so each
/// asynchronous member hands the synchronous body to <c>Task.Run</c> rather than awaiting
/// inside it — there is no continuation for a caller to configure, and the calling thread
/// is still never blocked.
/// </para>
/// </remarks>
internal sealed class SqliteEnvironmentStore : IEnvironmentStore
{
    /// <summary>Names this store in a <see cref="Problem"/>; never a file path.</summary>
    /// <remarks>
    /// 11-NON_FUNCTIONAL_REQUIREMENTS.md forbids surfacing internals, and a component that
    /// reads as a location invites exactly that.
    /// </remarks>
    private const string Component = "EnvironmentStore";

    /// <summary>ISO-8601, always UTC, always seven fractional digits.</summary>
    /// <remarks>
    /// The same fixed width the Operation History and the installation record use, so
    /// everything in this database sorts in one chronology and a report that interleaves
    /// them stays in it. A format that dropped trailing zeros would sort "…:00.1Z" after
    /// "…:00.05Z".
    /// </remarks>
    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    /// <summary>
    /// One row per supplied Package, joined onto its Environment.
    /// </summary>
    /// <remarks>
    /// A single statement rather than one query for the Environments and another for what
    /// they supply: two statements can straddle a concurrent removal and produce an
    /// Environment whose supplied Packages came back empty — which validation would then
    /// report as <c>Ready</c>, an Environment that satisfies every Project because it
    /// promises nothing. <c>LEFT JOIN</c> so an Environment that supplies nothing is still
    /// returned rather than silently disappearing from the list; `05` admits an incomplete
    /// Environment on purpose, so this is an ordinary state and not an anomaly.
    /// </remarks>
    private const string SelectEnvironments =
        """
        SELECT e.EnvironmentId, e.Name, e.CreatedAt, s.PackageId, s.Version
        FROM DevelopmentEnvironment e
        LEFT JOIN EnvironmentSuppliedPackage s
            ON s.EnvironmentId = e.EnvironmentId
        """;

    /// <summary>Every Environment, by name.</summary>
    /// <remarks>
    /// The identifier breaks the tie, because `05` lets two Environments share a name and
    /// two rows the engine considers equal may arrive interleaved — which would split one
    /// Environment's supplied Packages across two results. Rule 12: the same store answers
    /// the same question the same way, so the order is fixed here rather than left to the
    /// engine.
    /// </remarks>
    private const string SelectAll =
        SelectEnvironments + "\nORDER BY e.Name, e.EnvironmentId, s.Ordinal;";

    /// <summary>One Environment, with what it supplies in the order it was defined.</summary>
    private const string SelectOne =
        SelectEnvironments + "\nWHERE e.EnvironmentId = $EnvironmentId\nORDER BY s.Ordinal;";

    private readonly IAppPaths _paths;
    private readonly IOperationalStore _store;
    private readonly ILogger<SqliteEnvironmentStore> _log;

    /// <summary>Creates the store over the application's operational database.</summary>
    public SqliteEnvironmentStore(
        IAppPaths paths,
        IOperationalStore store,
        ILogger<SqliteEnvironmentStore> log)
    {
        _paths = paths;
        _store = store;
        _log = log;
    }

    /// <inheritdoc />
    public Task<OperationResult<DevelopmentEnvironment>> GetAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Get(environmentId), cancellationToken);

    /// <inheritdoc />
    public Task<IReadOnlyList<DevelopmentEnvironment>> GetAllAsync(
        CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<DevelopmentEnvironment>>(() => GetAll(), cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult> AddAsync(
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(environment);

        return Task.Run(() => Write(environment, isNew: true), cancellationToken);
    }

    /// <inheritdoc />
    public Task<OperationResult> ReplaceAsync(
        DevelopmentEnvironment environment,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(environment);

        return Task.Run(() => Write(environment, isNew: false), cancellationToken);
    }

    /// <inheritdoc />
    public Task<OperationResult> RemoveAsync(
        EnvironmentId environmentId,
        CancellationToken cancellationToken = default) =>
        Task.Run(() => Remove(environmentId), cancellationToken);

    /// <summary>One Environment, or a reported absence, or a reported read failure.</summary>
    /// <remarks>
    /// Three outcomes rather than two, because a caller acts differently on each. Merging
    /// "could not be read" into "not there" would have a Project's Environment reference
    /// treated as dangling on the strength of a locked file — and the repair for a dangling
    /// reference is to drop it.
    /// </remarks>
    private OperationResult<DevelopmentEnvironment> Get(EnvironmentId environmentId)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult<DevelopmentEnvironment>.Failure(Unavailable(ProblemCodes.EnvironmentReadFailed));
        }

        try
        {
            var found = Query(environmentId);

            if (found.Count == 0)
            {
                return OperationResult<DevelopmentEnvironment>.Failure(Problem.Error(
                    ProblemCodes.EnvironmentNotFound,
                    component: Component,
                    detail: environmentId.Value));
            }

            return OperationResult<DevelopmentEnvironment>.Success(found[0]);
        }
        catch (Exception ex) when (ex is SqliteException or FormatException)
        {
            _log.LogError(ex, "Environment {EnvironmentId} could not be read", environmentId.Value);

            return OperationResult<DevelopmentEnvironment>.Failure(Problem.Error(
                ProblemCodes.EnvironmentReadFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    /// <summary>
    /// Every Environment, by name.
    /// </summary>
    /// <remarks>
    /// A read that fails has no channel to report on — the contract returns the list itself
    /// — so it is logged and answered as empty, exactly as
    /// <see cref="SqliteInstalledPackageStore"/> answers the same question. That is this
    /// member's weakest point: a caller cannot distinguish "none defined" from "the store
    /// could not be read". It is left this way rather than thrown because the alternative
    /// is an exception crossing a boundary the callers do not guard, and anything that has
    /// to tell the two apart asks <see cref="GetAsync"/> about a specific Environment,
    /// which reports both.
    /// </remarks>
    private List<DevelopmentEnvironment> GetAll()
    {
        if (!_store.IsInitialized)
        {
            _log.LogError(
                "Environments could not be read: the operational store is not initialized ({Code})",
                ProblemCodes.EnvironmentUnavailable);

            return [];
        }

        try
        {
            return Query(environmentId: null);
        }
        catch (Exception ex) when (ex is SqliteException or FormatException)
        {
            _log.LogError(ex, "Environments could not be read");

            return [];
        }
    }

    /// <summary>Runs the join and collapses it, for one Environment or for all of them.</summary>
    /// <remarks>
    /// Deliberately catches nothing. The two callers need different answers to the same
    /// failure — one can report it, the other cannot — so the decision is theirs and not
    /// this method's.
    /// </remarks>
    private List<DevelopmentEnvironment> Query(EnvironmentId? environmentId)
    {
        using var connection = Open();
        using var command = connection.CreateCommand();

        if (environmentId is { } id)
        {
            command.CommandText = SelectOne;
            command.Parameters.AddWithValue("$EnvironmentId", id.Value);
        }
        else
        {
            command.CommandText = SelectAll;
        }

        using var reader = command.ExecuteReader();

        return ReadEnvironments(reader);
    }

    /// <summary>Collapses the joined rows back into one Environment per identity.</summary>
    private static List<DevelopmentEnvironment> ReadEnvironments(SqliteDataReader reader)
    {
        var environments = new List<DevelopmentEnvironment>();
        var supplies = new List<SuppliedPackage>();
        Header? current = null;

        while (reader.Read())
        {
            var header = ReadHeader(reader);

            if (current is { } previous && previous != header)
            {
                environments.Add(previous.ToEnvironment(supplies));
                supplies = [];
            }

            current = header;

            // NULL is the LEFT JOIN reporting that this Environment supplies nothing, not a
            // supplied Package whose identifier is missing: the column is NOT NULL wherever
            // a row exists.
            if (!reader.IsDBNull(3))
            {
                supplies.Add(ReadSuppliedPackage(reader));
            }
        }

        if (current is { } last)
        {
            environments.Add(last.ToEnvironment(supplies));
        }

        return environments;
    }

    private static Header ReadHeader(SqliteDataReader reader)
    {
        var storedId = reader.GetString(0);

        if (!EnvironmentId.TryCreate(storedId, out var environmentId))
        {
            // Surfaced as a read failure rather than repaired or skipped. A row whose
            // identity no longer parses cannot be attributed to an Environment, and
            // dropping it quietly would report a Project's Environment as missing — after
            // which the repair for a dangling reference discards a definition that is
            // still on disk.
            throw new FormatException($"Stored environment identifier is not valid: '{storedId}'.");
        }

        return new Header(
            environmentId.Value,
            reader.GetString(1),
            FromStorage(reader.GetString(2)));
    }

    private static SuppliedPackage ReadSuppliedPackage(SqliteDataReader reader)
    {
        var storedPackageId = reader.GetString(3);

        if (!PackageId.TryCreate(storedPackageId, out var packageId))
        {
            // The same reasoning as the identity above, with a sharper cost: a supplied
            // Package dropped in silence makes an Environment validate as Ready while
            // missing something a Project requires, and the failure then appears inside the
            // developer's own build.
            throw new FormatException($"Stored package identifier is not valid: '{storedPackageId}'.");
        }

        return new SuppliedPackage
        {
            PackageId = packageId.Value,
            Version = reader.GetString(4),
        };
    }

    /// <summary>
    /// Writes one Environment and everything it supplies, new or over the one that is there.
    /// </summary>
    /// <remarks>
    /// The Environment and its supplied Packages are one transaction. An Environment stored
    /// without them is not a partial success: it is an Environment that validates as
    /// <c>Ready</c> while supplying nothing, so every Project assigned to it starts and
    /// then fails somewhere the user cannot connect back to this write.
    /// </remarks>
    private OperationResult Write(DevelopmentEnvironment environment, bool isNew)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult.Failure(Unavailable(ProblemCodes.EnvironmentWriteFailed));
        }

        if (FirstDuplicate(environment.Supplies) is { } duplicate)
        {
            // Refused before the connection is opened, because this is a fault in the
            // definition and not in the store. Reported rather than deduplicated: the
            // caller's edit did not take, and an Environment that quietly kept one of two
            // versions would supply a version nobody chose.
            return OperationResult.Failure(Problem.Error(
                ProblemCodes.EnvironmentDuplicateSuppliedPackage,
                component: Component,
                detail: $"{environment.Id.Value} {duplicate.Value}"));
        }

        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();

            if (Exists(connection, transaction, environment.Id) == isNew)
            {
                // Reported as its own condition rather than as a write failure, and never
                // overwritten. The user's next step differs: an identity already defined is
                // opened, whereas a failed write is retried. Overwriting would replace the
                // supplied Packages of an Environment several Projects share, from a call
                // that believed it was creating a new one.
                return OperationResult.Failure(Problem.Error(
                    isNew ? ProblemCodes.EnvironmentAlreadyDefined : ProblemCodes.EnvironmentNotFound,
                    component: Component,
                    detail: environment.Id.Value));
            }

            if (isNew)
            {
                InsertEnvironment(connection, transaction, environment);
            }
            else
            {
                Rename(connection, transaction, environment);
            }

            InsertSupplies(connection, transaction, environment);

            transaction.Commit();

            return OperationResult.Success();
        }
        catch (SqliteException ex)
        {
            // Logged as well as returned. The two records answer different questions: the
            // caller gets the failure, the log gets the reason.
            _log.LogError(
                ex,
                "Environment {EnvironmentId} could not be written",
                environment.Id.Value);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.EnvironmentWriteFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    /// <summary>The first Package supplied more than once, or null when each appears once.</summary>
    /// <remarks>
    /// Checked here as well as being made impossible by the primary key. The key still
    /// backstops it, but a constraint violation arrives as a message about an index — and
    /// the caller needs to know <em>which</em> Package they named twice, which is the only
    /// form of the answer they can act on.
    /// </remarks>
    private static PackageId? FirstDuplicate(IReadOnlyList<SuppliedPackage> supplies)
    {
        var seen = new HashSet<PackageId>();

        foreach (var supplied in supplies)
        {
            if (!seen.Add(supplied.PackageId))
            {
                return supplied.PackageId;
            }
        }

        return null;
    }

    /// <summary>Whether an Environment is already stored under this identity.</summary>
    /// <remarks>
    /// Checked explicitly inside the transaction rather than left to the primary key alone,
    /// for the reason <see cref="SqliteInstalledPackageStore"/> checks the same thing: the
    /// caller has to be told that the identity is taken, not that a write failed.
    /// </remarks>
    private static bool Exists(
        SqliteConnection connection,
        SqliteTransaction transaction,
        EnvironmentId environmentId)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;

        command.CommandText =
            """
            SELECT COUNT(*) FROM DevelopmentEnvironment
            WHERE EnvironmentId = $EnvironmentId;
            """;

        command.Parameters.AddWithValue("$EnvironmentId", environmentId.Value);

        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    private static void InsertEnvironment(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DevelopmentEnvironment environment)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;

        command.CommandText =
            """
            INSERT INTO DevelopmentEnvironment (EnvironmentId, Name, CreatedAt)
            VALUES ($EnvironmentId, $Name, $CreatedAt);
            """;

        command.Parameters.AddWithValue("$EnvironmentId", environment.Id.Value);
        command.Parameters.AddWithValue("$Name", environment.Name);
        command.Parameters.AddWithValue("$CreatedAt", ToStorage(environment.CreatedAt));

        command.ExecuteNonQuery();
    }

    /// <summary>
    /// Gives it its name and clears what it supplied. Never deleted and written again: the Projects
    /// that use it would lose it.
    /// </summary>
    private static void Rename(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DevelopmentEnvironment environment)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;

        command.CommandText =
            """
            UPDATE DevelopmentEnvironment SET Name = $Name WHERE EnvironmentId = $EnvironmentId;
            DELETE FROM EnvironmentSuppliedPackage WHERE EnvironmentId = $EnvironmentId;
            """;

        command.Parameters.AddWithValue("$EnvironmentId", environment.Id.Value);
        command.Parameters.AddWithValue("$Name", environment.Name);

        command.ExecuteNonQuery();
    }

    /// <summary>Writes the supplied Packages, one row each, in the order they were defined.</summary>
    /// <remarks>
    /// The position is stored rather than inferred. Rows come back in whatever order the
    /// engine finds convenient unless something orders them, and an Environment whose
    /// Packages reordered themselves between two screens reads as an Environment somebody
    /// changed.
    /// </remarks>
    private static void InsertSupplies(
        SqliteConnection connection,
        SqliteTransaction transaction,
        DevelopmentEnvironment environment)
    {
        if (environment.Supplies.Count == 0)
        {
            return;
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;

        command.CommandText =
            """
            INSERT INTO EnvironmentSuppliedPackage (EnvironmentId, PackageId, Version, Ordinal)
            VALUES ($EnvironmentId, $PackageId, $Version, $Ordinal);
            """;

        command.Parameters.AddWithValue("$EnvironmentId", environment.Id.Value);

        // Bound once and reassigned per row; the initial values are placeholders the loop
        // overwrites before the first execution. What matters is that the version travels
        // as a parameter value, so no character in it — a quote, a comma, a letter outside
        // ASCII — can change the statement or be mistaken for a separator.
        var packageId = command.Parameters.AddWithValue("$PackageId", string.Empty);
        var version = command.Parameters.AddWithValue("$Version", string.Empty);
        var ordinal = command.Parameters.AddWithValue("$Ordinal", 0);

        for (var index = 0; index < environment.Supplies.Count; index++)
        {
            packageId.Value = environment.Supplies[index].PackageId.Value;
            version.Value = environment.Supplies[index].Version;
            ordinal.Value = index;
            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Removes an Environment and everything it supplies.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Removing one that is not there succeeds. Rule 12 makes the same operation under the
    /// same conditions produce the same result, and a deletion resumed after an interrupted
    /// run reaches this call with the row already gone — reporting that as a failure would
    /// turn finished work into work the user is told to investigate.
    /// </para>
    /// <para>
    /// Only the named Environment goes. Another Environment supplying the same Package is
    /// out of reach because its supplied-Package rows are keyed on <em>its</em> identity:
    /// the cascade follows <c>EnvironmentId</c>, never <c>PackageId</c>. That is what makes
    /// sharing Packages between Environments safe, and it is the property CR-24 assumes
    /// when it says several Projects may share one Environment.
    /// </para>
    /// </remarks>
    private OperationResult Remove(EnvironmentId environmentId)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult.Failure(Unavailable(ProblemCodes.EnvironmentWriteFailed));
        }

        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();

            // The supplied-Package rows go with it through ON DELETE CASCADE, which is why
            // Open() turns foreign keys on: without the pragma the parent row would go and
            // its supplied Packages would stay, and the next Environment minted with a
            // colliding identity would inherit Packages nobody gave it.
            command.CommandText =
                """
                DELETE FROM DevelopmentEnvironment
                WHERE EnvironmentId = $EnvironmentId;
                """;

            command.Parameters.AddWithValue("$EnvironmentId", environmentId.Value);

            if (command.ExecuteNonQuery() == 0)
            {
                _log.LogDebug("No environment {EnvironmentId} to remove", environmentId.Value);
            }

            return OperationResult.Success();
        }
        catch (SqliteException ex)
        {
            _log.LogError(ex, "Environment {EnvironmentId} could not be removed", environmentId.Value);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.EnvironmentWriteFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    private SqliteConnection Open()
    {
        // ReadWrite, not ReadWriteCreate: the schema is the migrator's to create. Opening
        // with Create would silently produce an empty database beside a store that failed
        // to open, and every subsequent write would report a missing table instead of the
        // real fault.
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _paths.OperationalStoreFile,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Default,
        }.ToString();

        var connection = new SqliteConnection(connectionString);
        connection.Open();

        // Foreign keys are OFF by default in SQLite and the setting is per connection, so
        // it has to be reapplied here rather than inherited from the bootstrap.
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
            detail: $"The operational store is not initialized ({ProblemCodes.EnvironmentUnavailable}).");

    /// <summary>Converts to the stored form: UTC, always.</summary>
    /// <remarks>
    /// The offset is discarded deliberately. Two Environments created either side of a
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

    /// <summary>One Environment, before its supplied Packages have been gathered.</summary>
    /// <remarks>
    /// A value type with structural equality, so the reader can tell "another row of the
    /// same Environment" from "the first row of the next one" without carrying the key
    /// separately.
    /// </remarks>
    private readonly record struct Header(
        EnvironmentId Id,
        string Name,
        DateTimeOffset CreatedAt)
    {
        /// <summary>Completes the Environment with what it was found to supply.</summary>
        public DevelopmentEnvironment ToEnvironment(IReadOnlyList<SuppliedPackage> supplies) => new()
        {
            Id = Id,
            Name = Name,
            Supplies = supplies,
            CreatedAt = CreatedAt,
        };
    }
}
