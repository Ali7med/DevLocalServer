namespace DevServer.Core.Results;

/// <summary>
/// Stable identifiers for the conditions this build can report.
/// </summary>
/// <remarks>
/// <para>
/// These are keys, not messages. The presentation layer maps each one to localized text
/// (14-SOLUTION_ARCHITECTURE.md §17.3 rule 5). Changing a value here breaks that mapping;
/// adding a code requires adding its localized text in every shipped language.
/// </para>
/// <para>
/// One registry, not one class per contract. Every group below is raised by a different
/// realization in a different file — the configuration store, the operational store, the
/// path resolver, the logging bootstrap — and none of them declares its own codes. That
/// is what makes "does every code the build can report have text in both languages" a
/// question one file answers. Codes declared beside their contracts were how
/// <c>installed_packages.*</c> came to be unreachable from L4: the class holding them was
/// internal to Infrastructure, so the Core workflow that has to tell "already installed"
/// from "the write failed" could not name either one.
/// </para>
/// </remarks>
public static class ProblemCodes
{
    // Configuration files — 05-CONFIGURATION_SYSTEM.md, 10-TECHNOLOGY_STACK.md (JSON)
    public const string ConfigurationFileUnreadable = "configuration.file_unreadable";
    public const string ConfigurationFileCorrupt = "configuration.file_corrupt";
    public const string ConfigurationWriteFailed = "configuration.write_failed";

    // Application Configuration values — 05-CONFIGURATION_SYSTEM.md
    public const string SettingsUnsupportedVersion = "settings.unsupported_version";
    public const string SettingsInvalidLanguage = "settings.invalid_language";
    public const string SettingsInvalidTheme = "settings.invalid_theme";
    public const string SettingsInvalidDownloadLocation = "settings.invalid_download_location";

    // Operational storage — 10-TECHNOLOGY_STACK.md
    /// <summary>The list of earlier downloads could not be read or changed (CR-85).</summary>
    public const string DownloadHistoryUnavailable = "download_history.unavailable";

    public const string StorageOpenFailed = "storage.open_failed";
    public const string StorageMigrationFailed = "storage.migration_failed";

    // Application paths
    public const string PathsNotWritable = "paths.not_writable";

    // Disk usage — how much of the machine this application's own storage areas occupy.
    // 14-SOLUTION_ARCHITECTURE.md §7.2 rule 2 keeps the ViewModel off the file system, so
    // the figure and the reasons it may be wrong both arrive as reported data.

    /// <summary>The area could not be measured at all, so there is no figure to show.</summary>
    /// <remarks>
    /// Reported rather than answered with zero, which is the entire reason this code exists.
    /// A folder the process may not read yields the same <c>0</c> as an empty one, and a
    /// dashboard reading "0 bytes" tells the user they are storing nothing — a stronger
    /// claim than "unavailable" and a false one. Nothing here decides what to do about it;
    /// §5.7 leaves that to the caller.
    /// </remarks>
    public const string DiskUsageUnreadable = "disk_usage.unreadable";

    /// <summary>Part of the area could not be read, so the figure is lower than the truth.</summary>
    /// <remarks>
    /// The case that actually happens: one subtree is refused and the rest counts normally.
    /// The bytes counted are real and worth showing, so this accompanies a value instead of
    /// replacing it — a measurement that discarded everything because one folder was locked
    /// would report nothing far more often than it had to.
    /// </remarks>
    public const string DiskUsagePartiallyMeasured = "disk_usage.partially_measured";

    /// <summary>The area's directory is not present, so nothing is stored in it.</summary>
    /// <remarks>
    /// A true zero, marked as one. Startup stage 4 creates these directories, so an absent
    /// one means something removed it — worth saying, and not worth presenting as a failure
    /// when the answer to the question asked is genuinely nothing.
    /// </remarks>
    public const string DiskUsageAreaMissing = "disk_usage.area_missing";

    // Logging foundation
    public const string LoggingInitializationFailed = "logging.initialization_failed";

    // Operation History — 14-SOLUTION_ARCHITECTURE.md §21, CR-12

    /// <summary>The operational store has not been initialized, so there is nowhere to write.</summary>
    public const string HistoryUnavailable = "history.unavailable";

    /// <summary>The entry could not be recorded. Per CR-12 this fails the operation.</summary>
    /// <remarks>
    /// The one write failure in the solution that is deliberately not survivable by the
    /// operation that caused it: an operation that ran but left no entry is one the user
    /// cannot later be told about at all.
    /// </remarks>
    public const string HistoryWriteFailed = "history.write_failed";

    /// <summary>The history could not be read.</summary>
    public const string HistoryReadFailed = "history.read_failed";

    /// <summary>Retention could not be enforced. Startup continues; the bound is not met.</summary>
    /// <remarks>
    /// Reported as a warning rather than an error because an over-long history is bounded
    /// waste. Graded as an error it would read, at startup, as a reason not to trust the
    /// application that had in fact started perfectly well.
    /// </remarks>
    public const string HistoryPruneFailed = "history.prune_failed";

    /// <summary>The problem report could not be saved in the folder that was chosen.</summary>
    public const string ReportNotSaved = "report.not_saved";

    // Restore points — 14-SOLUTION_ARCHITECTURE.md §6.12, CR-23, C43

    /// <summary>The prior state could not be captured, so the operation must not run.</summary>
    public const string RestorePointCaptureFailed = "restorepoint.capture_failed";

    /// <summary>
    /// A path was named that does not sit inside the versioned root it claims to belong
    /// to. Refused rather than repaired: the only paths the recovery contract may write or
    /// delete are ones it can prove it owns.
    /// </summary>
    public const string RestorePointPathOutsideRoot = "restorepoint.path_outside_root";

    /// <summary>No point exists for the identifier given.</summary>
    public const string RestorePointNotFound = "restorepoint.not_found";

    /// <summary>The point exists but its recorded description cannot be trusted.</summary>
    public const string RestorePointManifestCorrupt = "restorepoint.manifest_corrupt";

    /// <summary>The point's description names content the point does not contain.</summary>
    public const string RestorePointIncomplete = "restorepoint.point_incomplete";

    /// <summary>An item could not be put back. Fatal for the Package (CR-23).</summary>
    public const string RestorePointRestoreFailed = "restorepoint.restore_failed";

    /// <summary>A point that is no longer needed could not be discarded.</summary>
    public const string RestorePointReleaseFailed = "restorepoint.release_failed";

    // Installed Packages — 14-SOLUTION_ARCHITECTURE.md §10.4, C26

    /// <summary>The operational store has not been initialized, so there is nowhere to write.</summary>
    public const string InstalledPackagesUnavailable = "installed_packages.unavailable";

    /// <summary>The record could not be written or removed.</summary>
    public const string InstalledPackagesWriteFailed = "installed_packages.write_failed";

    /// <summary>
    /// This version of this Package is already recorded as installed.
    /// </summary>
    /// <remarks>
    /// Distinct from <see cref="InstalledPackagesWriteFailed"/> because the answer differs:
    /// an already recorded version is used, a failed write is retried. Overwriting instead
    /// would discard the created paths of the copy that is actually on disk, and removal
    /// would then miss its files (C26).
    /// </remarks>
    public const string InstalledPackagesAlreadyRecorded = "installed_packages.already_recorded";

    // ---- installation ----

    /// <summary>
    /// The requested version of this Package is already installed.
    /// </summary>
    /// <remarks>
    /// Installation refuses rather than reinstalling over it. Installation captures no
    /// restore point — correctly, because it normally creates a root that did not exist
    /// (CR-23) — so overwriting an existing version would replace an installation a
    /// Project may be resolving to right now, with nothing to put back. Replacing
    /// something is what update is for.
    /// </remarks>
    public const string PackageVersionAlreadyInstalled = "install.version_already_installed";

    /// <summary>
    /// A Package this one declares it requires (`17` §3.3 <c>dependsOn</c>) is not installed
    /// at all.
    /// </summary>
    /// <remarks>
    /// Checked before the install proceeds, from the target's own declaration
    /// (<see cref="DevServer.Core.Abstractions.IDeclaredDependencySource"/>) rather than
    /// after it fails partway through — installing something whose dependency is missing
    /// would leave a Package on disk that cannot work, with nothing to say why. Kept apart
    /// from <see cref="PackageDependencyVersionOutOfRange"/> for the reason
    /// <see cref="EnvironmentPackageNotInstalled"/> gives: the user's next action differs.
    /// </remarks>
    public const string PackageDependencyNotInstalled = "install.dependency_not_installed";

    /// <summary>
    /// A Package this one declares it requires is installed, but not at a version the
    /// requirement's range accepts.
    /// </summary>
    /// <remarks>
    /// The counterpart to <see cref="PackageDependencyNotInstalled"/>: installing the
    /// dependency again will not help, since a copy is already present. The user's action is
    /// to install a different version of it, not to install it at all.
    /// </remarks>
    public const string PackageDependencyVersionOutOfRange = "install.dependency_version_out_of_range";

    /// <summary>
    /// A Package that is installed conflicts with the one about to be installed
    /// (`17` §3.3 <c>incompatibleWith</c>).
    /// </summary>
    /// <remarks>
    /// Refused rather than left to surface as a runtime failure between the two: the
    /// declaration already names the pair, so the check can be made before either is
    /// touched, the same way an unmet requirement is.
    /// </remarks>
    public const string PackageDependencyConflict = "install.dependency_conflict";

    // ---- repository definitions ----
    //
    // A separate area from `repository.*`, which means retrieving and verifying an
    // artifact. These concern the file that says which repositories exist, and the two
    // failures need different reactions: one leaves the user unable to reach a Package,
    // the other leaves them unable to say where Packages come from.

    /// <summary>The definitions file exists but could not be opened.</summary>
    /// <remarks>
    /// Distinct from <see cref="RepositoryDefinitionsFileCorrupt"/> because the answer
    /// differs: an unreadable file is usually a permission or lock the user can clear,
    /// while a corrupt one has to be edited or deleted.
    /// </remarks>
    public const string RepositoryDefinitionsFileUnreadable = "repository_definitions.file_unreadable";

    /// <summary>The definitions file could not be understood.</summary>
    /// <remarks>
    /// Reported on every read until it is fixed, and the file is <b>left where the user
    /// wrote it</b>. Moving it aside would make the next read take the first-run branch and
    /// silently restore the shipped defaults — so a developer who switched the official
    /// repository off to work offline would find it back on, with no trace of either the
    /// corruption or the reversion.
    /// </remarks>
    public const string RepositoryDefinitionsFileCorrupt = "repository_definitions.file_corrupt";

    /// <summary>The definitions could not be saved.</summary>
    public const string RepositoryDefinitionsWriteFailed = "repository_definitions.write_failed";

    /// <summary>The file declares a format version this build does not know.</summary>
    /// <remarks>
    /// A warning rather than a refusal: an older build meeting a newer file should say so
    /// and carry on with what it understands, not deny the user their repositories.
    /// </remarks>
    public const string RepositoryDefinitionsUnsupportedVersion = "repository_definitions.unsupported_version";

    /// <summary>A repository was defined without an identifier.</summary>
    public const string RepositoryDefinitionsIdMissing = "repository_definitions.id_missing";

    /// <summary>Two repositories share an identifier.</summary>
    /// <remarks>
    /// Reported rather than resolved by keeping one. Consultation order is data, so
    /// silently dropping a duplicate would change which repository answers first — a
    /// change nobody made and nobody can see.
    /// </remarks>
    public const string RepositoryDefinitionsDuplicateId = "repository_definitions.duplicate_id";

    /// <summary>A repository names a kind this version does not have.</summary>
    public const string RepositoryDefinitionsUnknownKind = "repository_definitions.unknown_kind";

    /// <summary>The official repository was given a directory.</summary>
    /// <remarks>
    /// Refused because it is the shape CR-6 rules out: the official repository has no
    /// single location, since every version names its own inside its declaration. A
    /// directory here would be a location the application invented — the application
    /// deciding where code comes from.
    /// </remarks>
    public const string RepositoryDefinitionsOfficialHasDirectory = "repository_definitions.official_has_directory";

    /// <summary>The local cache repository was defined without a directory.</summary>
    public const string RepositoryDefinitionsCacheDirectoryMissing = "repository_definitions.cache_directory_missing";

