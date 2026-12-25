namespace DevServer.Infrastructure.Storage;

/// <summary>
/// The operational store's schema history.
/// </summary>
/// <remarks>
/// <para>
/// <b>Eight steps, all from Phase 2 onwards.</b> Phase 1 delivered the store's bootstrap
/// and versioning <em>mechanism</em> and no tables at all
/// (09-IMPLEMENTATION_ROADMAP.md); step 1 arrived with Operation History (CR-12), step 2
/// with the installation record (14-SOLUTION_ARCHITECTURE.md §10.4), step 3 with
/// Development Environments (`05`, CR-2), step 4 with Diagnostics History (`07`), step 5
/// with Registered Projects (`04`) and step 6 with the Packages those Projects depend on
/// (`04` Project Dependencies, slice 3.7), and step 7 with the Environment a Project is
/// assigned to (CR-24, `14` §6.10 — closing the gap that section recorded rather than
/// filled), and step 8 with whether the user started it (CR-48). The tables for Package Versions and Application State
/// (10-TECHNOLOGY_STACK.md) still belong to the phases that introduce those concepts, and
/// creating them earlier would be building ahead of the roadmap.
/// </para>
/// <para>
/// Phase 2 onwards appends steps here. Existing steps are never modified: a store
/// created by an earlier build must still open in a later one (Rule 16), so a correction
/// ships as a new step rather than as an edit to one that has already shipped.
/// </para>
/// </remarks>
internal static class SchemaMigrations
{
    public static IReadOnlyList<SchemaMigration> All { get; } =
    [
        new(1, OperationHistoryTable),
        new(2, InstalledPackageTables),
        new(3, EnvironmentTables),
        new(4, DiagnosticsHistoryTables),
        new(5, ProjectTables),
        new(6, ProjectRequirementTable),
        new(7, ProjectEnvironmentColumn),
        new(8, ProjectStartedColumn),
        new(9, DownloadTable),
        new(10, EnvironmentOriginColumn),
    ];

    /// <summary>
    /// Diagnostics History — one row per run, plus what it found and what it skipped
    /// (10-TECHNOLOGY_STACK.md; `07`).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Three tables, because a run is not just its findings.</b> A run that could not
    /// assess two categories is a partial examination, and a schema that stored only
    /// findings would make every historical run read as complete — so the run a developer
    /// compares against after a repair would be the wrong shape to compare with. The
    /// unassessed rows are what keep "found nothing" and "looked at nothing"
    /// distinguishable a month later.
    /// </para>
    /// <para>
    /// <c>Sequence</c> is <c>AUTOINCREMENT</c> for the reason Operation History's is:
    /// pruning deletes rows, and a reused rowid would place a new run in the middle of an
    /// insertion order that breaks ties between runs sharing a timestamp.
    /// </para>
    /// <para>
    /// <c>Severity</c> and <c>Category</c> are stored as names rather than numbers, so
    /// renumbering either enumeration cannot silently reinterpret history already written.
    /// <c>Detail</c> is nullable and developer-facing; it is never rendered to a user
    /// (11-NON_FUNCTIONAL_REQUIREMENTS.md), and it is kept because a finding a month old
    /// is unreadable without the context that produced it.
    /// </para>
    /// <para>
    /// <c>RepairAction</c> and <c>RepairTarget</c> are nullable together: most findings
    /// carry no action, and that is the ordinary case rather than a gap.
    /// </para>
    /// <para>
    /// Both child tables cascade from the run. A finding row outliving the run that
    /// explains it would be a finding with no time, no context, and no way to tell whether
    /// it was ever resolved. The cascade fires only because every connection turns
    /// <c>PRAGMA foreign_keys</c> on.
    /// </para>
    /// </remarks>
    private const string DiagnosticsHistoryTables =
        """
        CREATE TABLE DiagnosticRun (
            Sequence    INTEGER PRIMARY KEY AUTOINCREMENT,
            RunId       TEXT    NOT NULL UNIQUE,
            StartedAt   TEXT    NOT NULL,
            CompletedAt TEXT    NOT NULL
        );

        CREATE TABLE DiagnosticRunFinding (
            RunId        TEXT    NOT NULL,
            Ordinal      INTEGER NOT NULL,
            Category     TEXT    NOT NULL,
            Code         TEXT    NOT NULL,
            Severity     TEXT    NOT NULL,
            Component    TEXT    NOT NULL,
            Detail       TEXT        NULL,
            RepairAction TEXT        NULL,
            RepairTarget TEXT        NULL,
            RepairVersion TEXT       NULL,
            PRIMARY KEY (RunId, Ordinal),
            FOREIGN KEY (RunId) REFERENCES DiagnosticRun (RunId) ON DELETE CASCADE
        );

        CREATE TABLE DiagnosticRunUnassessed (
            RunId      TEXT NOT NULL,
            Category   TEXT NOT NULL,
            ReasonCode TEXT NOT NULL,
            PRIMARY KEY (RunId, Category),
            FOREIGN KEY (RunId) REFERENCES DiagnosticRun (RunId) ON DELETE CASCADE
        );

        CREATE INDEX IX_DiagnosticRun_StartedAt
            ON DiagnosticRun (StartedAt DESC, Sequence DESC);
        """;

