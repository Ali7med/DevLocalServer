using System.Globalization;
using System.IO.Compression;
using System.IO.Enumeration;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Packages.Steps;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Packages;

/// <summary>
/// Carries out one resolved step against the real machine.
/// </summary>
/// <remarks>
/// <para>
/// This reports; it does not decide (`14` §5.7). Nothing here retries a failed step,
/// substitutes an alternative for one, or downgrades a failure to a warning, because each
/// of those is a judgement about the operation as a whole and this class can only see one
/// step of it. A retry decided here would repeat an installer the workflow had already
/// decided to roll back.
/// </para>
/// <para>
/// Every failure travels as an <c>OperationResult</c> rather than an exception. A locked
/// file, a hostile archive and an installer that exits non-zero are all expected outcomes
/// of touching a real machine, and the pipeline needs them as data to report how far it
/// got (§17.2 class 2, Rule 13). Exceptions here would mean defects, and there are none
/// this class can foresee.
/// </para>
/// <para>
/// The seven kinds are the closed set of `17` §3.5. An unrecognized kind is a reported
/// failure and never a silent success: a step this build does not implement is one the
/// declaration said the Package needs, and skipping it would produce an installation
/// missing a piece while the user is told it completed.
/// </para>
/// </remarks>
internal sealed class StepExecutor : IStepExecutor
{
    /// <summary>Readiness observed by the process merely continuing to run.</summary>
    private const string ProcessAliveReadiness = "processAlive";

    /// <summary>Readiness observed by something accepting connections on a port.</summary>
    private const string PortReadiness = "port";

    /// <summary>How long readiness may take when the step does not say.</summary>
    private static readonly TimeSpan DefaultReadinessTimeout = TimeSpan.FromSeconds(30);

    private readonly IDeclarationSource _declarations;
    private readonly ILogger<StepExecutor> _log;
    private readonly List<ServiceDefinition> _defined = [];
    private readonly object _definedGate = new();

    /// <summary>
    /// Creates an executor.
    /// </summary>
    /// <param name="declarations">
    /// Reads the shipped templates a <c>renderTemplate</c> step names. The step carries a
    /// template <em>name</em> and not its text, so that the containment check on that name
    /// stays with the component that owns the content directory rather than being repeated
    /// — differently — here.
    /// </param>
    /// <param name="log">Where captured process output and refusals are recorded.</param>
    public StepExecutor(IDeclarationSource declarations, ILogger<StepExecutor> log)
    {
        _declarations = declarations;
        _log = log;
    }

    /// <summary>
    /// The service definitions recorded so far, in declaration order.
    /// </summary>
    /// <remarks>
    /// Held here only until Phase 3 gives them an owner (`14` §6.13). Exposed so that the
    /// property that matters — a <c>defineService</c> step records and starts nothing — is
    /// something a test can assert rather than something a reviewer has to believe.
    /// </remarks>
    internal IReadOnlyList<ServiceDefinition> DefinedServices
    {
        get
        {
            lock (_definedGate)
            {
                return [.. _defined];
            }
        }
    }

    /// <inheritdoc />
    public async Task<OperationResult> ExecuteAsync(
        ResolvedStep step,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(step);

        if (cancellationToken.IsCancellationRequested)
        {
            return OperationResult.Cancelled();
        }

        _log.LogInformation("Executing step {Step} of kind {Kind}", step.Label, step.Kind);

        try
        {
            if (Names(step, StepKinds.ExtractArchive))
            {
                return ExtractArchive(step, cancellationToken);
            }

            if (Names(step, StepKinds.PlaceArtifact))
            {
                return PlaceArtifact(step);
            }

            if (Names(step, StepKinds.RunInstaller))
            {
                return await RunInstallerAsync(step, cancellationToken).ConfigureAwait(false);
            }

            if (Names(step, StepKinds.EnsureDirectory))
            {
                return EnsureDirectory(step);
            }

            if (Names(step, StepKinds.RenderTemplate))
            {
                return await RenderTemplateAsync(step, cancellationToken).ConfigureAwait(false);
            }

            if (Names(step, StepKinds.Invoke))
            {
                return await InvokeAsync(step, cancellationToken).ConfigureAwait(false);
            }

            if (Names(step, StepKinds.DefineService))
            {
                return DefineService(step);
            }

            _log.LogError("Step {Step} names kind {Kind}, which this build does not implement", step.Label, step.Kind);

            return OperationResult.Failure(
                Problem.Error(ProblemCodes.StepUnknownKind, step.Label, step.Kind));
        }
        catch (OperationCanceledException)
        {
            // Cancellation is an outcome the user asked for, not a failure to report as
            // one. Whatever the step wrote before it stopped is the restore point's
            // problem, and deciding that is the workflow's job (§5.7).
            _log.LogInformation("Step {Step} was cancelled", step.Label);
            return OperationResult.Cancelled();
        }
    }