    /// <summary>
    /// The local cache repository names a directory other than the application's own
    /// download directory, which is the only cache this build has.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The counterpart of <see cref="RepositoryDefinitionsOfficialHasDirectory"/>, and
    /// refused for the same sentence: CR-6 defines the Local Cache Repository as <em>the
    /// application's own download directory</em>. One directory, named by
    /// <c>IAppPaths.DefaultDownloadDirectory</c> — which is why one
    /// <c>IArtifactCache</c> is registered and why one type decides the layout (§12.6).
    /// A definition naming somewhere else describes a cache this build cannot address.
    /// </para>
    /// <para>
    /// Reported rather than ignored, and that is the whole reason this code exists. The
    /// value was previously accepted and never read: the user pointed the cache
    /// elsewhere, nothing was said, and every artifact was fetched again into the
    /// directory they thought they had moved. A setting the application accepts and does
    /// not honour is the silent failure §17.4 rule 1 forbids and the unpredictability
    /// Rule 12 forbids.
    /// </para>
    /// <para>
    /// Whether a user <em>should</em> be able to relocate the cache is a product question
    /// no approved document answers, raised as <b>CR-27</b>. Until it is answered this
    /// build reports rather than guesses, because guessing would silently move where
    /// verified artifacts are kept.
    /// </para>
    /// </remarks>
    public const string RepositoryDefinitionsCacheDirectoryUnsupported =
        "repository_definitions.cache_directory_unsupported";

    // ---- repository ----
    // Availability — `06` "Repository Availability", §12.4.

    /// <summary>
    /// A configured repository could not answer, so it was left out of the result.
    /// </summary>
    /// <remarks>
    /// <para>
    /// `06` requires an unavailable repository to be notified to the user, and §12.4 makes
    /// that "a reported condition, not a failure of the application". This is the code that
    /// carries it. <see cref="Problem.Component"/> is <b>always</b> the repository's own
    /// identifier — a report saying only "a repository is unavailable" would leave the user
    /// unable to act on the one thing they configured, and would be indistinguishable from
    /// the case where all of them failed.
    /// </para>
    /// <para>
    /// Distinct from every <c>repository_definitions.*</c> code, which concern the file
    /// that says which repositories exist: those leave the user unable to say where
    /// Packages come from, this one leaves a repository they defined correctly unable to
    /// answer today. Distinct from <see cref="RepositoryRetrievalFailed"/> too — that is
    /// one artifact failing to arrive, this is a repository failing to be consulted at all.
    /// </para>
    /// </remarks>
    public const string RepositoryUnavailable = "repository.unavailable";

    // Transport — C44, §12.5 rule 1.

    /// <summary>The location is not an absolute URI, so no transport guarantee applies.</summary>
    public const string RepositoryLocationInvalid = "repository.location_invalid";

    /// <summary>
    /// The location named a transport other than HTTPS.
    /// </summary>
    /// <remarks>
    /// Reported rather than repaired. Rewriting <c>http</c> to <c>https</c> would hide
    /// that a declaration said something it should not have, and the same declaration
    /// would keep saying it on every machine that installs the Package (CR-6).
    /// </remarks>
    public const string RepositoryLocationNotHttps = "repository.location_not_https";

    /// <summary>
    /// The response was served over an unencrypted transport after redirection.
    /// </summary>
    /// <remarks>
    /// Distinct from <see cref="RepositoryLocationNotHttps"/> because the declaration was
    /// correct and the server was not: the diagnosis is "this distribution point
    /// downgrades", not "this declaration is wrong".
    /// </remarks>
    public const string RepositoryTransportInsecure = "repository.transport_insecure";

    /// <summary>The artifact could not be fetched: transport, certificate or status failure.</summary>
    /// <remarks>
    /// A certificate that does not validate arrives here, and it arrives as a failure. It
    /// is never a reason to retry with validation disabled (§12.5 rule 1).
    /// </remarks>
    public const string RepositoryRetrievalFailed = "repository.retrieval_failed";

    /// <summary>A version declares several addresses and none of them gave the right file.</summary>
    /// <remarks>Reported together with the condition each address ended in.</remarks>
    public const string RepositoryAllLocationsFailed = "repository.all_locations_failed";

    // Verification — C38, C45, §12.5 rules 2 and 3.

    /// <summary>The index records a size and the bytes on disk are a different size.</summary>
    /// <remarks>
    /// Reported separately from <see cref="RepositoryHashMismatch"/> because it is the
    /// common accident — a truncated transfer, an error page saved as an archive — and a
    /// hash mismatch says nothing about which of those happened.
    /// </remarks>
    public const string RepositorySizeMismatch = "repository.size_mismatch";

    /// <summary>The bytes do not hash to what the shipped index says they must.</summary>
    public const string RepositoryHashMismatch = "repository.hash_mismatch";

    /// <summary>The bytes do not carry the vendor's signature (CR-31).</summary>
    public const string RepositorySignatureInvalid = "repository.signature_invalid";

    /// <summary>The index entry names a hash algorithm this build does not implement.</summary>
    /// <remarks>
    /// Refused rather than compared with the algorithm this build happens to have: a
    /// SHA-512 digest compared against a SHA-256 computation never matches, and an entry
    /// silently downgraded to a weaker algorithm matches far too easily.
    /// </remarks>
    public const string RepositoryUnsupportedAlgorithm = "repository.unsupported_algorithm";

    // Local Cache Repository — §12.6.

    /// <summary>
    /// The cache path a request resolves to is not inside the cache root, or cannot be
    /// formed at all.
    /// </summary>
    /// <remarks>
    /// The Package identifier, the version and the file name all originate outside this
    /// process. A version of <c>..\..\Windows\System32</c> would otherwise decide where a
    /// downloaded file lands.
    /// </remarks>
    public const string RepositoryCachePathRejected = "repository.cache_path_rejected";

    /// <summary>The verified artifact could not be written into the cache.</summary>
    public const string RepositoryCacheWriteFailed = "repository.cache_write_failed";

    // Integrity index — the trust root, §12.6.

    /// <summary>The shipped index is not present, so nothing can be verified.</summary>
    /// <remarks>
    /// A failure, not an empty index. An installation that proceeds because the trust root
    /// is missing is an unverified installation, and it would look exactly like a working
    /// one.
    /// </remarks>
    public const string RepositoryIntegrityIndexMissing = "repository.integrity_index_missing";

    /// <summary>The shipped index exists but could not be read.</summary>
    public const string RepositoryIntegrityIndexUnreadable = "repository.integrity_index_unreadable";

    /// <summary>The shipped index could not be parsed, or contradicts itself.</summary>
    public const string RepositoryIntegrityIndexCorrupt = "repository.integrity_index_corrupt";

    /// <summary>The index holds no entry for the reference the declaration names.</summary>
    /// <remarks>
    /// The failure that appears the moment someone adds a version to a declaration and
    /// forgets the index. Treated as "nothing to compare against, so nothing is verified"
    /// — never as "no hash recorded, so anything matches".
    /// </remarks>
    public const string RepositoryIntegrityEntryMissing = "repository.integrity_entry_missing";

    /// <summary>
    /// The entry exists but carries a placeholder rather than a published vendor hash.
    /// </summary>
    /// <remarks>
    /// Distinct from <see cref="RepositoryIntegrityEntryMissing"/> because the answer
    /// differs: a missing entry is a declaration that got ahead of the index, a placeholder
    /// is an index entry nobody has filled in yet. Both fail closed; only one of them is
    /// fixed by adding a line.
    /// </remarks>
    public const string RepositoryIntegrityEntryPlaceholder = "repository.integrity_entry_placeholder";

    /// <summary>The entry is present but not usable: no algorithm, or a hash that is not hexadecimal.</summary>
    public const string RepositoryIntegrityEntryInvalid = "repository.integrity_entry_invalid";

    // ---- step ----
    // The set of kinds is closed (`17` §3.5); the exit code of a failed installer belongs
    // in Problem.Detail, which reaches the log, never in a key, which reaches a translator.

    /// <summary>
    /// The step named a kind this build does not implement.
    /// </summary>
    /// <remarks>
    /// Reported, never ignored. The set of kinds is closed (`17` §3.5), so an unrecognized
    /// kind means the declaration and this executor disagree about what the Package needs.
    /// An executor that skipped it would install a Package while silently omitting a step
    /// the declaration said was required, and report success for the result.
    /// </remarks>
    public const string StepUnknownKind = "step.unknown_kind";

    /// <summary>A parameter the kind requires was not supplied by resolution.</summary>
    public const string StepParameterMissing = "step.parameter_missing";

    /// <summary>A parameter was supplied but cannot be used as the kind requires.</summary>
    public const string StepParameterInvalid = "step.parameter_invalid";

    /// <summary>A resolved path left the root the step was confined to (C37).</summary>
    public const string StepPathOutsideRoot = "step.path_outside_root";

    /// <summary>The archive is absent, truncated, or not an archive.</summary>
    public const string StepArchiveUnreadable = "step.archive_unreadable";

    /// <summary>
    /// A file that goes into another program was built for a later release of it, and would not load.
    /// </summary>
    public const string StepLibraryNeedsNewer = "step.library_needs_newer";

    /// <summary>
    /// An archive entry would have been written outside the extraction root.
    /// </summary>
    /// <remarks>
    /// The Zip Slip defect. Distinct from <see cref="StepPathOutsideRoot"/> because the
    /// source differs and so does the response: a declared path that escapes is a catalog
    /// fault to fix, while an archive entry that escapes is a hostile or corrupt artifact,
    /// and the operation that retrieved it is the thing to distrust.
    /// </remarks>
    public const string StepArchiveEntryEscapesRoot = "step.archive_entry_escapes_root";

    /// <summary>Extraction started but could not finish writing.</summary>
    public const string StepExtractFailed = "step.extract_failed";

    /// <summary>The directory could not be created.</summary>
    public const string StepDirectoryCreateFailed = "step.directory_create_failed";

    /// <summary>
    /// The retrieved artifact could not be copied into the versioned root.
    /// </summary>
    /// <remarks>
    /// Kept apart from <see cref="StepExtractFailed"/> because what the user does about it
    /// differs: an archive that will not unpack is usually an incomplete download, while a
    /// single verified file that will not copy is the destination — space, permissions, or
    /// the file being held open by a running copy of the tool itself.
    /// </remarks>
    public const string StepArtifactPlaceFailed = "step.artifact_place_failed";

    /// <summary>The declared template is not present in the shipped content.</summary>
    public const string StepTemplateMissing = "step.template_missing";

    /// <summary>
    /// The template carries a placeholder no declared value resolves.
    /// </summary>
    /// <remarks>
    /// A failure rather than a literal write. Writing <c>{dataDir}</c> into a configuration
    /// file produces a tool that fails at first start with a message pointing nowhere near
    /// the declaration that caused it — the operation reports success and the user is left
    /// diagnosing someone else's server.
    /// </remarks>
    public const string StepTemplatePlaceholderUnresolved = "step.template_placeholder_unresolved";

    /// <summary>The rendered file could not be written.</summary>
    public const string StepTemplateWriteFailed = "step.template_write_failed";

    /// <summary>The executable the step names is not on disk.</summary>
    public const string StepExecutableMissing = "step.executable_missing";

    /// <summary>The process could not be started at all.</summary>
    public const string StepProcessStartFailed = "step.process_start_failed";

    /// <summary>The process exceeded the step's timeout and was stopped (§15.3 rule 4).</summary>
    public const string StepProcessTimedOut = "step.process_timed_out";

    /// <summary>
    /// The process ran to completion and reported failure.
    /// </summary>
    /// <remarks>
    /// The exit code itself goes in the developer-facing detail. A code per exit value
    /// would put a vendor installer's private numbering into the localization table, where
    /// nobody could write text for it.
    /// </remarks>
    public const string StepProcessExitCode = "step.process_exit_code";

    /// <summary>The service definition is not usable as declared.</summary>
    public const string StepServiceDefinitionInvalid = "step.service_definition_invalid";

    // ---- package_configuration ----
    // One installed version's own configuration file, inside its versioned root (CR-5).

    /// <summary>The installed version has no configuration file.</summary>
    /// <remarks>
    /// A reported condition, not an empty configuration. Answering with declared defaults
    /// would repair a damaged installation silently and discard the user's settings; `07`
    /// is what decides what to do about it.
    /// </remarks>
    public const string PackageConfigurationMissing = "package_configuration.missing";

    /// <summary>The file exists but does not describe a configuration.</summary>
    /// <remarks>
    /// Kept distinct from <see cref="PackageConfigurationMissing"/> because it is the
    /// distinction repair acts on: a corrupt file may still hold the user's values in a
    /// recoverable form, an absent one holds nothing.
    /// </remarks>
    public const string PackageConfigurationCorrupt = "package_configuration.corrupt";

    /// <summary>The file was written by a build whose format this one does not know.</summary>
    public const string PackageConfigurationUnsupportedVersion = "package_configuration.unsupported_version";

    /// <summary>The file exists and parses, but could not be read from disk.</summary>
    /// <remarks>
    /// Distinct from <see cref="PackageConfigurationCorrupt"/> because the answer differs:
    /// this is retried, corrupt is repaired.
    /// </remarks>
    public const string PackageConfigurationUnreadable = "package_configuration.unreadable";

    /// <summary>The values could not be stored.</summary>
    public const string PackageConfigurationWriteFailed = "package_configuration.write_failed";

    /// <summary>
    /// The configuration file found in this root describes a different installation.
    /// </summary>
    public const string PackageConfigurationIdentityMismatch = "package_configuration.identity_mismatch";