    /// <summary>
    /// Operation History — one row per operation attempt (14-SOLUTION_ARCHITECTURE.md
    /// §21, CR-12).
    /// </summary>
    /// <remarks>
    /// <para>
    /// <c>Sequence</c> is <c>AUTOINCREMENT</c> rather than a plain rowid because pruning
    /// deletes rows: without it SQLite may reuse the identifier of a deleted row, and a
    /// reused identifier would place a new entry in the middle of the insertion order
    /// that breaks ties when two attempts share a timestamp.
    /// </para>
    /// <para>
    /// Timestamps are ISO-8601 UTC text so that lexicographic order and chronological
    /// order are the same thing — which is what lets "oldest first" be an
    /// <c>ORDER BY</c> rather than a decision taken after loading every row.
    /// <c>Outcome</c> is stored as its name, not its number, so renumbering the enum
    /// cannot silently reinterpret history that has already been written.
    /// </para>
    /// <para>
    /// <c>Version</c>, <c>ProblemCode</c>, <c>DeclarationRevision</c> and
    /// <c>RestorePointId</c> are nullable because each is genuinely absent in a real
    /// case: a success reports no problem, a discovery concerns no version, an attempt
    /// refused before reading a declaration has no revision, and install captures no
    /// restore point (CR-23).
    /// </para>
    /// </remarks>
    private const string OperationHistoryTable =
        """
        CREATE TABLE OperationHistory (
            Sequence            INTEGER PRIMARY KEY AUTOINCREMENT,
            OperationId         TEXT    NOT NULL UNIQUE,
            StartedAt           TEXT    NOT NULL,
            CompletedAt         TEXT    NOT NULL,
            PackageId           TEXT    NOT NULL,
            Version             TEXT        NULL,
            Operation           TEXT    NOT NULL,
            Outcome             TEXT    NOT NULL,
            ProblemCode         TEXT        NULL,
            DeclarationRevision TEXT        NULL,
            RestorePointId      TEXT        NULL,
            StepsCompleted      INTEGER NOT NULL,
            StepsTotal          INTEGER NOT NULL
        );

        CREATE INDEX IX_OperationHistory_StartedAt
            ON OperationHistory (StartedAt, Sequence);

        CREATE INDEX IX_OperationHistory_PackageId_StartedAt
            ON OperationHistory (PackageId, StartedAt DESC, Sequence DESC);
        """;

