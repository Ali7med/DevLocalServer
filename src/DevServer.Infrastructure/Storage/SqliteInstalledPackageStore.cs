using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Storage;

/// <summary>
/// The record of what is installed, on the operational store (10-TECHNOLOGY_STACK.md:
/// SQLite).
/// </summary>
/// <remarks>
/// <para>
/// The tables live in the same database as the rest of the operational data and are
/// created by the migration list, not by this type. A store that creates its own tables
/// on first use has two schema authorities, and the one that runs second wins by
/// accident (14-SOLUTION_ARCHITECTURE.md §10.6).
/// </para>
/// <para>
/// What is stored is what an installation <em>did</em>, never a reference to what a
/// declaration now says it would do (§10.4). That is why the created paths are written
/// out in full here: removal and repair act on this record, and a record that had to be
/// re-derived from today's declaration would delete paths that were never created the
/// first time a layout changed between versions (Rule 16, C26).
/// </para>
/// <para>
/// Nothing here throws for an expected condition. A caller that has to react to a failed
/// write needs a value it can inspect rather than an exception it may not catch
/// (14-SOLUTION_ARCHITECTURE.md §17.3).
/// </para>
/// <para>
/// Like <see cref="SqliteOperationalStore"/> this type holds no open connection:
/// connections are pooled by the provider, so open-use-dispose per operation is correct,
/// and a long-lived connection would serialize every caller through one handle and hold
/// a write lock across idle time. The provider is synchronous underneath, so each
/// asynchronous member hands the synchronous body to <c>Task.Run</c> rather than
/// awaiting inside it — there is no continuation for a caller to configure,
/// and the calling thread is still never blocked.
/// </para>
/// </remarks>
internal sealed class SqliteInstalledPackageStore : IInstalledPackageStore
{
    /// <summary>Names this store in a <see cref="Problem"/>; never a file path.</summary>
    /// <remarks>
    /// 11-NON_FUNCTIONAL_REQUIREMENTS.md forbids surfacing internals, and a component
    /// that reads as a location invites exactly that.
    /// </remarks>
    private const string Component = "InstalledPackageStore";

    /// <summary>
    /// ISO-8601, always UTC, always seven fractional digits.
    /// </summary>
    /// <remarks>
    /// The same fixed width the Operation History uses, so both tables sort the same way
    /// and a report that interleaves them stays in one chronology. A format that dropped
    /// trailing zeros would sort "…:00.1Z" after "…:00.05Z".
    /// </remarks>
    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    /// <summary>
    /// One row per created path, joined onto its record.
    /// </summary>
    /// <remarks>
    /// A single statement rather than one query for the records and another for their
    /// paths: two statements can straddle a concurrent removal and produce a record whose
    /// created paths came back empty, and removal driven by that record would delete
    /// nothing while reporting success. <c>LEFT JOIN</c> so a record that created no
    /// paths is still returned, rather than silently disappearing from the inventory.
    /// </remarks>
    private const string SelectRecords =
        """
        SELECT r.PackageId, r.Version, r.InstallRoot, r.DataDirectory,
               r.DeclarationRevision, r.InstalledAt, p.Path
        FROM InstalledPackage r
        LEFT JOIN InstalledPackagePath p
            ON p.PackageId = r.PackageId AND p.Version = r.Version
        """;

    private readonly IAppPaths _paths;
    private readonly IOperationalStore _store;
    private readonly ILogger<SqliteInstalledPackageStore> _log;

    public SqliteInstalledPackageStore(
        IAppPaths paths,
        IOperationalStore store,
        ILogger<SqliteInstalledPackageStore> log)
    {
        _paths = paths;
        _store = store;
        _log = log;
    }