    /// <summary>
    /// A versioned root was named that this store cannot prove it may read or write inside.
    /// </summary>
    /// <remarks>
    /// Refused rather than resolved, for the same reason CR-23's restore point refuses one:
    /// the only paths a component may write are ones it can show it owns.
    /// </remarks>
    public const string PackageConfigurationPathOutsideRoot = "package_configuration.path_outside_root";

    // ---- environment ----
    // 14-SOLUTION_ARCHITECTURE.md §6.10, CR-2, CR-3, CR-24. One area for both sides of the
    // boundary: the Environment Manager decides what an Environment may say about itself,
    // the operational store decides whether it could be read or written, and the user is
    // told about an Environment either way. The module cannot reference Infrastructure
    // (Rule 3) and Infrastructure does not own the module's vocabulary, so before these
    // were gathered here the same condition existed as two constants in two assemblies —
    // which is how one situation acquires two sentences.

    /// <summary>An Environment was asked for under a blank name.</summary>
    /// <remarks>
    /// The one refusal creation makes about the definition itself. Names need not be unique
    /// — two Environments called "PHP" are the user's business, and refusing the second would
    /// be this application deciding what the user may call their own things — but a blank one
    /// leaves a row that cannot be told from any other blank row, and the identifier is never
    /// shown, so there would be nothing on screen to choose between them.
    /// </remarks>
    public const string EnvironmentNameMissing = "environment.name_missing";

    /// <summary>The definition supplies the same Package more than once.</summary>
    /// <remarks>
    /// <para>
    /// This is what makes an Environment <c>Invalid</c> rather than <c>Incomplete</c>, and
    /// the two are fixed differently (`05`): this one is edited, an incomplete one is
    /// satisfied by installing something. An Environment is an <em>answer</em> to "which
    /// version will the Projects sharing this run against"; supplying one Package twice is
    /// two answers, and whichever a later start happened to pick would be a choice nobody
    /// made.
    /// </para>
    /// <para>
    /// Reported, never deduplicated. Silently keeping one of the two versions would answer
    /// a question the user asked badly by choosing for them, and the Environment would then
    /// supply a version nobody selected. It is also exactly <c>EnvironmentStatus.Invalid</c>,
    /// which the user fixes by editing the definition — and they cannot edit a mistake they
    /// were never shown.
    /// </para>
    /// <para>
    /// One code, though the module's validator and the store both refuse it: it is one
    /// condition seen from the two sides of a boundary. Two keys would be two entries in the
    /// localization table that have to say the same thing, which is how they come to say
    /// slightly different things and the user is shown a different sentence depending on
    /// which layer noticed first.
    /// </para>
    /// </remarks>
    public const string EnvironmentDuplicateSuppliedPackage = "environment.duplicate_supplied_package";

    /// <summary>Something the Environment supplies is not installed at all.</summary>
    /// <remarks>
    /// Kept apart from <see cref="EnvironmentPackageVersionUnavailable"/> for the reason
    /// <c>UnmetReason</c> keeps them apart: the user's next action differs, and one report
    /// for both would send them to install a Package that is already there.
    /// </remarks>
    public const string EnvironmentPackageNotInstalled = "environment.package_not_installed";

    /// <summary>The Package is installed, but not at the version the Environment names.</summary>
    /// <remarks>
    /// The counterpart to <see cref="EnvironmentPackageNotInstalled"/>, and the distinction
    /// is the whole of what the user does next: nothing is missing here, so installing the
    /// Package again would change nothing — the Environment has to be pointed at a version
    /// that is present, or that version has to be added.
    /// </remarks>
    public const string EnvironmentPackageVersionUnavailable = "environment.package_version_unavailable";

    /// <summary>One supplied Package's service did not start.</summary>
    /// <remarks>
    /// <para>
    /// <b>This is what replaced <c>environment.activation_unavailable</c>.</b> That code meant
    /// "nobody has decided what activation does"; CR-46 was answered on 2026-08-13 and the
    /// workflow was built, so the refusal was deleted rather than reworded — a stable code that
    /// outlives the condition it names is how a caller comes to handle a case that can no
    /// longer occur.
    /// </para>
    /// <para>
    /// The detail names the Package. What the Service Manager reported travels alongside, so
    /// "the port is taken" and "the service is disabled" stay distinguishable — this code says
    /// which member of the Environment failed, not why.
    /// </para>
    /// </remarks>
    public const string EnvironmentActivationFailed = "environment.activation_failed";

    /// <summary>A supplied Package's service was not started, because something it requires failed.</summary>
    /// <remarks>
    /// CR-46(b)'s containment, reported rather than silent. This Package was going to be
    /// started <em>after</em> the one that failed and <em>because of</em> it, so attempting it
    /// would start a web server against a database that is not there. It is not a failure of
    /// this Package and nothing about it needs fixing — which is why it is its own code and not
    /// <see cref="EnvironmentActivationFailed"/> repeated: a user reading two identical codes
    /// would go looking for two faults.
    /// </remarks>
    public const string EnvironmentActivationSkipped = "environment.activation_skipped";

    /// <summary>
    /// A supplied Package's service was started and then stopped again, because something it
    /// requires failed later.
    /// </summary>
    /// <remarks>
    /// The other half of CR-46(b), and the reason it is not a rollback: only the failure's
    /// dependency closure is undone. Everything independent of the failure keeps running,
    /// because throwing away work that succeeded and is correct is not something a user wants
    /// at the moment their machine is already churning.
    /// </remarks>
    public const string EnvironmentActivationStopped = "environment.activation_stopped";

    /// <summary>
    /// A supplied Package's service should have been stopped again, and would not stop.
    /// </summary>
    /// <remarks>
    /// An error where <see cref="EnvironmentActivationStopped"/> is a warning, and the
    /// distinction is the whole point: that one says a service the activation gave up on is
    /// down, this one says it is still running against a dependency that never came up. Nothing
    /// later in the activation corrects it, so naming it as the same "taken down again" would
    /// tell the user the one thing about this Environment that is not true.
    /// </remarks>
    public const string EnvironmentActivationStranded = "environment.activation_stranded";

    /// <summary>One supplied Package's service did not stop.</summary>
    /// <remarks>
    /// Deactivation stops everything it can and reports what it could not, rather than
    /// abandoning the rest at the first refusal: a half-stopped Environment nobody finished
    /// stopping is worse than a fully attempted one with a named exception. Never forced —
    /// a service that will not stop is reported and left alone (Rule 13, `14` §15.4).
    /// </remarks>
    public const string EnvironmentDeactivationFailed = "environment.deactivation_failed";

    /// <summary>The operational store has not been initialized, or refused without naming a reason.</summary>
    /// <remarks>
    /// There is nowhere to read or write. Also the module's fallback, and never its first
    /// choice: when the store reports problems the module passes those on, because the store
    /// knows whether it could not be read or held nothing. This covers the one case that
    /// would otherwise be silent — a refusal carrying no problem at all, which would reach
    /// the caller as a failure with nothing in it to show or log.
    /// </remarks>
    public const string EnvironmentUnavailable = "environment.unavailable";

    /// <summary>The Environment could not be read.</summary>
    /// <remarks>
    /// Kept apart from <see cref="EnvironmentNotFound"/> because the answers differ
    /// absolutely: a store that could not be read says nothing about whether the Environment
    /// exists, while a reported absence says it does not. A caller that merged them would
    /// delete a Project's Environment reference on the strength of a locked file.
    /// </remarks>
    public const string EnvironmentReadFailed = "environment.read_failed";

    /// <summary>No Environment is stored under the identifier given.</summary>
    /// <remarks>
    /// Reported rather than answered with an Environment that supplies nothing. Supplying
    /// nothing is <c>Incomplete</c> and is fixed by adding a Package; an identifier nothing
    /// answers to means a Project points at something that no longer exists, and only one
    /// of those two is fixed by editing an Environment.
    /// </remarks>
    public const string EnvironmentNotFound = "environment.not_found";

    /// <summary>The Environment could not be written or removed.</summary>
    /// <remarks>
    /// Distinct from <see cref="EnvironmentUnavailable"/> because the store was there and
    /// the write still did not land: one is retried after the application is restarted, the
    /// other after whatever holds the store lets go.
    /// </remarks>
    public const string EnvironmentWriteFailed = "environment.write_failed";

    /// <summary>An Environment was to be deleted that a Project uses.</summary>
    public const string EnvironmentInUse = "environment.in_use";

    /// <summary>An Environment is already stored under that identity.</summary>
    /// <remarks>
    /// Never overwritten. Overwriting would replace the supplied Packages of an Environment
    /// several Projects may be resolving against right now, from a call that believed it
    /// was creating something new — and nothing would say which Projects had just changed
    /// (CR-24).
    /// </remarks>
    public const string EnvironmentAlreadyDefined = "environment.already_defined";

    // ---- project ----
    // 04-PROJECT_SYSTEM.md, 05-CONFIGURATION_SYSTEM.md (CR-5), `14` §6.1. One area for
    // every side of the boundary, as the environment group above is: the Project Manager
    // decides what a registration may say, the operational store decides whether the row
    // could be read or written, the configuration store decides the same for the JSON file,
    // and the file remover decides whether a deletion finished. The user is told about a
    // Project either way, and the module cannot reference Infrastructure (Rule 3) while
    // Infrastructure does not own the module's vocabulary — so codes declared beside their
    // contracts would be one condition spelled twice, in two assemblies.

    /// <summary>A Project was registered under a blank name.</summary>
    /// <remarks>
    /// The identifier is never shown, so two blank rows are two things the user cannot tell
    /// apart in the only place they will ever see them. Names need not be unique — `04`
    /// lists Unique Identifier and Name separately, and two Projects called "shop" are the
    /// user's business — but a name has to be something.
    /// </remarks>
    public const string ProjectNameMissing = "project.name_missing";

    /// <summary>A Project was registered with no location at all.</summary>
    /// <remarks>
    /// Kept apart from <see cref="ProjectLocationNotFound"/> because they are different
    /// mistakes: nothing was entered, versus something was entered and is not there. One
    /// code for both would produce a message that fits neither.
    /// </remarks>
    public const string ProjectLocationMissing = "project.location_missing";

    /// <summary>Nothing exists at the location given.</summary>
    /// <remarks>
    /// `04` calls a Project "a local development application", so a path that is not there
    /// is not one. Refused at registration rather than recorded, because a Project whose
    /// directory has never existed fails at the point of use — long after the screen where
    /// the user could have corrected the path (`14` §17.4 rule 2).
    /// </remarks>
    public const string ProjectLocationNotFound = "project.location_not_found";

    /// <summary>The location exists and is a file rather than a directory.</summary>
    /// <remarks>
    /// Its own code because the user's next action differs: a path that is not there was
    /// mistyped or moved, while a path that is a file means they picked the application's
    /// entry point instead of the folder holding it.
    /// </remarks>
    public const string ProjectLocationNotADirectory = "project.location_not_a_directory";

    /// <summary>The location could not be examined at all.</summary>
    /// <remarks>
    /// The operating system refused the path, or would not resolve it. Distinct from an
    /// absence: a caller cannot tell the user to choose a different folder if it cannot tell
    /// "this folder is missing" from "this is not a path".
    /// </remarks>
    public const string ProjectLocationUnreadable = "project.location_unreadable";

    /// <summary>The Project type given is not a well-formed type identifier.</summary>
    /// <remarks>
    /// Well-formedness only, and the limit is deliberate. Whether a value names a type this
    /// application supports cannot be checked in the Core: the Core holds no development
    /// tool's name (Rule 3), and no document in this repository defines the catalog of
    /// supported types or where it lives. Refusing a malformed identifier is what can be
    /// guaranteed; refusing an unknown one would mean inventing the list.
    /// </remarks>
    public const string ProjectTypeUnsupported = "project.type_unsupported";

    /// <summary>Automatic type identification is refused: no specification defines it.</summary>
    /// <remarks>
    /// <para>
    /// `04` requires identification from "their standard project structure", and <b>no
    /// document in this repository names one file, directory or manifest that identifies any
    /// supported type</b> — nor the set of types itself. Choosing markers here would be a
    /// product decision with a silent wrong answer, classified by whichever rule happened to
    /// be checked first, with nothing on any screen to show that a choice was made.
    /// </para>
    /// <para>
    /// So it is refused, and `04`'s manual selection is the path that works. Nothing failed
    /// and nothing is to be retried, which is what separates this from every other code in
    /// this area — and it is now the only code in the file of that shape, since
    /// <c>environment.activation_unavailable</c> was retired when CR-46 was answered and
    /// built. A refusal is visible; an assumption is not.
    /// </para>
    /// </remarks>
    public const string ProjectTypeIdentificationUnavailable = "project.type_identification_unavailable";

    /// <summary>The shipped list of Project kinds is missing or wrong, so none can be recognised (CR-26).</summary>
    public const string ProjectTypesUnreadable = "project.types_unreadable";