    /// <summary>
    /// Installed Packages — the installation record of 14-SOLUTION_ARCHITECTURE.md §10.4.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The key is <c>(PackageId, Version)</c>, not <c>PackageId</c>. Two versions of one
    /// Package are installed side by side by design (03-PACKAGE_SYSTEM.md version
    /// isolation), so a key on the identifier alone would make the second installation
    /// either fail or overwrite the first — and overwriting loses the created paths of a
    /// copy that is still on disk, which is exactly the state removal cannot recover
    /// from. Two rows for the <em>same</em> version is the opposite defect, and the
    /// primary key is what makes it impossible rather than merely unlikely.
    /// </para>
    /// <para>
    /// <c>DataDirectory</c> is nullable because a Package that declares none genuinely
    /// has none. Stored as an empty string instead it would resolve to the process's
    /// current directory the moment removal treats it as a path to protect, and removal
    /// would then spare — or delete — an unrelated directory (C26).
    /// </para>
    /// <para>
    /// <c>InstalledAt</c> is ISO-8601 UTC text for the same reason the history's
    /// timestamps are: lexicographic order and chronological order have to be the same
    /// thing, and an offset kept in the text would make the order depend on where the
    /// machine was.
    /// </para>
    /// <para>
    /// Created paths are <em>rows</em>, not a delimited column. Any single-character
    /// separator is a character a Windows path may legally contain — a comma, a space,
    /// even a newline in a name — so a joined column loses or splits a path on somebody
    /// else's machine and removal then deletes a path that was never created, or leaves
    /// one that was (Rule 16, C26). A row per path cannot lose one, and <c>Ordinal</c>
    /// keeps the sequence the installation produced, which is the order removal has to
    /// undo them in. The cascade is what guarantees no path row outlives the record that
    /// explains it; it only fires because every connection turns
    /// <c>PRAGMA foreign_keys</c> on.
    /// </para>
    /// <para>
    /// No separate index on <c>PackageId</c>: the primary key's own index is ordered on
    /// <c>(PackageId, Version)</c>, so a lookup by Package already uses it. A second
    /// index would cost every write and answer nothing new.
    /// </para>
    /// </remarks>
    private const string InstalledPackageTables =
        """
        CREATE TABLE InstalledPackage (
            PackageId           TEXT NOT NULL,
            Version             TEXT NOT NULL,
            InstallRoot         TEXT NOT NULL,
            DataDirectory       TEXT     NULL,
            DeclarationRevision TEXT NOT NULL,
            InstalledAt         TEXT NOT NULL,
            PRIMARY KEY (PackageId, Version)
        );

        CREATE TABLE InstalledPackagePath (
            PackageId TEXT    NOT NULL,
            Version   TEXT    NOT NULL,
            Ordinal   INTEGER NOT NULL,
            Path      TEXT    NOT NULL,
            PRIMARY KEY (PackageId, Version, Ordinal),
            FOREIGN KEY (PackageId, Version)
                REFERENCES InstalledPackage (PackageId, Version)
                ON DELETE CASCADE
        );
        """;

    /// <summary>
    /// Development Environments — the identity and supplied Packages of `05`.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>There is no status column, and its absence is the design.</b> `05` lists
    /// "Current Status" under Environment Identity, which reads like one; §21's answer to
    /// CR-24 is that it is not. A stored status is correct until the moment someone removes
    /// a Package, and from then on it is a row asserting <c>Ready</c> about an Environment
    /// that is not — wrong in a way nothing corrects and nobody sees, because the record
    /// looks exactly as it did when it was true. What is stored is identity, name, creation
    /// time and what the Environment supplies; the status is derived from those plus what
    /// is installed, every time it is asked for.
    /// </para>
    /// <para>
    /// <b>No column names a Project</b> (CR-24). The reference runs Project → Environment
    /// and only that way, so "which Projects use this Environment" is a query rather than a
    /// stored fact — a stored one would have to be maintained and would be wrong from the
    /// first time a Project was removed.
    /// </para>
    /// <para>
    /// The supplied Packages are <em>rows</em>, keyed on <c>(EnvironmentId, PackageId)</c>.
    /// The key is what makes "a Package appears at most once in an Environment" impossible
    /// to violate rather than merely checked: the same Package supplied twice is precisely
    /// <see cref="Core.Modules.EnvironmentManager.EnvironmentStatus.Invalid"/>, and a
    /// definition that could reach the store in that state would be one the user is told to
    /// fix by editing an Environment that already looks correct. It is a compound key
    /// rather than a global one because two Environments supplying the same Package is the
    /// ordinary case and must not collide — that is what sharing a machine's Packages
    /// between Environments means.
    /// </para>
    /// <para>
    /// <c>Version</c> is a single value, not a range: an Environment is an <em>answer</em>,
    /// and a range here would let two Projects sharing one Environment run against
    /// different versions of the same Package.
    /// </para>
    /// <para>
    /// <c>Ordinal</c> keeps the order the definition was written in. Rows come back in
    /// whatever order the engine finds convenient unless something orders them, and an
    /// Environment whose Packages reordered themselves between two screens looks like an
    /// Environment that changed.
    /// </para>
    /// <para>
    /// <c>CreatedAt</c> is ISO-8601 UTC text for the reason the other two tables' timestamps
    /// are: lexicographic order and chronological order have to be the same thing, so
    /// everything in this database sorts in one chronology. The cascade is what guarantees
    /// no supplied-Package row outlives the Environment that explains it; it fires only
    /// because every connection turns <c>PRAGMA foreign_keys</c> on.
    /// </para>
    /// <para>
    /// No index on <c>Name</c>. It is not a key — `05` lets two Environments share a name —
    /// and the listing is sorted, not searched, over a set the size of a developer's
    /// machine. An index would cost every write and answer nothing this application asks.
    /// </para>
    /// </remarks>
    private const string EnvironmentTables =
        """
        CREATE TABLE DevelopmentEnvironment (
            EnvironmentId TEXT NOT NULL,
            Name          TEXT NOT NULL,
            CreatedAt     TEXT NOT NULL,
            PRIMARY KEY (EnvironmentId)
        );

        CREATE TABLE EnvironmentSuppliedPackage (
            EnvironmentId TEXT    NOT NULL,
            PackageId     TEXT    NOT NULL,
            Version       TEXT    NOT NULL,
            Ordinal       INTEGER NOT NULL,
            PRIMARY KEY (EnvironmentId, PackageId),
            FOREIGN KEY (EnvironmentId)
                REFERENCES DevelopmentEnvironment (EnvironmentId)
                ON DELETE CASCADE
        );
        """;