    public Task<IReadOnlyList<InstallationRecord>> GetAsync(
        PackageId packageId,
        CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<InstallationRecord>>(() => Read(packageId), cancellationToken);

    public Task<IReadOnlyList<InstallationRecord>> GetAllAsync(
        CancellationToken cancellationToken = default) =>
        Task.Run<IReadOnlyList<InstallationRecord>>(() => Read(packageId: null), cancellationToken);

    public Task<OperationResult> AddAsync(
        InstallationRecord record,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(record);

        return Task.Run(() => Add(record), cancellationToken);
    }

    public Task<OperationResult> RemoveAsync(
        PackageId packageId,
        string version,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(version);

        return Task.Run(() => Remove(packageId, version), cancellationToken);
    }

    /// <summary>
    /// Every record, or every record of one Package.
    /// </summary>
    /// <remarks>
    /// <para>
    /// An unknown Package is an empty list, not a problem: "nothing of this is installed"
    /// is an ordinary answer that dependency checking and version resolution both ask for
    /// on the normal path, and a Package the user has never touched would otherwise
    /// produce a reported failure for a question that was answered correctly.
    /// </para>
    /// <para>
    /// A read that genuinely fails has no channel to report on — the contract returns the
    /// list itself — so it is logged and answered as empty. That is the weakest point of
    /// this type: a caller cannot distinguish "nothing installed" from "the store could
    /// not be read". It is left this way rather than thrown because the alternative is an
    /// exception crossing a boundary the callers do not guard, and the reads that matter
    /// most (removal, repair) run after an initialization that already reported a
    /// storage failure as critical.
    /// </para>
    /// </remarks>
    private List<InstallationRecord> Read(PackageId? packageId)
    {
        if (!_store.IsInitialized)
        {
            _log.LogError(
                "Installed packages could not be read: the operational store is not initialized ({Code})",
                ProblemCodes.InstalledPackagesUnavailable);

            return [];
        }

        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();

            var sql = SelectRecords;

            if (packageId is { } id)
            {
                sql += Environment.NewLine + "WHERE r.PackageId = $PackageId";
                command.Parameters.AddWithValue("$PackageId", id.Value);
            }

            // Ordered so that the rows of one record arrive together and its paths arrive
            // in the order the installation created them — which is the order removal has
            // to undo them in. Rule 12: the same store answers the same question the same
            // way, so the record order is fixed here rather than left to the engine.
            sql += Environment.NewLine + "ORDER BY r.PackageId, r.Version, p.Ordinal;";

            command.CommandText = sql;

            using var reader = command.ExecuteReader();

            return ReadRecords(reader);
        }
        catch (Exception ex) when (ex is SqliteException or FormatException)
        {
            _log.LogError(ex, "Installed packages could not be read");

            return [];
        }
    }

    /// <summary>Collapses the joined rows back into one record per installed version.</summary>
    private static List<InstallationRecord> ReadRecords(SqliteDataReader reader)
    {
        var records = new List<InstallationRecord>();
        var paths = new List<string>();
        Header? current = null;

        while (reader.Read())
        {
            var header = ReadHeader(reader);

            if (current is { } previous && previous != header)
            {
                records.Add(previous.ToRecord(paths));
                paths = [];
            }

            current = header;

            // NULL is the LEFT JOIN reporting that this record created no paths, not a
            // path whose text is missing: the column is NOT NULL wherever a row exists.
            if (!reader.IsDBNull(6))
            {
                paths.Add(reader.GetString(6));
            }
        }

        if (current is { } last)
        {
            records.Add(last.ToRecord(paths));
        }

        return records;
    }

    private static Header ReadHeader(SqliteDataReader reader)
    {
        var storedPackageId = reader.GetString(0);

        if (!PackageId.TryCreate(storedPackageId, out var packageId))
        {
            // Surfaced as a read failure rather than repaired or skipped. A row whose
            // identity no longer parses cannot be attributed to a Package, and dropping it
            // quietly would report an installed copy as absent — after which install would
            // write over files that are already there.
            throw new FormatException($"Stored package identifier is not valid: '{storedPackageId}'.");
        }

        return new Header(
            packageId.Value,
            reader.GetString(1),
            reader.GetString(2),
            reader.IsDBNull(3) ? null : reader.GetString(3),
            reader.GetString(4),
            FromStorage(reader.GetString(5)));
    }