    /// <summary>No Project is registered under the identifier given.</summary>
    /// <remarks>
    /// Reported rather than answered with an empty Project. A Project with no configuration
    /// yet is ordinary and is fixed by configuring it; an identifier nothing answers to
    /// means something points at a registration that is gone, and only one of those is fixed
    /// by editing a Project.
    /// </remarks>
    public const string ProjectNotFound = "project.not_found";

    /// <summary>The Project could not be read.</summary>
    /// <remarks>
    /// Kept apart from <see cref="ProjectNotFound"/> because the answers differ absolutely:
    /// a store that could not be read says nothing about whether the Project exists, while a
    /// reported absence says it does not. A caller that merged them would drop a
    /// registration on the strength of a locked file.
    /// </remarks>
    public const string ProjectReadFailed = "project.read_failed";

    /// <summary>The Project could not be written or removed.</summary>
    /// <remarks>
    /// Distinct from <see cref="ProjectUnavailable"/> because the store was there and the
    /// write still did not land: one is retried after the application is restarted, the
    /// other after whatever holds the store lets go.
    /// </remarks>
    public const string ProjectWriteFailed = "project.write_failed";

    /// <summary>A Project is already registered under that identity.</summary>
    /// <remarks>
    /// Never overwritten. Overwriting would repoint an existing Project at a different
    /// directory from a call that believed it was creating a new one — and the configuration
    /// file named after that identity would then belong to a Project nobody registered.
    /// </remarks>
    public const string ProjectAlreadyRegistered = "project.already_registered";

    /// <summary>The operational store has not been initialized, or refused without a reason.</summary>
    /// <remarks>
    /// There is nowhere to read or write. Also the module's fallback, and never its first
    /// choice: when the store reports problems the module passes those on, because the store
    /// knows whether it could not be read or held nothing. This covers the one case that
    /// would otherwise be silent — a refusal carrying no problem at all, which would reach
    /// the caller as a failure with nothing in it to show or log.
    /// </remarks>
    public const string ProjectUnavailable = "project.unavailable";

    /// <summary>A configuration value was given under a blank key.</summary>
    /// <remarks>
    /// `05` requires invalid configuration to be rejected and never partially applied, and
    /// this is the one content rule this application can enforce: `05` names no key a
    /// Project's configuration holds, so a value under a blank name is the only thing that
    /// is wrong whatever the keys turn out to mean. A blank key cannot be found again,
    /// cannot be removed through the same contract, and would silently take the place of the
    /// next blank one written.
    /// </remarks>
    public const string ProjectConfigurationKeyBlank = "project.configuration_key_blank";

    /// <summary>A Project's configuration file exists and could not be read.</summary>
    /// <remarks>
    /// Never answered with an empty configuration. An absent file is genuinely empty — `05`
    /// gives Project Configuration no defaults, so a Project that has never been configured
    /// has nothing — but a file that is there and unreadable holds values the user set, and
    /// treating it as empty would discard them on the next write.
    /// </remarks>
    public const string ProjectConfigurationUnreadable = "project.configuration_unreadable";

    /// <summary>A Project's configuration could not be written.</summary>
    /// <remarks>
    /// The previous file is intact: the write is a replace-by-move, so a failure leaves what
    /// was there. Reported so the user knows their change did not take — a settings screen
    /// that closes on a failed save is a screen that lies.
    /// </remarks>
    public const string ProjectConfigurationWriteFailed = "project.configuration_write_failed";

    /// <summary>
    /// The project's folder did not go to the Recycle Bin, most often because a program uses it. The
    /// Project stays registered, so that removing it can be tried again.
    /// </summary>
    public const string ProjectFilesNotRecycled = "project.files_not_recycled";

    /// <summary>
    /// The Recycle Bin does not take the project's folder and Windows would delete it for good, so it was
    /// left alone, and the Project with it.
    /// </summary>
    public const string ProjectFilesCannotBeRecycled = "project.files_cannot_be_recycled";

    /// <summary>The location is not something this application will delete recursively.</summary>
    /// <remarks>
    /// A drive root, or a path with no parent. `04` permits deleting a Project's files when
    /// the user asks, and a Project registered at the root of a drive would turn that
    /// permission into the deletion of everything on the machine. The refusal sits next to
    /// the deletion, because that is the only code that could get it wrong.
    /// </remarks>
    public const string ProjectLocationRefusedForDeletion = "project.location_refused_for_deletion";

    /// <summary>The same Package was required twice by one Project.</summary>
    /// <remarks>
    /// Refused when the requirements are set, so no Project can carry a definition that
    /// cannot be interpreted. Two entries for one Package are two ranges, and nothing in
    /// `04` says which of them applies — intersecting them, taking the first or taking the
    /// widest are three different answers and the specification chooses none. The same
    /// reasoning refuses a duplicate supplied Package on an Environment
    /// (<see cref="EnvironmentDuplicateSuppliedPackage"/>); one condition, one meaning.
    /// </remarks>
    public const string ProjectDuplicateRequirement = "project.duplicate_requirement";

    /// <summary>A Package the Project requires is not installed at all.</summary>
    /// <remarks>
    /// `04`: the application shall verify required Packages before starting the Project.
    /// This is the half of that verification the user fixes by installing something — kept
    /// apart from <see cref="ProjectRequirementVersionUnavailable"/> because installing
    /// again does not fix the other one, and a report that merged them would send the user
    /// round a loop.
    /// </remarks>
    public const string ProjectRequirementNotInstalled = "project.requirement_not_installed";

    /// <summary>A Package the Project requires is installed, outside the range it asks for.</summary>
    /// <remarks>
    /// The version is the problem, not the Package. What the machine has is named on the
    /// report alongside what was asked for, because a user told only "the version is wrong"
    /// has to go and look up both halves of a comparison this application already made.
    /// </remarks>
    public const string ProjectRequirementVersionUnavailable = "project.requirement_version_unavailable";

    /// <summary>An Environment was asked for and does not meet the Project's requirements.</summary>
    /// <remarks>
    /// Raised by <c>ProjectEnvironmentAssigner</c> (CR-24) over the same
    /// <c>CompatibilityReport</c> the Environment Manager's <c>CanAssignAsync</c> already
    /// computed — this names the refusal at the point a Project asked to be assigned, the way
    /// <see cref="EnvironmentActivationFailed"/> names one at the point activation was asked
    /// for. The detail of <em>which</em> requirement is unmet and why travels alongside on the
    /// report's own <c>Unmet</c> list rather than being repeated in this code's text — one
    /// meaning of "unmet," per <see cref="UnmetReason"/>.
    /// </remarks>
    public const string ProjectEnvironmentIncompatible = "project.environment_incompatible";

    /// <summary>The Project has no Environment assigned, and something asked what it runs on.</summary>
    /// <remarks>
    /// <para>
    /// `04` requires a Project to reference the Environment it runs in, and CR-24 settled the
    /// direction. A Project that has never been assigned one has nothing to start: its services
    /// <em>are</em> its Environment's supplied Packages, so there is no list to resolve rather
    /// than an empty one.
    /// </para>
    /// <para>
    /// Reported instead of answered with no services, because an empty list and "you have not
    /// said what this runs on" would both render as a start that did nothing, and only one of
    /// them has an action the user can take.
    /// </para>
    /// </remarks>
    public const string ProjectEnvironmentUnassigned = "project.environment_unassigned";

    /// <summary>One of the Project's services did not start.</summary>
    /// <remarks>
    /// The detail names the Package, and what the Service Manager reported travels alongside.
    /// Distinct from <see cref="EnvironmentActivationFailed"/> by <em>who asked</em> rather
    /// than by what happened: a Project's start records
    /// <c>ServiceRequester.ForProject</c> against every service it starts, which is the fact
    /// CR-4 needs to stop only what this application started and on whose behalf.
    /// </remarks>
    public const string ProjectServiceStartFailed = "project.service_start_failed";

    /// <summary>One of the Project's services did not stop.</summary>
    /// <remarks>
    /// Reported and left alone, never forced — the same bound
    /// <see cref="EnvironmentDeactivationFailed"/> observes, and for the same reason: a
    /// database server killed to make a stop look tidy is the partly written state Rule 13
    /// exists to prevent.
    /// </remarks>
    public const string ProjectServiceStopFailed = "project.service_stop_failed";

    /// <summary>
    /// The Project was stopped, and services another running Project needs were left alone (CR-48).
    /// The component names those Projects and the detail those services.
    /// </summary>
    public const string ProjectServicesKept = "project.services_kept";

    /// <summary>A command that runs with a Project ended at once, or did not start (CR-78).</summary>
    public const string ProjectProcessFailed = "project.process_failed";

    /// <summary>The Project is being made at this moment, so there is nothing to start (CR-88).</summary>
    public const string ProjectBeingMade = "project.being_made";

    /// <summary>
    /// The Project was never finished: DevServer ended while it was made (CR-88). Also said by the program an
    /// AI tool talks to, which cannot see that DevServer is still making it.
    /// </summary>
    public const string ProjectUnfinished = "project.unfinished";

    /// <summary>
    /// Preparing the Project for this computer was cut short when DevServer ended. Its files are the user's, and it
    /// is prepared again.
    /// </summary>
    public const string ProjectNotPrepared = "project.not_prepared";

    /// <summary>The switch of a Project's own log is written in a way that is better changed by hand.</summary>
    public const string ProjectLogNotTurnedOn = "project.log_not_turned_on";

    /// <summary>The shipped list of reasons why a first page fails is missing or wrong.</summary>
    public const string PageProblemsUnreadable = "page_problems.unreadable";

    /// <summary>The web server of a Project cannot pass on to a program of its own (CR-79).</summary>
    public const string SiteAppNotServed = "site.app_not_served";

    /// <summary>A command without a name, or one that is not one line (CR-78).</summary>
    public const string ProjectProcessInvalid = "project.process_invalid";

    /// <summary>One of the Project's services was not started, because a dependency failed.</summary>
    /// <remarks>
    /// A warning rather than an error: nothing is wrong with this service. The error is the one
    /// on the service that actually failed, and reporting the consequences as errors too would
    /// tell the user four things are broken when one is. The same containment
    /// <see cref="EnvironmentActivationSkipped"/> reports, applied to the same services because
    /// a Project asked for them (CR-46(b)).
    /// </remarks>
    public const string ProjectServiceStartSkipped = "project.service_start_skipped";

    /// <summary>One of the Project's services was stopped again, because a dependency failed.</summary>
    /// <remarks>
    /// It had started, and then something it depends on did not — so it was taken down rather
    /// than left running against a dependency that never came up. Reported when the stop
    /// succeeded; when it did not, <see cref="ProjectServiceStranded"/> says so instead.
    /// </remarks>
    public const string ProjectServiceStopped = "project.service_stopped";

    /// <summary>One of the Project's services would not stop after a dependency failed.</summary>
    /// <remarks>
    /// The counterpart of <see cref="EnvironmentActivationStranded"/> for the Project that asked,
    /// and distinct from <see cref="ProjectServiceStopFailed"/> by what was being attempted: this
    /// is a service the start itself brought up and then could not take down again.
    /// </remarks>
    public const string ProjectServiceStranded = "project.service_stranded";

    /// <summary>A Project was asked to start and something it requires is not installed.</summary>
    /// <remarks>
    /// <para>
    /// `04`: "The application shall verify required Packages before starting the Project." The
    /// verification is <c>VerifyRequirementsAsync</c> and it is published separately — a user
    /// may ask what is missing without starting anything — but a start runs it too, and refuses
    /// on it. Starting the services of a Project whose requirements are unmet would fail at the
    /// point of use, after the user was told it had started.
    /// </para>
    /// <para>
    /// Which requirement, and whether it is missing or at the wrong version, travels on the
    /// report's own <c>Unmet</c> list — one meaning of "unmet" (<see cref="UnmetReason"/>),
    /// rather than a second one restated in this code's text.
    /// </para>
    /// </remarks>
    public const string ProjectRequirementsUnmet = "project.requirements_unmet";

    // ================================================================================
    // Codes whose value is PascalCase rather than `area.snake_case`.
    //
    // The convention above is the one to follow for anything new. These do not follow it
    // and are not to be brought into line with it. A code is written into the Operation
    // History table (the entries IOperationHistory reads back) and rows already on disk
    // carry these exact strings — so renaming OperationHasNoSteps to
    // operation.has_no_steps would leave a history the user can still open describing
    // conditions this build no longer admits to having a name for. Rule 16: an update
    // preserves what exists, and the shape of a key is worth less than the meaning of a
    // record already written.
    //
    // Every one of them was a bare literal at its raise site until it was gathered here,
    // which is both why it never acquired the shape the rest of the file has and why most
    // of them reached the user as the generic fallback instead of as text. Registering
    // them at the value they already had is what brings them inside the reach of the
    // localization test; changing the value would put them outside the reach of the
    // history that already holds them.
    // ================================================================================

    // ---- operation pipeline ---- 14-SOLUTION_ARCHITECTURE.md §21, Rule 13