    /// <summary>
    /// Registered Projects — the identity, location and type of `04`.
    /// </summary>
    /// <remarks>
    /// <para>
    /// SQLite, and this one is named rather than inferred: 10-TECHNOLOGY_STACK.md lists
    /// <b>Registered Projects</b> among the SQLite responsibilities in terms, and CR-5
    /// confirms the split it belongs to — operational data never in JSON, human-editable
    /// configuration never in SQLite. The values a developer edits are the Project's
    /// <em>configuration</em>, and those are one JSON file per Project, outside this
    /// database entirely.
    /// </para>
    /// <para>
    /// <b>There is no status column, and its absence is the design.</b> `04` lists "Current
    /// Status" under Project Identity, which reads like one; `05` says the same about an
    /// Environment and §21's answer to CR-24 reads it as derived. The reason carries over
    /// word for word: a stored status is correct until the moment something stops, and from
    /// then on it is a row asserting <c>Running</c> about a Project that is not — wrong in a
    /// way nothing corrects and nobody sees, because the record looks exactly as it did when
    /// it was true.
    /// </para>
    /// <para>
    /// <b>The location is not unique, and no constraint pretends it is.</b> `04` requires a
    /// Unique Identifier and says nothing about the directory, so registering one folder
    /// twice is permitted — and a <c>UNIQUE</c> here would be this application inventing a
    /// rule the specification does not have, discovered by a user at the moment their second
    /// registration failed for a reason nothing could explain.
    /// </para>
    /// <para>
    /// <c>ProjectType</c> is text rather than a number because it is an opaque identifier
    /// rather than a member of an enumeration: 00-ARCHITECTURE_RULES.md Rule 3 keeps every
    /// development tool's name out of the Core, so the type a Project carries is a value the
    /// catalog defines and this database merely holds. <c>Origin</c> is stored as its name
    /// for the reason every other enumeration in this schema is: renumbering cannot then
    /// silently reinterpret rows already written.
    /// </para>
    /// <para>
    /// <c>RegisteredAt</c> is ISO-8601 UTC text, so that lexicographic order and
    /// chronological order are the same thing and everything in this database sorts in one
    /// chronology.
    /// </para>
    /// <para>
    /// No index on <c>Name</c>. It is not a key — `04` lets two Projects share a name — and
    /// the listing is sorted, not searched, over a set the size of one developer's machine.
    /// An index would cost every write and answer nothing this application asks.
    /// </para>
    /// <para>
    /// <b>No table here holds anything of the user's.</b> The row names a directory; it never
    /// contains one. That is what makes `04`'s two guarantees — importing modifies nothing,
    /// removing deletes nothing — survive a <c>DELETE</c> against this table.
    /// </para>
    /// </remarks>
    private const string ProjectTables =
        """
        CREATE TABLE RegisteredProject (
            ProjectId    TEXT NOT NULL,
            Name         TEXT NOT NULL,
            Location     TEXT NOT NULL,
            ProjectType  TEXT NOT NULL,
            Origin       TEXT NOT NULL,
            RegisteredAt TEXT NOT NULL,
            PRIMARY KEY (ProjectId)
        );
        """;