    /// <summary>Expands the retrieved archive into the step's root.</summary>
    /// <param name="step">The resolved step.</param>
    /// <param name="cancellationToken">Stops between entries.</param>
    /// <returns>Success, or the first refusal.</returns>
    private OperationResult ExtractArchive(ResolvedStep step, CancellationToken cancellationToken)
    {
        if (!TryParameter(step, StepParameters.Root, out var root))
        {
            return Missing(step, StepParameters.Root);
        }

        if (!TryParameter(step, StepParameters.Archive, out var archive))
        {
            return Missing(step, StepParameters.Archive);
        }

        if (TryStrip(step, out var strip) is { } invalid)
        {
            return invalid;
        }

        var skip = step.Parameters.GetValueOrDefault(StepParameters.Skip, string.Empty)
            .Split('|', StringSplitOptions.RemoveEmptyEntries);

        var problem = ArchiveExtractor.Extract(archive, root, strip, step.Label, _log, cancellationToken, out var hasWritten, skip);

        return problem is null ? OperationResult.Success()
            : hasWritten ? HalfDone(step, problem)
            : OperationResult.Failure(problem);
    }

    /// <summary>Copies the retrieved artifact into the step's root under its declared name.</summary>
    /// <remarks>
    /// <para>
    /// <b>It copies and never executes.</b> That is the whole of the kind, and it is what
    /// makes it the safe way to express a tool distributed as one already-runnable file:
    /// the artifact was verified against the shipped integrity index before this step ran
    /// (§12.5, C45), and what this leaves behind is a file inside the versioned root that
    /// nothing has launched.
    /// </para>
    /// <para>
    /// The destination is containment-checked against the root even though the validator
    /// already refused an absolute or escaping target. The validator sees the
    /// declaration's text; this sees the resolved path, and only one of them is where the
    /// bytes will actually land.
    /// </para>
    /// <para>
    /// Overwriting is deliberate. <c>update</c> and <c>repair</c> both run this step, and
    /// repair exists precisely for an installation whose file is damaged or missing — a
    /// copy that refused an existing destination would fail on exactly the installations
    /// that need repairing.
    /// </para>
    /// </remarks>
    /// <param name="step">The resolved step.</param>
    /// <returns>Success, or what went wrong.</returns>
    private OperationResult PlaceArtifact(ResolvedStep step)
    {
        if (!TryParameter(step, StepParameters.Root, out var root))
        {
            return Missing(step, StepParameters.Root);
        }

        if (!TryParameter(step, StepParameters.Artifact, out var artifact))
        {
            return Missing(step, StepParameters.Artifact);
        }

        if (!TryParameter(step, StepParameters.Target, out var target))
        {
            return Missing(step, StepParameters.Target);
        }

        if (!PathContainment.TryResolveWithin(root, target, out var destination))
        {
            return OutsideRoot(step, StepParameters.Target, target, root);
        }

        var isReplacing = File.Exists(destination);

        if (!File.Exists(artifact))
        {
            _log.LogError("Step {Step} names artifact {Artifact}, which is not on disk", step.Label, artifact);

            return OperationResult.Failure(
                Problem.Error(ProblemCodes.StepArtifactMissing, step.Label, artifact));
        }

        try
        {
            // The root itself may not exist yet: this is often the first step of an
            // install, and there is no archive to create the directory as a side effect.
            Directory.CreateDirectory(Path.GetDirectoryName(destination) ?? root);

            if (TryParameter(step, StepParameters.Entry, out var entry))
            {
                using var archive = ZipFile.OpenRead(artifact);

                // By name alone, so nothing in the archive decides where it goes. Two that match
                // would be a guess about which one was meant.
                if (archive.Entries.Where(file => FileSystemName.MatchesSimpleExpression(entry, file.Name)).ToArray() is not [{ } wanted])
                {
                    _log.LogError("Step {Step} does not find exactly one {Entry} in {Artifact}", step.Label, entry, artifact);

                    return OperationResult.Failure(
                        Problem.Error(ProblemCodes.StepArchiveUnreadable, step.Label, $"{artifact}: {entry}"));
                }

                wanted.ExtractToFile(destination, overwrite: true);
            }
            else
            {
                File.Copy(artifact, destination, overwrite: true);
            }

            if (LibraryImports.Missing(destination, root) is { } missing)
            {
                _log.LogError("Step {Step} placed {Destination}, which needs a newer {Missing}", step.Label, destination, missing);
                File.Delete(destination);

                var problem = Problem.Error(ProblemCodes.StepLibraryNeedsNewer, Path.GetFileNameWithoutExtension(destination), missing);
                return isReplacing ? HalfDone(step, problem) : OperationResult.Failure(problem);
            }

            _log.LogInformation("Step {Step} placed the artifact at {Destination}", step.Label, destination);

            return OperationResult.Success();
        }
        catch (InvalidDataException ex)
        {
            _log.LogError(ex, "Step {Step} could not read {Artifact}", step.Label, artifact);

            return OperationResult.Failure(
                Problem.Error(ProblemCodes.StepArchiveUnreadable, step.Label, $"{artifact}: {ex.GetType().Name}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "Step {Step} could not place the artifact at {Destination}", step.Label, destination);

            var problem = Problem.Error(
                ProblemCodes.StepArtifactPlaceFailed,
                step.Label,
                $"{destination}: {ex.GetType().Name}");

            return isReplacing && !ArchiveExtractor.WasNotOpened(ex) ? HalfDone(step, problem) : OperationResult.Failure(problem);
        }
    }

    /// <summary>Runs the retrieved artifact as a silent installer.</summary>
    /// <remarks>
    /// The installer is not containment-checked against the root, and that is deliberate:
    /// the artifact lives in the download area by construction, so a containment test
    /// against the install root would refuse every installer there is. What protects this
    /// path is the integrity verification that ran before the step (§12.5, C45) — the
    /// artifact is trusted because it was checked, not because of where it sits.
    /// </remarks>
    /// <param name="step">The resolved step.</param>
    /// <param name="cancellationToken">Stops the installer.</param>
    /// <returns>Success, or what went wrong.</returns>
    private async Task<OperationResult> RunInstallerAsync(ResolvedStep step, CancellationToken cancellationToken)
    {
        if (!TryParameter(step, StepParameters.Installer, out var installer))
        {
            return Missing(step, StepParameters.Installer);
        }

        if (!File.Exists(installer))
        {
            _log.LogError("Step {Step} names installer {Installer}, which is not on disk", step.Label, installer);

            return OperationResult.Failure(
                Problem.Error(ProblemCodes.StepExecutableMissing, step.Label, installer));
        }

        return await RunAsync(step, installer, Path.GetDirectoryName(installer), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Creates the step's directory, inside the boundary it was given.</summary>
    /// <remarks>
    /// Idempotent, because <c>install</c>, <c>update</c> and <c>repair</c> all run it and
    /// a step that failed on an existing directory would make repair impossible on exactly
    /// the installations that need repairing.
    /// </remarks>
    /// <param name="step">The resolved step.</param>
    /// <returns>Success, or what went wrong.</returns>
    private OperationResult EnsureDirectory(ResolvedStep step)
    {
        if (!TryParameter(step, StepParameters.Root, out var root))
        {
            return Missing(step, StepParameters.Root);
        }

        if (!TryParameter(step, StepParameters.Path, out var path))
        {
            return Missing(step, StepParameters.Path);
        }

        if (!PathContainment.TryResolveWithin(root, path, out var directory))
        {
            return OutsideRoot(step, StepParameters.Path, path, root);
        }

        try
        {
            Directory.CreateDirectory(directory);
            _log.LogInformation("Step {Step} ensured {Directory}", step.Label, directory);
            return OperationResult.Success();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "Step {Step} could not create {Directory}", step.Label, directory);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.StepDirectoryCreateFailed,
                step.Label,
                $"{directory}: {ex.GetType().Name}"));
        }
    }

    /// <summary>Writes a configuration file from a shipped template.</summary>
    /// <param name="step">The resolved step.</param>
    /// <param name="cancellationToken">Stops before the file is moved into place.</param>
    /// <returns>Success, or what went wrong.</returns>
    private async Task<OperationResult> RenderTemplateAsync(ResolvedStep step, CancellationToken cancellationToken)
    {
        if (!TryParameter(step, StepParameters.Root, out var root))
        {
            return Missing(step, StepParameters.Root);
        }

        if (!TryParameter(step, StepParameters.Template, out var template))
        {
            return Missing(step, StepParameters.Template);
        }

        if (!TryParameter(step, StepParameters.Target, out var target))
        {
            return Missing(step, StepParameters.Target);
        }

        if (!PathContainment.TryResolveWithin(root, target, out var destination))
        {
            return OutsideRoot(step, StepParameters.Target, target, root);
        }

        var content = await _declarations.ReadTemplateAsync(template, cancellationToken).ConfigureAwait(false);

        if (content is null)
        {
            // Absent, unreadable, or a name that tried to leave the content directory —
            // the source refuses all three the same way. Rendering an empty file instead
            // would write a valid-looking configuration with none of the settings the tool
            // needs, and the tool would start and behave wrongly rather than fail loudly.
            _log.LogError("Step {Step} names template {Template}, which could not be read", step.Label, template);

            return OperationResult.Failure(
                Problem.Error(ProblemCodes.StepTemplateMissing, step.Label, template));
        }

        string? existing = null;
        byte[]? userSection = null;

        try
        {
            if (UserSection.IsOffered(content) && SettingsToKeep(step, root, destination) is { } kept)
            {
                existing = kept;
                userSection = UserSection.Read(kept);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return UnreadableSettings(step, destination, ex);
        }

        var values = DeclaredValues(step);

        // Read before rendering, because a module the user turned on below the line gets no second one.
        if (TryParameter(step, StepParameters.ModulesPrefix + "lines", out var lines))
        {
            values[lines] = ModuleLines.Compose(values.GetValueOrDefault(lines, string.Empty), step.Parameters, userSection);
        }

        if (!TemplateRenderer.TryRender(content, values, out var rendered, out var unresolved))
        {
            _log.LogError(
                "Step {Step} left placeholders unresolved in {Template}: {Placeholders}",
                step.Label,
                template,
                string.Join(", ", unresolved));

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.StepTemplatePlaceholderUnresolved,
                step.Label,
                $"{template}: {string.Join(", ", unresolved)}"));
        }

        if (userSection is not null)
        {
            rendered = UserSection.WithoutSection(rendered);
        }
        else if (existing == destination)
        {
            try
            {
                // The dividing line is gone, so what is theirs cannot be told apart. The
                // whole file is kept beside the new one rather than overwritten.
                File.Copy(destination, destination + ".old", overwrite: true);
                _log.LogWarning("{Target} had no dividing line; the previous file was kept as .old", destination);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return UnreadableSettings(step, destination, ex);
            }
        }

        var problem = await TemplateRenderer
            .WriteAtomicallyAsync(destination, rendered, step.Label, _log, cancellationToken, userSection)
            .ConfigureAwait(false);

        return problem is null
            ? OperationResult.Success()
            : OperationResult.Failure(problem);
    }