    /// <summary>The operation is declared, but resolves to no steps for this Package.</summary>
    /// <remarks>
    /// Refused rather than answered with success. An operation that ran nothing and
    /// reported success is indistinguishable, to the caller and to the history, from one
    /// that did the work — and removal legitimately declares no steps of its own, so an
    /// empty step list is a state the pipeline genuinely meets rather than a defect.
    /// </remarks>
    public const string OperationHasNoSteps = "OperationHasNoSteps";

    /// <summary>A protected operation was requested with no installation record to protect.</summary>
    /// <remarks>
    /// Distinct from <see cref="OperationHasNoSteps"/> because what is absent differs:
    /// there is work to do here, and nothing to capture a restore point from. C43 makes
    /// the point a precondition, so this refuses before the environment is touched.
    /// </remarks>
    public const string OperationRecordMissing = "OperationRecordMissing";

    /// <summary>Steps completed, the run then stopped, and no stage named a reason.</summary>
    /// <remarks>
    /// Raised only when the failing stage supplied no problem of its own. The one thing a
    /// partial outcome must never be is silent: without this the user would be shown that
    /// some of an operation happened with nothing at all attached explaining why the rest
    /// did not.
    /// </remarks>
    public const string OperationStoppedPartway = "OperationStoppedPartway";

    // ---- removal ---- CR-14

    /// <summary>A recorded path survived removal: locked, in use, or not permitted.</summary>
    /// <remarks>
    /// Raised once per surviving path and never aborts the sweep — stopping at the first
    /// survivor leaves more behind than carrying on does. The caller therefore reads a
    /// list of these rather than a single failure, and removal is safe to run again.
    /// </remarks>
    public const string RemovalPathNotDeleted = "RemovalPathNotDeleted";

    // ---- discovery ---- docs/history/13-IMPLEMENTATION_PLAN.md §13.1

    /// <summary>The search for existing copies of this Package could not be carried out.</summary>
    /// <remarks>
    /// A warning, and scoped to the one Package: §13.1 rule 4 keeps a failing probe from
    /// ending discovery for everything else. "Nothing found" and "could not look" are
    /// answers the caller must not merge, because only one of them says the machine is
    /// clear of an existing installation.
    /// </remarks>
    public const string DiscoveryProbeFailed = "DiscoveryProbeFailed";

    /// <summary>A copy was found, and its declaration describes no way to read a version.</summary>
    /// <remarks>
    /// Kept apart from <see cref="DiscoveryVersionUnknown"/> because the correction
    /// differs: this is a declaration to complete, that is an installation that would not
    /// answer. Both leave the version unknown, and neither is ever filled in with a guess
    /// — a Project resolved against an unconfirmed version fails inside the developer's
    /// own build rather than here (§13.1 rule 3).
    /// </remarks>
    public const string DiscoveryVersionNotDeclared = "DiscoveryVersionNotDeclared";

    /// <summary>A copy was found and asked for its version, and gave no usable answer.</summary>
    /// <remarks>
    /// Covers both a probe that failed and a probe that returned nothing recognizable,
    /// because the caller's position is the same either way: the installation is real and
    /// what it is cannot be stated.
    /// </remarks>
    public const string DiscoveryVersionUnknown = "DiscoveryVersionUnknown";

    // ---- installed version resolution ---- Rule 12

    /// <summary>Nothing of this Package is installed, so no version can be resolved.</summary>
    /// <remarks>
    /// Kept apart from <see cref="RequestedVersionNotInstalled"/> because the answer
    /// differs: install any version, versus install the one that was asked for.
    /// </remarks>
    public const string PackageNotInstalled = "PackageNotInstalled";

    /// <summary>The Package is installed, but not at the version explicitly requested.</summary>
    /// <remarks>
    /// Reported, never approximated to the nearest installed version. A Project pinned to
    /// one version and silently handed another surfaces as a defect in the developer's
    /// project rather than as a message from this application (Rule 12).
    /// </remarks>
    public const string RequestedVersionNotInstalled = "RequestedVersionNotInstalled";

    // ---- catalog ---- 17-PACKAGE_DECLARATION.md

    /// <summary>The catalog holds no declaration under the identifier asked for.</summary>
    /// <remarks>
    /// Raised by lookup, not by loading. A declaration dropped by any of the load-time
    /// conditions below is simply absent afterwards, so this is what every later caller
    /// meets — which is why it says only that the Package is unavailable. The reason it is
    /// unavailable was reported once, when the catalog was built.
    /// </remarks>
    public const string PackageNotInCatalog = "PackageNotInCatalog";

    /// <summary>Two shipped declarations claim one identifier; the first loaded is kept.</summary>
    /// <remarks>
    /// Reported rather than resolved. Whichever loaded second would otherwise win or lose
    /// by enumeration order, making the contents of the catalog depend on the order the
    /// file system happened to hand the files over, and Rule 12 permits neither outcome to
    /// pass unmentioned.
    /// </remarks>
    public const string DeclarationDuplicateId = "DeclarationDuplicateId";

    // ---- declaration: the document ---- 17-PACKAGE_DECLARATION.md §3.5
    // Raised while the catalog loads, before the user has chosen anything. Each one drops
    // one declaration and leaves the rest of the catalog standing, which is the fact the
    // localized text has to carry: what a JSON reader objected to is Problem.Detail, for
    // the log, because `11` does not let it reach the screen.

    /// <summary>The declaration document holds no content at all.</summary>
    /// <remarks>
    /// Separated from <see cref="DeclarationMalformed"/> because the cause is different in
    /// kind: an empty file is a packaging accident — something that shipped truncated —
    /// while malformed text is an edit that got as far as being wrong.
    /// </remarks>
    public const string DeclarationEmpty = "DeclarationEmpty";

    /// <summary>The document is not well-formed and could not be parsed.</summary>
    /// <remarks>
    /// An expected outcome for a file a human edits, not a defect, so it travels as a
    /// reported condition rather than as an exception (§17.2 class 1).
    /// </remarks>
    public const string DeclarationMalformed = "DeclarationMalformed";

    /// <summary>The document carries no identifier this build can accept.</summary>
    /// <remarks>
    /// Fatal to the whole document rather than to one field, unlike every other condition
    /// in this group. Everything else a declaration says is said about an identity, and
    /// nothing later can report a problem <em>for</em> a Package that cannot be named.
    /// </remarks>
    public const string DeclarationIdInvalid = "DeclarationIdInvalid";

    /// <summary>The document names a Package type outside the closed set.</summary>
    /// <remarks>
    /// Compared case-sensitively and never mapped to the nearest neighbour. A near miss is
    /// a correction the author should make; guessing at it would install a Package under a
    /// contract nobody declared for it.
    /// </remarks>
    public const string DeclarationTypeInvalid = "DeclarationTypeInvalid";

    /// <summary>The document names a placement outside the two `17` §3.1 allows.</summary>
    /// <remarks>
    /// Rejected rather than defaulted to Managed, which is the tempting leniency here. A
    /// misspelled placement that quietly became Managed would leave a tool the author meant
    /// to put on the user's PATH installed as a server component instead — the declaration
    /// reading as one thing and behaving as another, which is worse than a refusal naming
    /// the line to fix.
    /// </remarks>
    public const string DeclarationPlacementInvalid = "DeclarationPlacementInvalid";

    /// <summary>A Shared Package was planned without the directory shared Packages go in.</summary>
    /// <remarks>
    /// Refused rather than falling back to the packages root (CR-30). A shared tool
    /// installed into this application's data would run, would be off the user's PATH, and
    /// would be reported as a successful installation — a developer typing its name into a
    /// shell would get the old copy or none, with nothing anywhere saying why.
    /// </remarks>
    public const string SharedProgramsRootMissing = "install.shared_programs_root_missing";

    /// <summary>The user's search path could not be written.</summary>
    /// <remarks>
    /// Reported rather than thrown, and never fatal to the installation that raised it: the
    /// files are in place and working, and what failed is the convenience of resolving the
    /// tool by name. Telling the user the installation failed would be false, and saying
    /// nothing would leave them typing a name that resolves to nothing.
    /// </remarks>
    public const string UserPathNotWritable = "path.user_not_writable";

    /// <summary>The elevated helper is not beside the application.</summary>
    /// <remarks>
    /// A deployment fault, not a user one: the privileged operations are unavailable and
    /// everything else still works. Reported rather than thrown so the unelevated outcome
    /// stands and the user is told which capability is missing.
    /// </remarks>
    public const string ElevationHelperMissing = "elevation.helper_missing";

    /// <summary>The user dismissed the elevation prompt.</summary>
    /// <remarks>
    /// A warning and never an error. CR-13 revision 2 requires elevation to stay refusable:
    /// declining leaves the package installed and the machine path untouched, which is a
    /// state to describe rather than a failure to report.
    /// </remarks>
    public const string ElevationDeclined = "elevation.declined";

    /// <summary>The machine search path could not be written even with elevation.</summary>
    public const string MachinePathNotWritable = "path.machine_not_writable";

    /// <summary>A required-Package identifier in the document could not be read.</summary>
    /// <remarks>
    /// Reported rather than dropped. An identifier discarded in silence becomes a
    /// requirement nothing ever checks, so the Package installs cleanly and fails at first
    /// use for a reason no record of the installation explains.
    /// </remarks>
    public const string DeclarationDependencyIdInvalid = "DeclarationDependencyIdInvalid";

    /// <summary>An incompatible-Package identifier in the document could not be read.</summary>
    /// <remarks>
    /// The same accident as <see cref="DeclarationDependencyIdInvalid"/> with the opposite
    /// cost: a dropped conflict lets two Packages that must not coexist install side by
    /// side, and neither of them reports anything.
    /// </remarks>
    public const string DeclarationConflictIdInvalid = "DeclarationConflictIdInvalid";

    /// <summary>An operation is present but is not a list of steps.</summary>
    /// <remarks>
    /// Reported per operation, and reading continues through the rest of the document: an
    /// author correcting a declaration should meet the whole list at once rather than one
    /// complaint per attempt.
    /// </remarks>
    public const string DeclarationOperationNotArray = "DeclarationOperationNotArray";

    /// <summary>A step names a kind the parser does not build.</summary>
    /// <remarks>
    /// Distinct from <see cref="StepKindNotResolvable"/>, which is the same disagreement
    /// one stage later: this is a kind the format does not define, that is a defined kind
    /// resolution forgot. The first is corrected in the declaration, the second here.
    /// </remarks>
    public const string DeclarationUnknownStepKind = "DeclarationUnknownStepKind";

    // ---- declaration: the content ---- 17-PACKAGE_DECLARATION.md §3.5
    // Each of these refuses a declaration that parsed. Checked when the catalog loads and
    // not at the point of use, because a declaration that would escape its root or install
    // outside CR-13's boundary has to be refused before the user chooses to install it —
    // not part-way through, once the environment has already been changed.

    /// <summary>The declaration carries no name to show for the Package.</summary>
    /// <remarks>
    /// Refused rather than defaulted to the identifier. An identifier is a key and reads
    /// like one; a shell that fell back to it would be showing the user an internal name
    /// for the whole life of the installation.
    /// </remarks>
    public const string DeclarationNameMissing = "DeclarationNameMissing";

    /// <summary>The declaration does not say which revision of itself it is.</summary>
    /// <remarks>
    /// Without it the installation record cannot tell that the declaration changed after
    /// the install, so removal cannot know it is undoing a layout different from the one
    /// it is reading (§10.4).
    /// </remarks>
    public const string DeclarationRevisionMissing = "DeclarationRevisionMissing";

    /// <summary>The declaration offers no version to install.</summary>
    public const string DeclarationNoVersions = "DeclarationNoVersions";

    /// <summary>The declaration describes no install operation.</summary>
    /// <remarks>
    /// Distinct from <see cref="DeclarationNoVersions"/>: one has nothing to install, the
    /// other no way to install it. Both are caught while the catalog loads rather than at
    /// the moment the user asks for the install that was never going to be possible.
    /// </remarks>
    public const string DeclarationNoInstallOperation = "DeclarationNoInstallOperation";

    /// <summary>The declaration describes an operation this build does not perform.</summary>
    /// <remarks>
    /// Reported rather than ignored. An operation name spelled wrongly produces a Package
    /// whose removal or repair quietly does not exist, and nothing would say so until the
    /// day the user needed it.
    /// </remarks>
    public const string DeclarationUnknownOperation = "DeclarationUnknownOperation";

    /// <summary>A declared operation contains no steps.</summary>
    /// <remarks>
    /// Worse than declaring the operation unsupported, which is why it is refused here
    /// rather than at run time: an empty operation runs, touches nothing, and reports
    /// success.
    /// </remarks>
    public const string DeclarationEmptyOperation = "DeclarationEmptyOperation";

    /// <summary>A declared version carries no version number.</summary>
    public const string DeclarationVersionMissing = "DeclarationVersionMissing";

    /// <summary>A declared version names no location to retrieve it from.</summary>
    public const string DeclarationSourceMissing = "DeclarationSourceMissing";