    /// <summary>
    /// The Packages a Project depends on (`04`, Project Dependencies; slice 3.7).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A separate step rather than columns added to <c>RegisteredProject</c>, and a separate
    /// table rather than a list encoded into one: a Project may depend on <em>one or more</em>
    /// Packages, and the version bounds are two more values each. Encoding them into a text
    /// column would put a second format inside this database that only one method could read.
    /// </para>
    /// <para>
    /// It is step 6 rather than an edit to step 5 because step 5 has already shipped. Rule 16
    /// requires a store created by an earlier build to open in a later one, so a schema
    /// correction is always an append — the migrator runs what has not run yet, and editing a
    /// step that already ran on a machine changes nothing on that machine.
    /// </para>
    /// <para>
    /// <c>PRIMARY KEY (ProjectId, PackageId)</c> is the duplicate rule made structural: `04`
    /// says a Project may depend on a Package and says nothing about depending on one twice,
    /// and two rows would be two version ranges with no rule for choosing between them. The
    /// module refuses the set before it gets here; the key is what makes the refusal
    /// impossible to route around.
    /// </para>
    /// <para>
    /// <c>MinimumVersion</c> and <c>MaximumVersion</c> are nullable <em>together and
    /// separately</em>, because both bounds are optional and unbounded-below is not the same
    /// as unbounded-above. They are text, like every other version in this schema: a version
    /// is compared by its parts and never by magnitude, and a numeric column would order
    /// 8.3.9 after 8.3.14.
    /// </para>
    /// <para>
    /// <c>Ordinal</c> preserves the order the requirements were given in, the way
    /// <c>EnvironmentSuppliedPackage</c> does. Rule 12: the same store answers the same
    /// question the same way, and a set the engine returned in its own order would produce a
    /// screen whose rows moved between two readings that changed nothing.
    /// </para>
    /// <para>
    /// The cascade is what guarantees no requirement outlives the Project that explains it —
    /// and it is why removing a Project needs no second delete to stay honest. It fires only
    /// because every connection this store opens turns <c>PRAGMA foreign_keys</c> on.
    /// </para>
    /// </remarks>
    private const string ProjectRequirementTable =
        """
        CREATE TABLE ProjectRequiredPackage (
            ProjectId      TEXT    NOT NULL,
            PackageId      TEXT    NOT NULL,
            MinimumVersion TEXT    NULL,
            MaximumVersion TEXT    NULL,
            Ordinal        INTEGER NOT NULL,
            PRIMARY KEY (ProjectId, PackageId),
            FOREIGN KEY (ProjectId)
                REFERENCES RegisteredProject (ProjectId)
                ON DELETE CASCADE
        );
        """;

    /// <summary>
    /// The Environment a Project is assigned to (CR-24; `14` §6.10).
    /// </summary>
    /// <remarks>
    /// <para>
    /// A column added to <c>RegisteredProject</c> rather than a side table: unlike
    /// requirements, this is one value, not a set, and SQLite's <c>ALTER TABLE ... ADD
    /// COLUMN</c> can add it without rebuilding the table. Nullable, because a Project is
    /// registered before it is assigned an Environment — `13` §5 slice 3.4 treats the two
    /// as separate steps, and a required column would force a value neither this build nor
    /// `04` has one for at registration time.
    /// </para>
    /// <para>
    /// No <c>FOREIGN KEY</c>: SQLite cannot add one to an existing table without rebuilding
    /// it, and <c>RegisteredProject</c> itself carries none today. The reference is kept
    /// honest by the module instead — <c>ProjectEnvironmentAssigner</c> confirms the
    /// Environment exists (through <c>CanAssignAsync</c>) before this column is ever
    /// written, the same trust boundary the store already holds everywhere else in this
    /// class.
    /// </para>
    /// </remarks>
    private const string ProjectEnvironmentColumn =
        """
        ALTER TABLE RegisteredProject ADD COLUMN EnvironmentId TEXT NULL;
        """;

    /// <summary>Whether the user started this Project and has not stopped it since (CR-48).</summary>
    /// <remarks>What was asked for. The status is still observed and never stored.</remarks>
    private const string ProjectStartedColumn =
        """
        ALTER TABLE RegisteredProject ADD COLUMN StartRequested INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>
    /// Whether DevServer made an Environment by itself. Empty for one from before this was written down, which is then
    /// told by its name: see <see cref="SqliteEnvironmentStore.HasNameOfItsParts"/>.
    /// </summary>
    private const string EnvironmentOriginColumn =
        """
        ALTER TABLE DevelopmentEnvironment ADD COLUMN IsAutomatic INTEGER NULL;
        """;

    /// <summary>The downloads that are over (CR-85). A name and not a Package alone: WordPress is none.</summary>
    private const string DownloadTable =
        """
        CREATE TABLE Download (
            Sequence         INTEGER PRIMARY KEY AUTOINCREMENT,
            DownloadId       TEXT    NOT NULL UNIQUE,
            Name             TEXT    NOT NULL,
            Version          TEXT        NULL,
            PackageId        TEXT        NULL,
            Address          TEXT        NULL,
            StartedAt        TEXT    NOT NULL,
            TookMilliseconds INTEGER NOT NULL,
            BytesReceived    INTEGER NOT NULL,
            TotalBytes       INTEGER     NULL,
            Outcome          TEXT    NOT NULL,
            ProblemCode      TEXT        NULL
        );
        """;
}