    /// <summary>Stopping leaves the user's file as it was. Continuing would overwrite it.</summary>
    private OperationResult UnreadableSettings(ResolvedStep step, string destination, Exception ex)
    {
        _log.LogError(ex, "The user's settings in {Target} could not be read", destination);

        return OperationResult.Failure(Problem.Error(
            ProblemCodes.StepTemplateWriteFailed, step.Label, $"{destination}: {ex.GetType().Name}"));
    }

    /// <summary>
    /// The file whose user section a rendering carries on: the one being rewritten, or the same
    /// file in the version this one replaces. Null when there is neither.
    /// </summary>
    private static string? SettingsToKeep(ResolvedStep step, string root, string destination)
    {
        if (File.Exists(destination))
        {
            return destination;
        }

        return TryParameter(step, StepParameters.PreviousRoot, out var previousRoot)
            && PathContainment.TryResolveWithin(
                previousRoot, Path.Combine(previousRoot, Path.GetRelativePath(root, destination)), out var previous)
            && File.Exists(previous)
                ? previous
                : null;
    }

    /// <summary>Runs an executable the Package provides.</summary>
    /// <remarks>
    /// The executable is confirmed inside the root a second time, after the validator
    /// already rejected absolute and escaping declarations (`17` §3.5 rule 1). The
    /// validator sees the declaration's text; this sees the resolved path, and only one of
    /// them is what the process will actually run. A check that stopped at validation
    /// would trust resolution to be correct, and resolution is code.
    /// </remarks>
    /// <param name="step">The resolved step.</param>
    /// <param name="cancellationToken">Stops the process.</param>
    /// <returns>Success, or what went wrong.</returns>
    private async Task<OperationResult> InvokeAsync(ResolvedStep step, CancellationToken cancellationToken)
    {
        if (!TryParameter(step, StepParameters.Root, out var root))
        {
            return Missing(step, StepParameters.Root);
        }

        if (!TryParameter(step, StepParameters.Executable, out var executable))
        {
            return Missing(step, StepParameters.Executable);
        }

        if (!PathContainment.TryResolveWithin(root, executable, out var resolved))
        {
            return OutsideRoot(step, StepParameters.Executable, executable, root);
        }

        if (!File.Exists(resolved))
        {
            _log.LogError("Step {Step} names executable {Executable}, which is not on disk", step.Label, resolved);

            return OperationResult.Failure(
                Problem.Error(ProblemCodes.StepExecutableMissing, step.Label, resolved));
        }

        // Only looked at, never written to: it is usually in the user's data, outside the root.
        if (TryParameter(step, StepParameters.Unless, out var unless) && Path.Exists(unless))
        {
            _log.LogInformation("Step {Step} was not needed: {Path} is already there", step.Label, unless);

            return OperationResult.Success();
        }

        // Started inside its own root: a tool that writes a relative file — a log, a lock,
        // a generated certificate — writes it where removal will find it, instead of into
        // whatever directory this application happened to be launched from.
        return await RunAsync(step, resolved, root, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Records how a controllable process is started and observed.</summary>
    /// <remarks>
    /// Records. It does not register a Windows service, and it does not start anything —
    /// see <c>ServiceDefinition</c> for why that restraint is a design decision rather
    /// than an unfinished one.
    /// </remarks>
    /// <param name="step">The resolved step.</param>
    /// <returns>Success, or why the definition is unusable.</returns>
    private OperationResult DefineService(ResolvedStep step)
    {
        if (!TryParameter(step, StepParameters.Root, out var root))
        {
            return Missing(step, StepParameters.Root);
        }

        if (!TryParameter(step, StepParameters.Executable, out var executable))
        {
            return Missing(step, StepParameters.Executable);
        }

        if (!TryParameter(step, StepParameters.ReadinessKind, out var readiness))
        {
            return Missing(step, StepParameters.ReadinessKind);
        }

        if (!PathContainment.TryResolveWithin(root, executable, out var resolved))
        {
            return OutsideRoot(step, StepParameters.Executable, executable, root);
        }

        if (!File.Exists(resolved))
        {
            // Checked now, while the operation that produced it is still running and can
            // be rolled back. A definition recorded against an executable that is not
            // there fails at the user's first attempt to start the service, long after the
            // step — a wrong strip level, a renamed vendor directory — that caused it.
            _log.LogError("Step {Step} defines a service on {Executable}, which is not on disk", step.Label, resolved);

            return OperationResult.Failure(
                Problem.Error(ProblemCodes.StepExecutableMissing, step.Label, resolved));
        }

        var isPort = string.Equals(readiness, PortReadiness, StringComparison.OrdinalIgnoreCase);

        if (!isPort && !string.Equals(readiness, ProcessAliveReadiness, StringComparison.OrdinalIgnoreCase))
        {
            return OperationResult.Failure(Problem.Error(
                ProblemCodes.StepServiceDefinitionInvalid,
                step.Label,
                $"{StepParameters.ReadinessKind}={readiness}"));
        }

        var port = TryParameter(step, StepParameters.ReadinessPort, out var declaredPort) ? declaredPort : null;

        if (isPort && port is null)
        {
            // A port readiness check with no port observes nothing and would report every
            // service ready the instant it was defined.
            return OperationResult.Failure(Problem.Error(
                ProblemCodes.StepServiceDefinitionInvalid,
                step.Label,
                $"{StepParameters.ReadinessKind}={readiness} without {StepParameters.ReadinessPort}"));
        }

        if (!TryReadinessTimeout(step, out var readinessTimeout))
        {
            _ = step.Parameters.TryGetValue(StepParameters.ReadinessTimeout, out var declaredTimeout);
            return Invalid(step, StepParameters.ReadinessTimeout, declaredTimeout ?? string.Empty);
        }

        var definition = new ServiceDefinition
        {
            Label = step.Label,
            Executable = resolved,
            Arguments = [.. step.Arguments],

            // Reassembled from the environment-prefixed parameters (CR-42), the same shape
            // renderTemplate's values arrive in. Carried, not read: this records what the
            // process would be started with and starts nothing itself.
            Environment = DeclaredEnvironment(step),
            WorkingDirectory = Path.GetFullPath(
                TryParameter(step, StepParameters.ServiceWorkingDirectory, out var workingDirectory) ? workingDirectory : root),

            // Carried, not interpreted. Registration is an act of the operation rather than
            // of a step (CR-3(b)), so nothing here talks to the Service Control Manager —
            // but a definition that dropped the facts CR-3(c) named would leave the workflow
            // that does register with a service it could only describe half of.
            DisplayName = TryParameter(step, StepParameters.ServiceDisplayName, out var displayName)
                ? displayName
                : null,
            StartType = TryParameter(step, StepParameters.ServiceStartType, out var startType)
                ? startType
                : null,
            Account = TryParameter(step, StepParameters.ServiceAccount, out var account)
                ? account
                : null,
            ReadinessKind = isPort ? PortReadiness : ProcessAliveReadiness,
            ReadinessPort = port,
            ReadinessTimeout = readinessTimeout,
        };

        lock (_definedGate)
        {
            _defined.Add(definition);
        }

        _log.LogInformation(
            "Step {Step} recorded a service definition for {Executable}; nothing was started",
            step.Label,
            resolved);

        return OperationResult.Success();
    }

    /// <summary>Runs a process and turns what it did into a reported outcome.</summary>
    /// <param name="step">The step the process belongs to.</param>
    /// <param name="executable">The absolute executable to run.</param>
    /// <param name="workingDirectory">The directory it starts in.</param>
    /// <param name="cancellationToken">Stops the process.</param>
    /// <returns>Success, or what went wrong.</returns>
    private async Task<OperationResult> RunAsync(
        ResolvedStep step,
        string executable,
        string? workingDirectory,
        CancellationToken cancellationToken)
    {
        if (step.Timeout <= TimeSpan.Zero)
        {
            // §15.3 rule 4 requires every stage to be bounded. A step with no bound is one
            // that can hang the whole operation with no way for the user to learn why.
            return Invalid(
                step,
                nameof(ResolvedStep.Timeout),
                step.Timeout.ToString("c", CultureInfo.InvariantCulture));
        }

        var outcome = await ProcessRunner
            .RunAsync(executable, step.Arguments, workingDirectory, step.Timeout, cancellationToken)
            .ConfigureAwait(false);

        switch (outcome.Completion)
        {
            case ProcessCompletion.Exited when outcome.ExitCode == 0:
                _log.LogInformation("Step {Step} ran {Executable} to a successful exit", step.Label, executable);
                _log.LogDebug("Step {Step} produced: {Output}", step.Label, outcome.Output);
                return OperationResult.Success();

            case ProcessCompletion.Exited:
                // The exit code goes in the detail, which reaches the log. It is a vendor's
                // private numbering and means nothing to the user, so `11` keeps it out of
                // what they are shown — while the developer diagnosing the install cannot
                // do without it.
                _log.LogError(
                    "Step {Step} ran {Executable}, which exited with {ExitCode}. Output: {Output}",
                    step.Label,
                    executable,
                    outcome.ExitCode,
                    outcome.Output);

                return HalfDone(step, Problem.Error(
                    ProblemCodes.StepProcessExitCode,
                    step.Label,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{executable} exited with code {outcome.ExitCode}")));

            case ProcessCompletion.TimedOut:
                _log.LogError(
                    "Step {Step} ran {Executable}, which exceeded {Timeout} and was stopped. Output: {Output}",
                    step.Label,
                    executable,
                    step.Timeout,
                    outcome.Output);

                return HalfDone(step, Problem.Error(
                    ProblemCodes.StepProcessTimedOut,
                    step.Label,
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"{executable} exceeded {step.Timeout}")));

            case ProcessCompletion.Cancelled:
                return OperationResult.Cancelled();

            default:
                _log.LogError("Step {Step} could not start {Executable}: {Reason}", step.Label, executable, outcome.StartFailure);

                return OperationResult.Failure(Problem.Error(
                    ProblemCodes.StepProcessStartFailed,
                    step.Label,
                    $"{executable}: {outcome.StartFailure}"));
        }
    }

    /// <summary>
    /// A step that failed after it had begun to change things. A program that ran is one: what it did
    /// before it gave up is not known here.
    /// </summary>
    private static OperationResult HalfDone(ResolvedStep step, Problem problem) =>
        OperationResult.Partial([], [step.Label], problem);

    /// <summary>True when the step names <paramref name="kind"/>.</summary>
    /// <param name="step">The resolved step.</param>
    /// <param name="kind">One of the six kinds.</param>
    /// <returns>Whether this step is of that kind.</returns>
    private static bool Names(ResolvedStep step, string kind) =>
        string.Equals(step.Kind, kind, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads a parameter that must be present and non-blank.</summary>
    /// <param name="step">The resolved step.</param>
    /// <param name="name">The parameter name.</param>
    /// <param name="value">The value, or empty when absent.</param>
    /// <returns>Whether a usable value was present.</returns>
    private static bool TryParameter(ResolvedStep step, string name, out string value)
    {
        if (step.Parameters.TryGetValue(name, out var found) && !string.IsNullOrWhiteSpace(found))
        {
            value = found;
            return true;
        }

        value = string.Empty;
        return false;
    }

    /// <summary>
    /// Reads the strip level, treating absence as zero.
    /// </summary>
    /// <remarks>
    /// Absence means zero because that is what an archive with no wrapper directory needs,
    /// and it is what the PHP declaration spells out explicitly. A negative or unparseable
    /// value is refused rather than clamped: it would silently extract a different tree
    /// than the declaration described, and the difference only shows up as a tool whose
    /// files are one directory deeper than everything referencing them expects.
    /// </remarks>
    /// <param name="step">The resolved step.</param>
    /// <param name="strip">The strip level.</param>
    /// <returns>Null when usable; the failure to report otherwise.</returns>
    private static OperationResult? TryStrip(ResolvedStep step, out int strip)
    {
        strip = 0;

        if (!step.Parameters.TryGetValue(StepParameters.Strip, out var text) ||
            string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out strip) || strip < 0)
        {
            strip = 0;
            return Invalid(step, StepParameters.Strip, text);
        }

        return null;
    }

    /// <summary>Reads the readiness timeout, defaulting when the step does not say.</summary>
    /// <param name="step">The resolved step.</param>
    /// <param name="timeout">The readiness timeout.</param>
    /// <returns>False when a value was given that cannot be used.</returns>
    private static bool TryReadinessTimeout(ResolvedStep step, out TimeSpan timeout)
    {
        timeout = DefaultReadinessTimeout;

        if (!step.Parameters.TryGetValue(StepParameters.ReadinessTimeout, out var text) ||
            string.IsNullOrWhiteSpace(text))
        {
            return true;
        }

        return TimeSpan.TryParse(text, CultureInfo.InvariantCulture, out timeout) && timeout > TimeSpan.Zero;
    }

    /// <summary>Collects the declaration's <c>values</c> map back out of the flat parameters.</summary>
    /// <param name="step">The resolved step.</param>
    /// <returns>Placeholder names to resolved values.</returns>
    private static Dictionary<string, string> DeclaredValues(ResolvedStep step)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (key, value) in step.Parameters)
        {
            if (key.StartsWith(StepParameters.ValuePrefix, StringComparison.Ordinal))
            {
                values[key[StepParameters.ValuePrefix.Length..]] = value;
            }
        }

        return values;
    }

    /// <summary>Collects a service's declared environment back out of the flat parameters.</summary>
    /// <param name="step">The resolved step.</param>
    /// <returns>Environment variable names to values (CR-42).</returns>
    private static IReadOnlyDictionary<string, string> DeclaredEnvironment(ResolvedStep step)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (key, value) in step.Parameters)
        {
            if (key.StartsWith(StepParameters.EnvironmentPrefix, StringComparison.Ordinal))
            {
                environment[key[StepParameters.EnvironmentPrefix.Length..]] = value;
            }
        }