    /// <summary>An alternative address is not absolute HTTPS, or repeats another address.</summary>
    public const string DeclarationAlternativeInvalid = "DeclarationAlternativeInvalid";

    /// <summary>A declared version names no entry to verify its artifact against.</summary>
    /// <remarks>
    /// Refused when the catalog loads rather than when retrieval reaches it. No reference
    /// means no integrity check, and an artifact retrieved but never verified is precisely
    /// the execution path C45 exists to close.
    /// </remarks>
    public const string DeclarationIntegrityReferenceMissing = "DeclarationIntegrityReferenceMissing";

    /// <summary>Readiness is declared as an open port, and no port is named.</summary>
    /// <remarks>
    /// The check would otherwise have nothing to wait on and would call the service ready
    /// as soon as the process existed — which is the state a service is in for the whole
    /// time it is still failing to start.
    /// </remarks>
    public const string DeclarationReadinessPortMissing = "DeclarationReadinessPortMissing";

    /// <summary>A service declares a start type this format does not have a word for.</summary>
    /// <remarks>
    /// Reported rather than defaulted. The three values are the ones a user-mode service can
    /// actually hold, and silently substituting one for a fourth would register a service
    /// under a policy the declaration did not ask for — which its author would discover at
    /// the next boot of a machine that is not theirs.
    /// </remarks>
    public const string DeclarationServiceStartTypeInvalid = "declaration.service_start_type_invalid";

    /// <summary>A service declares an account that is not one of the three built-in ones.</summary>
    /// <remarks>
    /// A named user account is not a spelling mistake to be corrected: registering under one
    /// requires that user's password, and nothing in this application asks for, holds or
    /// passes one (`11`, Security).
    /// </remarks>
    public const string DeclarationServiceAccountInvalid = "declaration.service_account_invalid";

    /// <summary>A vendor installer is invoked without being aimed at the versioned root.</summary>
    /// <remarks>
    /// An installer not directed at <c>{root}</c> installs wherever it prefers. That
    /// breaks version isolation and puts the result outside the boundary CR-13 confines
    /// this application to — somewhere removal holds no record of and will not clean up.
    /// </remarks>
    public const string DeclarationInstallerTargetMissing = "DeclarationInstallerTargetMissing";

    /// <summary>An archive step asks to strip a negative number of leading segments.</summary>
    public const string DeclarationStripNegative = "DeclarationStripNegative";

    /// <summary>A version probe is declared with no pattern to read its output with.</summary>
    /// <remarks>
    /// The probe would run and its answer could not be interpreted, so discovery would
    /// report <see cref="DiscoveryVersionUnknown"/> on every machine — a failure that
    /// looks like the environment's fault rather than the declaration's.
    /// </remarks>
    public const string DeclarationProbePatternMissing = "DeclarationProbePatternMissing";

    /// <summary>A step or a discovery location leaves out a path it requires.</summary>
    public const string DeclarationPathMissing = "DeclarationPathMissing";

    /// <summary>A declared path is rooted: a drive, a share, or a leading separator.</summary>
    /// <remarks>
    /// Rejected on the text, before any resolution. <c>Path.Combine</c> discards its first
    /// argument when the second is rooted, so an absolute path here escapes the versioned
    /// root without tripping a single containment check later on.
    /// </remarks>
    public const string DeclarationPathNotRelative = "DeclarationPathNotRelative";

    /// <summary>A declared path holds a segment that climbs out of its own root.</summary>
    /// <remarks>
    /// Distinct from <see cref="StepPathOutsideRoot"/>, which is the same escape caught at
    /// the point of use (C37). Both checks stay: this one names the declaration that is
    /// wrong while there is still an author to tell, the other holds when one is missed.
    /// </remarks>
    public const string DeclarationPathEscapesRoot = "DeclarationPathEscapesRoot";

    /// <summary>A value uses a substitution the interpreter does not resolve.</summary>
    /// <remarks>
    /// Refused rather than passed through literally, and refused at load rather than at
    /// render. A declaration free to introduce its own names would be a language, and this
    /// format is deliberately not one.
    /// </remarks>
    public const string DeclarationUnknownPlaceholder = "DeclarationUnknownPlaceholder";

    /// <summary>A declared default names something the user does not supply.</summary>
    /// <remarks>
    /// <para>
    /// A default is a suggestion for a value the developer decides — a port, and whatever
    /// `17` §3.5 rule 3's set grows to hold. The versioned root, the version being
    /// installed and the hosted data directory are supplied by the operation itself, and a
    /// declaration suggesting one of those would be offering to overrule the operation
    /// about what it is doing: an installation writing one version's number into another
    /// version's configuration file, under a value that looks like a preference.
    /// </para>
    /// <para>
    /// Refused at load rather than ignored at render, for the reason every other
    /// declaration rule is: an ignored default is one an author believes is in effect, and
    /// they will look everywhere except at the file that states it.
    /// </para>
    /// <para>
    /// Written in <c>area.snake_case</c> rather than matching the PascalCase codes around
    /// it. Rule 16 leaves the existing values alone because they have been recorded
    /// against; nothing has ever been recorded against this one.
    /// </para>
    /// </remarks>
    public const string DeclarationDefaultNotConfigurable = "declaration.default_not_configurable";

    /// <summary>A declared timeout is zero or negative.</summary>
    /// <remarks>
    /// A non-positive bound is no bound, and §15.3 rule 4 requires every stage to have
    /// one. Taken as written it would hand a hung vendor installer the rest of the
    /// session.
    /// </remarks>
    public const string DeclarationTimeoutNotPositive = "DeclarationTimeoutNotPositive";

    // ---- step resolution ----
    // Raised between a validated declaration and an executable step. Kept apart from the
    // `step.*` codes above, which the executor raises: these say a step could not be
    // built, those say a step that was built did not run.

    /// <summary>A substitution survived resolution with no value to replace it.</summary>
    /// <remarks>
    /// The validator admits only placeholders the interpreter knows, so arriving here
    /// means the name was known and this context carried no value for it. Failing beats
    /// writing the brace text through: a literal <c>{port}</c> in an argument produces a
    /// tool that fails at first start, pointing nowhere near the declaration at fault.
    /// </remarks>
    public const string StepValueUnresolved = "StepValueUnresolved";

    /// <summary>A step needs the retrieved artifact and the context carries none.</summary>
    /// <remarks>
    /// Not a fault in the declaration: the artifact is retrieved by the operation, never
    /// named by the declaration. Arriving here means the workflow ordered retrieval after
    /// the steps that consume it, which would extract nothing and report success.
    /// </remarks>
    public const string StepArtifactMissing = "StepArtifactMissing";

    /// <summary>A parsed step kind has no resolution in this build.</summary>
    /// <remarks>
    /// Unreachable while the set of kinds stays closed, and reported anyway. A kind added
    /// to the format and forgotten here would be dropped in silence — installing a Package
    /// while omitting a step its declaration required, and calling that a success.
    /// </remarks>
    public const string StepKindNotResolvable = "StepKindNotResolvable";

    // ---- operation planning ---- `14` §5.6, §12.5
    //
    // Raised while composing the request an operation takes, before any operation begins.
    // Kept apart from the resolution codes above because the stage differs and so does the
    // remedy: these say the request could not be built at all, so nothing was approved,
    // nothing was retrieved and nothing on the machine was touched.
    //
    // Written in `area.snake_case`, the convention for anything new. Nothing has been
    // recorded under these values yet, so Rule 16's reason for leaving the PascalCase
    // codes alone does not reach them.

    /// <summary>The catalog declares this Package and not the version that was asked for.</summary>
    /// <remarks>
    /// Reported, never resolved to the nearest declared version. A user naming a version
    /// names it deliberately — to match a project, a client, or a bug they are chasing —
    /// and installing a different one under that request would put a tool on the machine
    /// that nobody chose while the application reported success.
    /// </remarks>
    public const string PlanVersionNotDeclared = "plan.version_not_declared";

    /// <summary>
    /// The Package is declared and says nothing about this operation.
    /// </summary>
    /// <remarks>
    /// Distinct from an operation that resolves to no steps
    /// (<see cref="OperationHasNoSteps"/>), because what is absent differs: there the
    /// declaration answered and the answer was empty; here it was never asked a question it
    /// can answer. `17` §3.4 makes an unsupported operation absent rather than empty, and a
    /// planner that supplied an empty list for it would let the pipeline run nothing and
    /// call it a repair.
    /// </remarks>
    public const string PlanOperationNotDeclared = "plan.operation_not_declared";

    /// <summary>
    /// The declaration changed between planning an operation and resolving its steps.
    /// </summary>
    /// <remarks>
    /// The plan the user approved and the steps that would now run come from two different
    /// revisions, so what was described is not what would happen. Refused rather than
    /// re-planned: re-planning silently would run work nobody was shown, and the operation
    /// has changed nothing yet, so refusing costs only the question being asked again
    /// (Rule 12, `14` §10.4).
    /// </remarks>
    public const string PlanDeclarationChanged = "plan.declaration_changed";

    /// <summary>The resolved steps are not the steps the approval described.</summary>
    /// <remarks>
    /// The last check standing between consent and execution. Approval necessarily happens
    /// before resolution — the artifact the steps act on does not exist until after the
    /// user says yes (`14` §12.5) — so the two lists are built at two moments, and this is
    /// what makes their agreement a fact rather than an assumption. It fires before the
    /// first step runs, so a mismatch leaves the environment exactly as it was.
    /// </remarks>
    public const string PlanStepsNotAsApproved = "plan.steps_not_as_approved";

    /// <summary>
    /// A repair needs its artifact and the catalog no longer declares the installed
    /// version.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>CR-28.</b> A repair retrieves the artifact of the version on the installation
    /// record, never the newest declared one. When the catalog has moved on and no longer
    /// declares what is installed, there is no artifact this repair is entitled to — and
    /// the nearest declared version is not a substitute, because extracting it into the
    /// installed root would be an <em>update</em> carried out under the name of a repair,
    /// without the new versioned root, the new record or the description the user actually
    /// approved. `14` §10.4 and CR-14 already say the record decides and not today's
    /// declaration; this is that rule reaching the artifact.
    /// </para>
    /// <para>
    /// Distinct from <see cref="PlanVersionNotDeclared"/>, which answers a version the
    /// <em>user</em> named. Here nobody named one — the record did — and the remedy
    /// differs: restore the declaration, or remove and install a version the catalog still
    /// offers.
    /// </para>
    /// </remarks>
    public const string PlanInstalledVersionNotDeclared = "plan.installed_version_not_declared";

    /// <summary>
    /// The operation substitutes a value nobody supplied and no declaration suggests.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>CR-29(b).</b> A declaration may substitute <c>{port}</c> into the configuration
    /// file its service reads. Nothing told a caller that, so the value arrived empty, the
    /// operation was planned, approved, started — and then refused during step resolution,
    /// with a restore point taken and the user already committed. The user had consented to
    /// an operation that could never have succeeded, which is the one thing consent is
    /// there to rule out (C23, `14` §12.5).
    /// </para>
    /// <para>
    /// So it is refused while planning instead: no approval was asked for, no artifact was
    /// retrieved and nothing on the machine was touched. The remedy is in the user's hands
    /// rather than in a log — <see cref="Abstractions.IPackageOperationPlanner.RequiredValues"/>
    /// names every value the operation needs before a plan is asked for, so a screen can
    /// collect them and never reach this at all.
    /// </para>
    /// <para>
    /// One problem per missing value rather than one for the set. A developer correcting a
    /// declaration or a form should see the whole list, which is the same reason
    /// declaration validation reports every fault it finds; the missing name travels as the
    /// detail so the log names it exactly.
    /// </para>
    /// <para>
    /// Distinct from <see cref="StepValueUnresolved"/>, which is the same condition met at the
    /// point it can no longer be acted on. That code stays, because a caller that never
    /// asks this one must still fail closed rather than substitute a blank.
    /// </para>
    /// </remarks>
    public const string PlanValueNotSupplied = "plan.value_not_supplied";

    /// <summary>
    /// The operation writes to a data directory and the caller named none.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The other half of the same gap, kept as its own code because the remedy is not the
    /// user's. A data directory is a location this application derives (CR-29b:
    /// <see cref="Abstractions.IAppPaths.PackageDataDirectory"/> and the Version Manager's
    /// per-Package root), not a setting a developer states — so a caller meeting this has
    /// failed to pass a path it could have composed, and telling the user to supply a
    /// value would ask them for something they do not own.
    /// </para>
    /// <para>
    /// Refused rather than defaulted to somewhere inside the versioned root. CR-14 rule 2
    /// puts hosted data outside the root precisely so a removal cannot take it, and a
    /// planner that quietly relocated it there would arrange for the user's databases to be
    /// deleted by the next removal, correctly and irreversibly.
    /// </para>
    /// </remarks>
    public const string PlanDataDirectoryNotSupplied = "plan.data_directory_not_supplied";