    /// <summary>
    /// Writes one completed installation.
    /// </summary>
    /// <remarks>
    /// The record and its created paths are one transaction, so a failure part way
    /// through cannot leave a record whose path list is shorter than what the
    /// installation actually wrote — a record like that would make removal leave files
    /// behind while reporting that it removed everything (C26).
    /// </remarks>
    private OperationResult Add(InstallationRecord record)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult.Failure(Unavailable(ProblemCodes.InstalledPackagesWriteFailed));
        }

        try
        {
            using var connection = Open();
            using var transaction = connection.BeginTransaction();

            if (Exists(connection, transaction, record.PackageId, record.Version))
            {
                // Reported as its own condition rather than as a write failure, and never
                // overwritten. The user's next step differs: "this version is already
                // installed" is answered by using it, whereas a failed write is answered by
                // retrying. Overwriting instead would discard the created paths of the copy
                // that is actually on disk, and removal would then miss its files.
                return OperationResult.Failure(Problem.Error(
                    ProblemCodes.InstalledPackagesAlreadyRecorded,
                    component: Component,
                    detail: $"{record.PackageId.Value} {record.Version}"));
            }

            InsertRecord(connection, transaction, record);
            InsertPaths(connection, transaction, record);

            transaction.Commit();

            return OperationResult.Success();
        }
        catch (SqliteException ex)
        {
            // Logged as well as returned. The two records answer different questions: the
            // caller gets the failure, the log gets the reason.
            _log.LogError(
                ex,
                "Installation record for {PackageId} {Version} could not be written",
                record.PackageId.Value,
                record.Version);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.InstalledPackagesWriteFailed,
                component: Component,
                detail: ex.Message));
        }
    }

    /// <summary>Whether this exact version of this Package is already recorded.</summary>
    /// <remarks>
    /// Checked explicitly inside the transaction rather than left to the primary key
    /// alone. The key still backstops it, but a constraint violation arrives as a message
    /// about an index — and the caller needs to know that the version is installed, not
    /// that a write failed.
    /// </remarks>
    private static bool Exists(
        SqliteConnection connection,
        SqliteTransaction transaction,
        PackageId packageId,
        string version)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;

        command.CommandText =
            """
            SELECT COUNT(*) FROM InstalledPackage
            WHERE PackageId = $PackageId AND Version = $Version;
            """;

        command.Parameters.AddWithValue("$PackageId", packageId.Value);
        command.Parameters.AddWithValue("$Version", version);

        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    private static void InsertRecord(
        SqliteConnection connection,
        SqliteTransaction transaction,
        InstallationRecord record)
    {
        using var command = connection.CreateCommand();
        command.Transaction = transaction;

        command.CommandText =
            """
            INSERT INTO InstalledPackage (
                PackageId, Version, InstallRoot, DataDirectory, DeclarationRevision, InstalledAt)
            VALUES (
                $PackageId, $Version, $InstallRoot, $DataDirectory, $DeclarationRevision, $InstalledAt);
            """;

        command.Parameters.AddWithValue("$PackageId", record.PackageId.Value);
        command.Parameters.AddWithValue("$Version", record.Version);
        command.Parameters.AddWithValue("$InstallRoot", record.InstallRoot);
        command.Parameters.AddWithValue("$DataDirectory", OrNull(record.DataDirectory));
        command.Parameters.AddWithValue("$DeclarationRevision", record.DeclarationRevision);
        command.Parameters.AddWithValue("$InstalledAt", ToStorage(record.InstalledAt));

        command.ExecuteNonQuery();
    }

    /// <summary>Writes the created paths, one row each, in the order they were created.</summary>
    /// <remarks>
    /// The position is stored rather than inferred. Rows come back in whatever order the
    /// engine finds convenient unless something orders them, and removal that ran the
    /// list in a different order would try to delete a directory before the files inside
    /// it.
    /// </remarks>
    private static void InsertPaths(
        SqliteConnection connection,
        SqliteTransaction transaction,
        InstallationRecord record)
    {
        if (record.CreatedPaths.Count == 0)
        {
            return;
        }

        using var command = connection.CreateCommand();
        command.Transaction = transaction;

        command.CommandText =
            """
            INSERT INTO InstalledPackagePath (PackageId, Version, Ordinal, Path)
            VALUES ($PackageId, $Version, $Ordinal, $Path);
            """;

        command.Parameters.AddWithValue("$PackageId", record.PackageId.Value);
        command.Parameters.AddWithValue("$Version", record.Version);

        // Bound once and reassigned per row; the initial values are placeholders the loop
        // overwrites before the first execution. What matters is that the path travels as
        // a parameter value, so no character in it — a quote, a comma, a newline — can
        // change the statement or be mistaken for a separator.
        var ordinal = command.Parameters.AddWithValue("$Ordinal", 0);
        var path = command.Parameters.AddWithValue("$Path", string.Empty);

        for (var index = 0; index < record.CreatedPaths.Count; index++)
        {
            ordinal.Value = index;
            path.Value = record.CreatedPaths[index];
            command.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// Removes the record of one installed version.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Removing a record that is not there succeeds. Rule 12 makes the same operation
    /// under the same conditions produce the same result, and an uninstall resumed after
    /// an interrupted run reaches this call with the record already gone — reporting that
    /// as a failure would turn a completed uninstall into one the user is told to
    /// investigate.
    /// </para>
    /// <para>
    /// Only the named version goes. The other versions of the same Package are separate
    /// rows under a key that includes the version, so removing one cannot reach them
    /// (C26, 03-CORE_CONCEPTS.md version isolation). Their path rows are equally out of
    /// reach: the cascade is keyed on <c>(PackageId, Version)</c>, not on the Package.
    /// </para>
    /// </remarks>
    private OperationResult Remove(PackageId packageId, string version)
    {
        if (!_store.IsInitialized)
        {
            return OperationResult.Failure(Unavailable(ProblemCodes.InstalledPackagesWriteFailed));
        }

        try
        {
            using var connection = Open();
            using var command = connection.CreateCommand();

            // The path rows go with it through ON DELETE CASCADE, which is why Open()
            // turns foreign keys on: without the pragma the parent row would go and its
            // paths would stay, and the next installation of that version would collide
            // with rows describing a copy that no longer exists.
            command.CommandText =
                """
                DELETE FROM InstalledPackage
                WHERE PackageId = $PackageId AND Version = $Version;
                """;

            command.Parameters.AddWithValue("$PackageId", packageId.Value);
            command.Parameters.AddWithValue("$Version", version);

            if (command.ExecuteNonQuery() == 0)
            {
                _log.LogDebug(
                    "No installation record for {PackageId} {Version} to remove",
                    packageId.Value,
                    version);
            }

            return OperationResult.Success();
        }
        catch (SqliteException ex)
        {
            _log.LogError(
                ex,
                "Installation record for {PackageId} {Version} could not be removed",
                packageId.Value,
                version);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.InstalledPackagesWriteFailed,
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

        // Foreign keys are OFF by default in SQLite and the setting is per connection,
        // so it has to be reapplied here rather than inherited from the bootstrap.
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
            detail: $"The operational store is not initialized ({ProblemCodes.InstalledPackagesUnavailable}).");

    /// <summary>An absent value reaches SQLite as NULL, never as an empty string.</summary>
    /// <remarks>
    /// The distinction is load-bearing for the data directory: removal branches on null
    /// to decide whether a directory is protected, and an empty string is a path that
    /// resolves to the process's current directory rather than to nothing.
    /// </remarks>
    private static object OrNull(string? value) => value ?? (object)DBNull.Value;

    /// <summary>Converts to the stored form: UTC, always.</summary>
    /// <remarks>
    /// The offset is discarded deliberately. Two installations recorded either side of a
    /// daylight-saving change must still order by when they happened, and an offset kept
    /// in the text would make the sort depend on where the machine was.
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

    /// <summary>One record, before its created paths have been gathered.</summary>
    /// <remarks>
    /// A value type with structural equality, so the reader can tell "another row of the
    /// same record" from "the first row of the next one" without carrying the key
    /// separately.
    /// </remarks>
    private readonly record struct Header(
        PackageId PackageId,
        string Version,
        string InstallRoot,
        string? DataDirectory,
        string DeclarationRevision,
        DateTimeOffset InstalledAt)
    {
        public InstallationRecord ToRecord(IReadOnlyList<string> createdPaths) => new()
        {
            PackageId = PackageId,
            Version = Version,
            InstallRoot = InstallRoot,
            DataDirectory = DataDirectory,
            DeclarationRevision = DeclarationRevision,
            InstalledAt = InstalledAt,
            CreatedPaths = createdPaths,
        };
    }
}