        return environment;
    }

    /// <summary>Reports a parameter the kind requires and did not get.</summary>
    /// <param name="step">The resolved step.</param>
    /// <param name="name">The missing parameter.</param>
    /// <returns>The failure to return.</returns>
    private static OperationResult Missing(ResolvedStep step, string name) =>
        OperationResult.Failure(Problem.Error(
            ProblemCodes.StepParameterMissing,
            step.Label,
            $"{step.Kind}: {name}"));

    /// <summary>Reports a parameter that was given and cannot be used.</summary>
    /// <param name="step">The resolved step.</param>
    /// <param name="name">The parameter name.</param>
    /// <param name="value">What was given.</param>
    /// <returns>The failure to return.</returns>
    private static OperationResult Invalid(ResolvedStep step, string name, string value) =>
        OperationResult.Failure(Problem.Error(
            ProblemCodes.StepParameterInvalid,
            step.Label,
            $"{step.Kind}: {name}={value}"));

    /// <summary>Reports a resolved path that left the boundary the step was given.</summary>
    /// <param name="step">The resolved step.</param>
    /// <param name="name">The parameter that named it.</param>
    /// <param name="value">The path as the step gave it.</param>
    /// <param name="root">The boundary it had to stay inside.</param>
    /// <returns>The failure to return.</returns>
    private OperationResult OutsideRoot(ResolvedStep step, string name, string value, string root)
    {
        _log.LogError(
            "Step {Step} named {Path} for {Parameter}, which resolves outside {Root}",
            step.Label,
            value,
            name,
            root);

        return OperationResult.Failure(Problem.Error(
            ProblemCodes.StepPathOutsideRoot,
            step.Label,
            $"{name}={value}"));
    }
}