    // ---- removal, as a caller can establish it ---- CR-14 rule 5, CR-29

    /// <summary>
    /// A removal was planned without establishing what still depends on the Package.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-14 rule 5 makes dependants part of what a removal owes the user: they are named
    /// in the approval, and the same rule says they are <b>never used to block</b>. So this
    /// is a reported condition rather than a refusal — the removal goes ahead, and the user
    /// is told plainly that the list of what it may break could not be drawn, instead of
    /// being shown an approval whose silence reads as "nothing depends on this".
    /// </para>
    /// <para>
    /// <b>Why any caller is in this position today.</b>
    /// <see cref="Abstractions.RemovalPlanRequest.Dependants"/> says the fact is one "the
    /// Version Manager answers", and
    /// <see cref="Modules.VersionManager.IVersionManager"/> has no member that answers it:
    /// it reports what is installed of one Package, never which installed Packages require
    /// another. Nothing else in the solution can either —
    /// <see cref="Modules.PackageManager.IPackageOperations.VerifyDependenciesAsync"/>
    /// verifies requirements a caller already holds, and only the Package Definition layer
    /// may read the declarations those requirements come from (Rule 3). Raised as
    /// <b>CR-29</b> rather than worked around, because inventing the answer above the
    /// Package Definition layer would put declaration knowledge in the one place `14` §7.2
    /// rule 2 forbids it.
    /// </para>
    /// <para>
    /// A warning rather than an error: what is missing is the explanation, not the removal.
    /// Grading it as an error would send a caller that stops on errors into refusing every
    /// removal, which is exactly the blocking CR-14 rule 5 rules out.
    /// </para>
    /// </remarks>
    public const string RemovalDependantsUnknown = "removal.dependants_unknown";

    // -------------------------------------------------------------------------------
    // Diagnostics and repair — `07`, Wave 5.
    //
    // Findings are graded by what the developer loses, not by how alarming they read.
    // An installation with missing files cannot run at all; a port held by something else
    // is an ordinary state of a developer's machine that they resolve by closing a window.
    // -------------------------------------------------------------------------------

    /// <summary>An installed version is recorded, and files it recorded are gone.</summary>
    /// <remarks>
    /// Checked against the installation record rather than against the declaration
    /// (`14` §10.4): the record says what this installation actually created, and a
    /// declaration that has since been revised would otherwise report every older
    /// installation as damaged.
    /// </remarks>
    public const string DiagnosticInstallationFilesMissing = "DiagnosticInstallationFilesMissing";

    /// <summary>An installed version's configuration cannot be read.</summary>
    /// <remarks>
    /// Absent or damaged. Either way the installation will not start and cannot say why,
    /// which is why this is the one finding in Wave 5 that carries a repair that discards
    /// what the developer wrote — and therefore never runs without approval naming that.
    /// </remarks>
    public const string DiagnosticConfigurationUnreadable = "DiagnosticConfigurationUnreadable";

    /// <summary>A configuration file was seeded by a declaration revision that has changed.</summary>
    /// <remarks>
    /// A warning, never an error, and deliberately not repaired. The file is still readable
    /// and the developer's values are still theirs; a "repair" here would overwrite working
    /// settings because a revision string moved.
    /// </remarks>
    public const string DiagnosticConfigurationRevisionChanged = "DiagnosticConfigurationRevisionChanged";

    /// <summary>A port a declared service needs is already held by something else.</summary>
    public const string DiagnosticPortInUse = "DiagnosticPortInUse";

    /// <summary>A rule could not be run to completion.</summary>
    /// <remarks>
    /// Reported as a problem rather than as a finding. A rule that threw has not found a
    /// healthy environment and has not found a fault in one either, and folding it into the
    /// findings would report a defect in this application as a defect in the user's machine.
    /// </remarks>
    public const string DiagnosticRuleFailed = "DiagnosticRuleFailed";

    /// <summary>Projects do not exist in this build, so nothing depends on anything yet.</summary>
    /// <remarks>
    /// An unassessed reason, not a finding. The Project System arrives in Phase 3; until
    /// then this category has no subject, and reporting it clean would tell the developer
    /// their projects are healthy on the strength of there being none.
    /// </remarks>
    public const string DiagnosticProjectSystemUnavailable = "DiagnosticProjectSystemUnavailable";

    /// <summary>
    /// A service this application started (CR-16) is no longer running.
    /// </summary>
    /// <remarks>
    /// Read straight off <c>ServiceReport.TerminatedUnexpectedly</c> — the one fact in that
    /// report the Service Control Manager itself cannot supply, because it knows a service
    /// stopped and does not know anybody expected otherwise. No repair: restarting a service
    /// is not an action this build declares.
    /// </remarks>
    public const string DiagnosticServiceTerminatedUnexpectedly = "DiagnosticServiceTerminatedUnexpectedly";

    /// <summary>
    /// A service is running while a service its Package requires is not (CR-40 consequence 1).
    /// </summary>
    /// <remarks>
    /// A warning, not an error: the developer has started half of what they need, which is
    /// progress rather than damage. Answerable only from the batch status read — the fact
    /// describes two installations at once and neither report can carry it alone.
    /// </remarks>
    public const string DiagnosticServiceRequirementNotRunning = "DiagnosticServiceRequirementNotRunning";

    /// <summary>A diagnostic run completed and could not be recorded.</summary>
    /// <remarks>
    /// Never fatal to the run. The findings are in front of the developer either way, and
    /// losing the history of a run is smaller than losing the run.
    /// </remarks>
    public const string DiagnosticHistoryWriteFailed = "DiagnosticHistoryWriteFailed";

    /// <summary>A repair was requested for a finding this build has no action for.</summary>
    public const string RepairNotSupported = "RepairNotSupported";

    /// <summary>The user did not approve the repair.</summary>
    /// <remarks>
    /// An outcome, not an error (`14` §17.2 class 1). `07` requires the approval; declining
    /// it is the contract working.
    /// </remarks>
    public const string RepairNotApproved = "RepairNotApproved";

    /// <summary>The repair ran and the finding it was meant to clear is still there.</summary>
    /// <remarks>
    /// Reported as unresolved rather than as success (`14` §13.4 rule 3). The distinction is
    /// the entire value of verifying: a repair that reports its own success proves nothing.
    /// </remarks>
    public const string RepairDidNotResolve = "RepairDidNotResolve";

    /// <summary>The repair failed and the captured state was put back.</summary>
    public const string RepairRolledBack = "RepairRolledBack";

    /// <summary>The repair failed and the captured state could not be put back.</summary>
    /// <remarks>
    /// The worst outcome the chain can produce, and the reason it is a distinct code: the
    /// environment is now in a state neither the developer nor this application chose, and
    /// Rule 13 requires that to be said plainly rather than folded into a generic failure.
    /// </remarks>
    public const string RepairRollbackFailed = "RepairRollbackFailed";

    // -------------------------------------------------------------------------------
    // Controllable services — CR-3, CR-4 revision 2, CR-16, CR-34.
    //
    // A service here is a program of the user's own (CR-49). Few of these are errors: most of
    // them describe a state the developer may have chosen, and the ones that are errors describe
    // an act of this application's that did not land.
    // -------------------------------------------------------------------------------

    /// <summary>The generic service host is not beside the application.</summary>
    /// <remarks>
    /// A deployment fault, like <see cref="ElevationHelperMissing"/> and reported the same
    /// way: everything that does not involve a controllable service still works, and the
    /// user is told which capability is absent rather than meeting a registration that
    /// fails for a reason nothing explains. There is exactly one image (CR-34), so this is
    /// one condition rather than one per Package.
    /// </remarks>
    public const string ServiceHostMissing = "service.host_missing";

    /// <summary>The Package exposes nothing that can be started or stopped.</summary>
    /// <remarks>
    /// An answer, not a fault. Most of the shipped catalog is command line tools and
    /// development tools, and a screen that reported a fault for each of them would be
    /// reporting that a compiler is not a server.
    /// </remarks>
    public const string ServiceNotDeclared = "service.not_declared";

    /// <summary>Nothing is registered under the name this installation would use.</summary>
    /// <remarks>
    /// Reached by a control asked for a service whose registration was declined, never
    /// attempted, or removed by hand in the Services applet. Distinct from a failed start
    /// because the answer is different: there is nothing to start, and there is something
    /// to register.
    /// </remarks>
    public const string ServiceNotRegistered = "service.not_registered";

    /// <summary>The service was not started, because a repair or a settings save has its files.</summary>
    public const string ServiceBeingRepaired = "service.being_repaired";

    /// <summary>A registration failed part-way and what it created was taken back.</summary>
    /// <remarks>
    /// Rule 13 and CR-3(b). An installation that extracts, registers and stops half-way
    /// through registration must not leave a service the user did not get and cannot see —
    /// so the entry is removed inside the operation, and this says so. It is a warning
    /// rather than an error: the files are installed and working, and what the user does not
    /// have is a service they can control.
    /// </remarks>
    public const string ServiceRegistrationRolledBack = "service.registration_rolled_back";

    /// <summary>The service entry could not be taken off the machine.</summary>
    /// <remarks>
    /// The defect CR-3(a) names, reported at the moment it happens rather than found later:
    /// a broken entry that survives its files points the Service Control Manager at a
    /// directory that no longer exists, and Windows retries it at every boot. Never fatal to
    /// the removal — the files are gone, which is what the user asked for — and always said,
    /// because a leftover nobody was told about is a leftover nobody removes.
    /// </remarks>
    public const string ServiceDeregistrationFailed = "service.deregistration_failed";

    /// <summary>The Service Control Manager refused or failed the start.</summary>
    public const string ServiceStartFailed = "service.start_failed";

    /// <summary>The Service Control Manager refused or failed the stop.</summary>
    /// <remarks>
    /// Reported rather than escalated to terminating the process. An abruptly killed database
    /// server is precisely the partially written state Rule 13 exists to prevent (`14` §15.4).
    /// </remarks>
    public const string ServiceStopFailed = "service.stop_failed";

    /// <summary>The service started and did not become ready within its declared bound.</summary>
    /// <remarks>
    /// Distinct from a failed start, and the distinction is the whole reason a declaration
    /// carries a readiness check: the process is running and the tool inside it is not
    /// serving. Reporting this as running is what has a Project start against a database
    /// that has not finished opening its files.
    /// </remarks>
    public const string ServiceNotReady = "service.not_ready";

    /// <summary>Another program already listens where this service has to.</summary>
    /// <remarks>
    /// Refused before the start. The readiness check would otherwise find the other program
    /// answering and report this service as serving.
    /// </remarks>
    public const string ServicePortInUse = "service.port_in_use";

    // ---- sites (CR-53) ----

    /// <summary>The sites could not be written, so the web server was not started with old ones.</summary>
    public const string SitesNotWritten = "sites.not_written";

    /// <summary>The web server's settings predate sites. A repair writes them again.</summary>
    public const string SitesNotIncluded = "sites.not_included";

    /// <summary>One Project's folder is missing, or cannot be written into the settings.</summary>
    public const string SiteFolderUnusable = "site.folder_unusable";

    /// <summary>The runtime a Project's Environment supplies is not installed, or its port is unknown.</summary>
    public const string SiteRuntimeUnknown = "site.runtime_unknown";

    /// <summary>Sites are served without HTTPS, because another program holds its port (CR-55).</summary>
    public const string SitesSecurePortInUse = "sites.secure_port_in_use";

    /// <summary>The local certificate authority could not be created, removed or used (CR-55).</summary>
    public const string LocalHttpsFailed = "local_https.failed";

    /// <summary>A declaration's <c>sites</c> section is incomplete or leaves the installation.</summary>
    public const string DeclarationSitesInvalid = "declaration.sites_invalid";

    /// <summary>
    /// A declaration says where newer versions are found in a way that could not be followed safely.
    /// </summary>
    public const string DeclarationUpdatesInvalid = "declaration.updates_invalid";

    /// <summary>A declaration says how its page is opened in a way that could not be followed.</summary>
    public const string DeclarationToolInvalid = "declaration.tool_invalid";

    /// <summary>A declaration describes its modules in a way that could not be written or read safely.</summary>
    public const string DeclarationModulesInvalid = "declaration.modules_invalid";

    /// <summary>A declaration describes its databases in a way that could not be followed safely.</summary>
    public const string DeclarationDatabasesInvalid = "declaration.databases_invalid";

    /// <summary>The folder for a new Project already has something in it.</summary>
    public const string ProjectFolderTaken = "project.folder_taken";

    /// <summary>The folder for a new Project could not be made.</summary>
    public const string ProjectFolderNotCreated = "project.folder_not_created";

    /// <summary>A program that was making a new Project failed. The detail is the end of what it said.</summary>
    public const string ProjectWorkFailed = "project.work_failed";

    /// <summary>The files of a new Project could not be downloaded, or arrived damaged.</summary>
    public const string ProjectDownloadFailed = "project.download_failed";

    /// <summary>The Project's own settings file could not be written.</summary>
    public const string ProjectSettingsNotWritten = "project.settings_not_written";

