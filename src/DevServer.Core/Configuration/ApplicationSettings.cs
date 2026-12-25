namespace DevServer.Core.Configuration;

/// <summary>
/// Application Configuration — the settings that concern the application itself
/// (05-CONFIGURATION_SYSTEM.md).
/// </summary>
/// <remarks>
/// <para>
/// Stored as JSON, per 10-TECHNOLOGY_STACK.md ("Application Settings" is a JSON
/// responsibility). This type is the authoritative shape of that file.
/// </para>
/// <para>
/// Immutable: changes produce a new instance which is validated and then persisted as a
/// whole. 14-SOLUTION_ARCHITECTURE.md §11.5 rule 3 forbids partially applying a
/// configuration set.
/// </para>
/// <para>
/// <b>Deliberately absent:</b> "Update Preferences", which 05-CONFIGURATION_SYSTEM.md
/// also lists. No approved document states what it governs — application self-update is
/// specified nowhere (CR-8) — so it is not modelled rather than guessed at.
/// </para>
/// </remarks>
public sealed record ApplicationSettings
{
    /// <summary>
    /// The schema version of the settings file, so a file written by an earlier build
    /// loads in a later one (Rule 16; 14-SOLUTION_ARCHITECTURE.md §10.6).
    /// </summary>
    public int SettingsVersion { get; init; } = CurrentSettingsVersion;

    public AppLanguage Language { get; init; } = AppLanguage.English;

    public AppTheme Theme { get; init; } = AppTheme.Dark;

    /// <summary>
    /// How <see cref="AppTheme.Windows"/> is written to the file, where <see cref="Theme"/> is then the one that was shown.
    /// A version from before that choice takes the whole file for damaged when it meets a word it does not know, and
    /// begins again without any setting. Only the file has this: in the application it is always false.
    /// </summary>
    public bool ThemeFollowsWindows { get; init; }

    /// <summary>
    /// Download Location (05-CONFIGURATION_SYSTEM.md). <see langword="null"/> means
    /// "use the application default", which the paths service resolves. Storing null
    /// rather than the resolved default keeps one authoritative value: a user who never
    /// chose a location does not silently pin one.
    /// </summary>
    public string? DownloadLocation { get; init; }

    /// <summary>
    /// The Packages the catalog shows, by identifier. Empty means show every one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A user preference about a list, so Application Configuration rather than the
    /// operational store (`05`, `10`): nothing about it describes the machine, and it should
    /// follow the user rather than the installation.
    /// </para>
    /// <para>
    /// <b>Empty means all, and that is what makes the default safe.</b> A build that shipped
    /// with an explicit list would hide every Package added to the catalog afterwards, and
    /// the user would have to know a thing existed in order to reveal it.
    /// </para>
    /// <para>
    /// <b>It hides nothing that is installed.</b> The filter is applied to the catalog, and
    /// an installed Package stays on screen whether or not it was chosen — a Package that is
    /// on the machine and invisible cannot be updated, repaired or removed, which turns a
    /// display preference into a way to strand software.
    /// </para>
    /// </remarks>
    public IReadOnlyList<string> VisiblePackages { get; init; } = [];

    /// <summary>Where the last new Project was made, or null to suggest the usual place (CR-65).</summary>
    public string? ProjectsFolder { get; init; }

    /// <summary>Whether Projects also answer at <c>name.test</c>, which Windows was told about (CR-70).</summary>
    public bool ShortSiteNames { get; init; }

    /// <summary>How often databases are backed up by themselves (CR-66).</summary>
    public BackupSchedule BackupSchedule { get; init; } = BackupSchedule.Daily;

    /// <summary>How many scheduled backups of each database are kept.</summary>
    public int BackupsKept { get; init; } = 7;

    /// <summary>Where backups go, or null for this application's own data folder.</summary>
    public string? BackupFolder { get; init; }

    /// <summary>Whether what pages show with dump() is caught (CR-72).</summary>
    public bool CatchDumps { get; init; }

    /// <summary>Whether the first page of a Project is asked for once after it was started.</summary>
    public bool ChecksSites { get; init; } = true;

    /// <summary>The services that ran when the overview last looked (CR-82).</summary>
    public IReadOnlyList<string> LastServices { get; init; } = [];

    /// <summary>
    /// Whether environments and the full list of services are shown under Tools. Null until it was decided, which
    /// happens once: on for whoever has made an environment of their own, and off for everybody else.
    /// </summary>
    public bool? ShowAdvanced { get; init; }

    /// <summary>Whether DevServer goes on behind its tray icon when its window is closed.</summary>
    public bool KeepInTray { get; init; }

    /// <summary>The program a project's code is opened in, by the name it is known under, or null for the first one found.</summary>
    public string? Editor { get; init; }

    /// <summary>The projects the user was at last, the latest one first.</summary>
    public IReadOnlyList<string> LatestProjects { get; init; } = [];

    /// <summary>The settings schema version this build writes.</summary>
    public const int CurrentSettingsVersion = 1;

    public static ApplicationSettings Defaults => new();

    /// <summary>
    /// Compares by value, including <see cref="VisiblePackages"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A record's generated equality compares each property with <c>EqualityComparer</c>,
    /// which for a list means <em>reference</em> equality. Without this override, settings
    /// written and read back would never compare equal — two empty lists are two objects —
    /// and anything deciding "did this change" by comparing instances would answer yes on
    /// every load.
    /// </para>
    /// <para>
    /// Order matters and is not normalized. The list is what the user chose; sorting it here
    /// would make the value that is stored differ from the value that was set.
    /// </para>
    /// </remarks>
    public bool Equals(ApplicationSettings? other) =>
        other is not null &&
        SettingsVersion == other.SettingsVersion &&
        Language == other.Language &&
        Theme == other.Theme &&
        DownloadLocation == other.DownloadLocation &&
        ProjectsFolder == other.ProjectsFolder &&
        ShortSiteNames == other.ShortSiteNames &&
        BackupSchedule == other.BackupSchedule &&
        BackupsKept == other.BackupsKept &&
        BackupFolder == other.BackupFolder &&
        CatchDumps == other.CatchDumps &&
        ShowAdvanced == other.ShowAdvanced &&
        KeepInTray == other.KeepInTray &&
        Editor == other.Editor &&
        ChecksSites == other.ChecksSites &&
        LastServices.SequenceEqual(other.LastServices, StringComparer.Ordinal) &&
        LatestProjects.SequenceEqual(other.LatestProjects, StringComparer.Ordinal) &&
        VisiblePackages.SequenceEqual(other.VisiblePackages, StringComparer.Ordinal);

    public override int GetHashCode()
    {
        var hash = new HashCode();

        hash.Add(SettingsVersion);
        hash.Add(Language);
        hash.Add(Theme);
        hash.Add(DownloadLocation);
        hash.Add(ProjectsFolder);
        hash.Add(ShortSiteNames);
        hash.Add(BackupSchedule);
        hash.Add(BackupsKept);
        hash.Add(BackupFolder);
        hash.Add(CatchDumps);
        hash.Add(ShowAdvanced);
        hash.Add(KeepInTray);
        hash.Add(Editor);
        hash.Add(ChecksSites);

        foreach (var package in LastServices.Concat(LatestProjects).Concat(VisiblePackages))
        {
            hash.Add(package, StringComparer.Ordinal);
        }

        return hash.ToHashCode();
    }
}