    /// <summary>The database's name cannot be passed to the server's programs unchanged.</summary>
    public const string DatabaseNameUnusable = "database.name_unusable";

    /// <summary>A program that came with the database server is not there or will not start.</summary>
    public const string DatabaseProgramMissing = "database.program_missing";

    /// <summary>The database server refused, or its program failed. The detail is what it said.</summary>
    public const string DatabaseCommandFailed = "database.command_failed";

    /// <summary>The file could not be written. Nothing was saved.</summary>
    public const string DatabaseFileUnwritable = "database.file_unwritable";

    /// <summary>The file could not be read, or is damaged.</summary>
    public const string DatabaseFileUnreadable = "database.file_unreadable";

    /// <summary>A restore failed, and the database is what it was before.</summary>
    public const string DatabaseRestoreUndone = "database.restore_undone";

    /// <summary>A restore failed, and what was there could not be put back. The detail is the backup that holds it.</summary>
    public const string DatabaseRestoreIncomplete = "database.restore_incomplete";

    public const string DatabaseBackupNotDeleted = "database.backup_not_deleted";

    /// <summary>Nothing answers at the address of a server the user added. The component is the address.</summary>
    public const string DatabaseServerUnreachable = "database.server_unreachable";

    /// <summary>The server ended the connection without a word. One that wants an encrypted connection does that.</summary>
    public const string DatabaseServerHungUp = "database.server_hung_up";

    /// <summary>The folder a server on another computer writes its backups to cannot be opened from this one. The component is the folder.</summary>
    public const string DatabaseFolderMissing = "database.folder_missing";

    /// <summary>The programs that work with this kind of server are not installed.</summary>
    public const string DatabaseProgramsNotInstalled = "database.programs_not_installed";

    /// <summary>The account may not make databases, so one that is replaced could be lost. Nothing was changed.</summary>
    public const string DatabaseMayNotCreate = "database.may_not_create";

    /// <summary>The saved connections could not be read, or not be written.</summary>
    public const string DatabaseConnectionsUnwritable = "database.connections_unwritable";

    /// <summary>The server refused the character set or sort order the database had, or what was kept of them cannot be used, so it has the server's own. The detail names them.</summary>
    public const string DatabaseOptionsNotKept = "database.options_not_kept";

    /// <summary>A database of this name is there already.</summary>
    public const string DatabaseNameTaken = "database.name_taken";

    /// <summary>The database is not on the server any more.</summary>
    public const string DatabaseGone = "database.gone";

    /// <summary>The Package of this server does not say how a file from elsewhere is read.</summary>
    public const string DatabaseImportUnsupported = "database.import_unsupported";

    /// <summary>The file is in the server's own format, and not text.</summary>
    public const string DatabaseFileOtherFormat = "database.file_other_format";

    /// <summary>The file holds something else than text.</summary>
    public const string DatabaseFileNotText = "database.file_not_text";

    /// <summary>There is no statement in the file.</summary>
    public const string DatabaseFileEmpty = "database.file_empty";

    /// <summary>The file ends in the middle of a text or a comment. It was not copied or downloaded to its end.</summary>
    public const string DatabaseFileCutShort = "database.file_cut_short";

    /// <summary>A zip holds no file to import, or more than one.</summary>
    public const string DatabaseZipNotOne = "database.zip_not_one";

    /// <summary>The file holds a command for the program that reads it, such as one that starts another program. The detail is the command.</summary>
    public const string DatabaseFileCommands = "database.file_commands";

    /// <summary>
    /// The file holds a statement that reaches out of its database, or that nobody can judge before it is carried out. The detail
    /// is how it begins.
    /// </summary>
    public const string DatabaseFileBeyond = "database.file_beyond";

    /// <summary>What the file says about accounts, their rights and the server was left out. Told with a success.</summary>
    public const string DatabaseFileAccounts = "database.file_accounts";

    /// <summary>Another database is called the same but for its capital letters, which the detail names.</summary>
    public const string DatabaseNameTwin = "database.name_twin";

    /// <summary>The file holds more than one database. The component names them.</summary>
    public const string DatabaseFileSeveral = "database.file_several";

    /// <summary>The file writes into the database it names, whatever was chosen. The component names it.</summary>
    public const string DatabaseFileTied = "database.file_tied";

    /// <summary>The file was made from another database, which the component names. What was in it is in the one the user chose.</summary>
    public const string DatabaseFileFromAnother = "database.file_from_another";

    /// <summary>An import into a new database failed, and the database is gone again. The detail is what the server said.</summary>
    public const string DatabaseImportUndone = "database.import_undone";

    /// <summary>An import into a database that was there failed, and it is what it was before. The detail is what the server said.</summary>
    public const string DatabaseImportPutBack = "database.import_put_back";

    /// <summary>An import into a new database failed, and what was made of it could not be taken away.</summary>
    public const string DatabaseImportLeft = "database.import_left";

    /// <summary>An import failed, and what was there could not be put back. The detail is the backup that holds it.</summary>
    public const string DatabaseImportIncomplete = "database.import_incomplete";

    /// <summary>A database was not deleted, because it could not be saved first.</summary>
    public const string DatabaseNotDeleted = "database.not_deleted";

    /// <summary>A Project is removed, and its database is still there.</summary>
    public const string ProjectDatabaseKept = "project.database_kept";

    /// <summary>The other tool's database server is running, so its files cannot be copied as one.</summary>
    public const string ImportToolRunning = "import.tool_running";

    /// <summary>There is no room for a copy of the other tool's databases.</summary>
    public const string ImportNoSpace = "import.no_space";

    /// <summary>The other tool's databases could not be opened. The detail is what its server said.</summary>
    public const string ImportNotReadable = "import.not_readable";

    /// <summary>A site could not be copied completely.</summary>
    public const string ImportCopyFailed = "import.copy_failed";

    /// <summary>No version of the Package that would do can be had here. The component names it.</summary>
    public const string VersionNotObtainable = "package.version_not_obtainable";

    /// <summary>The Project has no file that describes its environment.</summary>
    public const string BlueprintMissing = "blueprint.missing";

    /// <summary>The file that describes the environment says something that cannot be used.</summary>
    public const string BlueprintUnreadable = "blueprint.unreadable";

    /// <summary>The file was written by a later version of this application.</summary>
    public const string BlueprintTooNew = "blueprint.too_new";

    public const string BlueprintNotWritten = "blueprint.not_written";

    /// <summary>The Windows hosts file could not be changed, although the user agreed.</summary>
    public const string HostNamesNotWritable = "host_names.not_writable";

    /// <summary>A declaration names a log outside the installation and its data.</summary>
    public const string DeclarationLogInvalid = "declaration.log_invalid";

    /// <summary>A declaration names a file for dump() that is not inside its installation (CR-72).</summary>
    public const string DeclarationDumpsInvalid = "declaration.dumps_invalid";

    /// <summary>A declaration describes one of its values with a kind there is none of, or a place it cannot have.</summary>
    public const string DeclarationValueInvalid = "declaration.value_invalid";

    /// <summary>What pages show with dump() cannot be caught, because no port could be opened (CR-72).</summary>
    public const string DumpsNotListening = "dumps.not_listening";

    /// <summary>A declaration describes its tunnel incompletely (CR-73).</summary>
    public const string DeclarationTunnelInvalid = "declaration.tunnel_invalid";

    /// <summary>The program that shares a site gave no public address, or lost it at once (CR-73).</summary>
    public const string ShareNotOpened = "share.not_opened";

    /// <summary>A Project without a web server has no site to share (CR-73).</summary>
    public const string ShareNoSite = "share.no_site";

    /// <summary>
    /// The web server does not serve the site under its public name, or would show that name its own first
    /// page. Nothing stays open then (CR-73).
    /// </summary>
    public const string ShareNotServed = "share.not_served";

    /// <summary>No installed web server can serve this page.</summary>
    public const string WebToolServerMissing = "web_tool.server_missing";

    /// <summary>No installed runtime is one this page supports.</summary>
    public const string WebToolRuntimeMissing = "web_tool.runtime_missing";

    /// <summary>No installed database is one this page can manage.</summary>
    public const string WebToolDatabaseMissing = "web_tool.database_missing";

    /// <summary>The web server was installed before it could serve pages. The component is its name.</summary>
    public const string WebToolServerOutdated = "web_tool.server_outdated";

    /// <summary>A service this application started is no longer running, and nothing stopped it.</summary>
    /// <remarks>
    /// CR-34 consequence 4. The host is watched, not trusted to be alive: a screen saying
    /// "running" over a service that died silently is worse than one that never started,
    /// because the developer spends their time on the tool that is behaving correctly.
    /// Detected by comparing what this application asked for against what the machine says,
    /// which is why it can only be reported for a start this session recorded.
    /// </remarks>
    public const string ServiceTerminatedUnexpectedly = "service.terminated_unexpectedly";

    /// <summary>The service is registered and Windows is set to refuse starting it.</summary>
    /// <remarks>
    /// A statement about a choice, not a fault. Someone disabled it in the Services applet,
    /// and the start type belongs to the user (CR-4 revision 2) — so this application says
    /// what it found and does not change it back.
    /// </remarks>
    public const string ServiceDisabled = "service.disabled";

    /// <summary>The Service Control Manager could not be questioned about the service.</summary>
    /// <remarks>
    /// Reported as its own condition rather than answered with "not registered". A query that
    /// failed has not established that nothing is there, and treating it as absence is how a
    /// second registration comes to be attempted over an entry that already exists.
    /// </remarks>
    public const string ServiceStateUnreadable = "service.state_unreadable";

    /// <summary>
    /// This service is running, and a service it requires is not.
    /// </summary>
    /// <remarks>
    /// <para>
    /// CR-40 consequence 1, and the reason it is a code rather than a sentence somewhere:
    /// two services now have to be started, not one, and the screen has to make that
    /// legible. A Package whose declaration requires another one is running while the other
    /// one's service is registered and stopped — so the first will answer requests it cannot
    /// complete, and the answer the user meets comes from the tool rather than from this
    /// application. A row that said only "Running" would be true about the process and
    /// wrong about the machine.
    /// </para>
    /// <para>
    /// A warning, not an error. Nothing failed and nothing needs repairing: what is missing
    /// is a start the user has not asked for yet (CR-16), and the correction is one button
    /// away on the same screen.
    /// </para>
    /// <para>
    /// Only answerable when several installed versions are observed together — the
    /// relationship is between two Packages, so a report about one of them in isolation
    /// cannot carry it. See <see cref="Modules.ServiceManager.IServiceOperations"/>.
    /// </para>
    /// </remarks>
    public const string ServiceRequirementNotRunning = "service.requirement_not_running";

    /// <summary>The newest release could not be looked up. Ordinary when offline.</summary>
    public const string ApplicationUpdateCheckFailed = "application.update_check_failed";

    /// <summary>The part of the runtime that speaks to the chosen database server is made for a newer release of the same line.</summary>
    public const string ProjectRuntimeTooOld = "project.runtime_too_old";

    /// <summary>The runtime of a Project has no part that speaks to the chosen database server, and none can be fetched for it.</summary>
    public const string ProjectRuntimeModuleMissing = "project.runtime_module_missing";

    /// <summary>The disk has no room for a copy of the damaged files.</summary>
    public const string DatabaseRescueNoRoom = "database.rescue_no_room";

    /// <summary>Nothing could be read out of the damaged files. They are as they were.</summary>
    public const string DatabaseRescueNothing = "database.rescue_nothing";

    /// <summary>What was read could not be put into new files. The damaged ones are where they were.</summary>
    public const string DatabaseRescueUndone = "database.rescue_undone";

    /// <summary>Another version that uses the same files is running.</summary>
    public const string DatabaseRescueInUse = "database.rescue_in_use";

    /// <summary>A file that is not of the kind the server saves a database to.</summary>
    public const string DatabaseFileOtherKind = "database.file_other_kind";

    /// <summary>Windows did not start a service that it runs itself.</summary>
    public const string WindowsServiceNotStarted = "service.windows_not_started";

    /// <summary>Windows did not stop a service that it runs itself.</summary>
    public const string WindowsServiceNotStopped = "service.windows_not_stopped";

    /// <summary>The user said no when Windows asked whether a service may be started or stopped.</summary>
    public const string WindowsServiceDeclined = "service.windows_declined";

    /// <summary>Windows did not take the change to the programs it starts at sign-in.</summary>
    public const string StartWithWindowsUnwritable = "application.start_with_windows_unwritable";

    /// <summary>The release has no signed installer this copy could use.</summary>
    public const string ApplicationUpdateNotInstallable = "application.update_not_installable";

    /// <summary>The installer is not signed with this application's publisher key, and was deleted.</summary>
    public const string ApplicationUpdateNotTrusted = "application.update_not_trusted";

    /// <summary>The update could not be downloaded or started. Nothing was changed.</summary>
    public const string ApplicationUpdateFailed = "application.update_failed";
}
