using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Configuration;

/// <summary>
/// Loads, validates, exposes and persists Application Configuration.
/// </summary>
/// <remarks>
/// <para>
/// 05-CONFIGURATION_SYSTEM.md governs this type: load when required, validate before
/// applying, persist between sessions, reject invalid values, and notify the user when
/// invalid configuration is detected without applying it.
/// </para>
/// <para>
/// Startup must never fail because of a settings file
/// (14-SOLUTION_ARCHITECTURE.md §14.2, stage 5), so <see cref="LoadAsync"/> always
/// produces usable settings and reports what it had to fall back from.
/// </para>
/// </remarks>
internal sealed class ApplicationSettingsService : IApplicationSettingsService
{
    private readonly IJsonFileStore _store;
    private readonly IAppPaths _paths;
    private readonly ILogger<ApplicationSettingsService> _log;
    private readonly IWindowsPreferences? _windows;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    /// <summary>The file holds settings that are not in force: it could not be read, or one of them is not valid.</summary>
    private bool _isUnused;

    public ApplicationSettingsService(
        IJsonFileStore store,
        IAppPaths paths,
        ILogger<ApplicationSettingsService> log,
        IWindowsPreferences? windows = null)
    {
        _store = store;
        _paths = paths;
        _log = log;
        _windows = windows;
    }

    public ApplicationSettings Current { get; private set; } = ApplicationSettings.Defaults;

    public event EventHandler<ApplicationSettings>? Changed;

    public async Task<OperationResult<ApplicationSettings>> LoadAsync(
        CancellationToken cancellationToken = default)
    {
        var read = await _store
            .ReadAsync<ApplicationSettings>(_paths.ApplicationSettingsFile, cancellationToken)
            .ConfigureAwait(false);

        if (read.IsCancelled)
        {
            return OperationResult<ApplicationSettings>.Cancelled();
        }

        _isUnused = false;

        // Unreadable or corrupt: the file has already been preserved for diagnosis.
        // Defaults apply, the condition is reported, and startup continues.
        if (!read.IsSuccess)
        {
            Current = ApplicationSettings.Defaults;
            _log.LogWarning("Application settings could not be loaded; defaults applied");

            // A file that cannot be understood was moved aside. Without another one the next start would take
            // somebody who has used DevServer for long for somebody new, and change the language and theme once more.
            if (read.Problems.Any(problem => problem.Code == ProblemCodes.ConfigurationFileCorrupt) && !File.Exists(_paths.ApplicationSettingsFile))
            {
                await WriteAsync(Current, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                _isUnused = true;
            }

            return OperationResult<ApplicationSettings>.SuccessWithProblems(
                Current, [.. read.Problems]);
        }

        // Absent file is not an error: first run.
        if (read.Value is null)
        {
            Current = FirstSettings();
            _log.LogInformation(
                "No application settings file found; beginning with language {Language} and theme {Theme}",
                Current.Language,
                Current.Theme);

            // Seed the file. 10-TECHNOLOGY_STACK.md puts these settings in JSON precisely
            // because they are human-editable — a file that does not exist until the user
            // changes something in the UI cannot be found and edited. Failing to seed is
            // reported but never fatal: the application runs correctly on defaults.
            var seed = await WriteAsync(Current, cancellationToken).ConfigureAwait(false);

            return seed.IsSuccess
                ? OperationResult<ApplicationSettings>.Success(Current)
                : OperationResult<ApplicationSettings>.SuccessWithProblems(Current, [.. seed.Problems]);
        }

        var problems = ApplicationSettingsValidator.Validate(read.Value);
        var blocking = problems.Where(p => p.Severity >= ProblemSeverity.Error).ToArray();

        if (blocking.Length > 0)
        {
            // 05-CONFIGURATION_SYSTEM.md: the invalid configuration must not be applied,
            // and the user must be told. The file is left exactly as the user wrote it.
            Current = ApplicationSettings.Defaults;
            _isUnused = true;
            _log.LogWarning(
                "Application settings are invalid and were not applied; {ProblemCount} problem(s) found",
                blocking.Length);

            return OperationResult<ApplicationSettings>.SuccessWithProblems(Current, [.. problems]);
        }

        Current = FromFile(read.Value);
        _log.LogInformation(
            "Application settings loaded (language {Language}, theme {Theme})",
            Current.Language,
            Current.Theme);

        return problems.Count > 0
            ? OperationResult<ApplicationSettings>.SuccessWithProblems(Current, [.. problems])
            : OperationResult<ApplicationSettings>.Success(Current);
    }

    /// <summary>
    /// What somebody who has chosen nothing here begins with: what they chose for Windows. Only without a file,
    /// so whoever has one keeps what it says, and what it does not say stays what it always was.
    /// </summary>
    private ApplicationSettings FirstSettings() => _windows is null
        ? ApplicationSettings.Defaults
        : ApplicationSettings.Defaults with { Language = _windows.Language, Theme = AppTheme.Windows };

    private static ApplicationSettings FromFile(ApplicationSettings read) => read.ThemeFollowsWindows
        ? read with { Theme = AppTheme.Windows, ThemeFollowsWindows = false }
        : read;

    /// <summary>
    /// Before the first change is written over settings that are not in force. DevServer changes some by itself, and
    /// would otherwise replace all of the user's with the usual ones only because the file was in use for a moment.
    /// </summary>
    /// <returns>Why nothing may be written, or null.</returns>
    private async Task<Problem?> KeepUnusedAsync(CancellationToken cancellationToken)
    {
        var path = _paths.ApplicationSettingsFile;
        var read = await _store.ReadAsync<ApplicationSettings>(path, cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        if (read.Value is { } there && ApplicationSettingsValidator.IsValid(there))
        {
            Current = FromFile(there);
            _log.LogInformation("Application settings could be read after all");
        }
        else if (File.Exists(path))
        {
            try
            {
                // Named after the file, so that one that stays the same is kept once.
                var kept = $"{path}.unused-{File.GetLastWriteTimeUtc(path):yyyyMMdd'T'HHmmss'Z'}.bak";
                File.Copy(path, kept, overwrite: true);
                _log.LogWarning("The settings that were not applied are kept as {File}", kept);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogWarning(ex, "Application settings are not written over ones that cannot be read");

                return Problem.Error(ProblemCodes.ConfigurationFileUnreadable, component: path, detail: ex.Message);
            }
        }

        _isUnused = false;

        return null;
    }

    /// <summary>Writes the file so that a version that knows only light and dark can still read it.</summary>
    private Task<OperationResult> WriteAsync(ApplicationSettings settings, CancellationToken cancellationToken) =>
        _store.WriteAsync(
            _paths.ApplicationSettingsFile,
            settings.Theme == AppTheme.Windows
                ? settings with { Theme = _windows?.Theme ?? ApplicationSettings.Defaults.Theme, ThemeFollowsWindows = true }
                : settings,
            cancellationToken);

    public async Task<OperationResult> UpdateAsync(
        Func<ApplicationSettings, ApplicationSettings> change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_isUnused && await KeepUnusedAsync(cancellationToken).ConfigureAwait(false) is { } refusal)
            {
                return OperationResult.Failure(refusal);
            }

            var proposed = change(Current) with { SettingsVersion = ApplicationSettings.CurrentSettingsVersion };

            var problems = ApplicationSettingsValidator.Validate(proposed);
            var blocking = problems.Where(p => p.Severity >= ProblemSeverity.Error).ToArray();

            if (blocking.Length > 0)
            {
                // Rejected whole. Current is untouched: a half-applied set is exactly the
                // partial state Rule 13 exists to prevent.
                _log.LogWarning("Rejected an invalid settings change; current settings unchanged");
                return OperationResult.Failure(blocking);
            }

            var write = await WriteAsync(proposed, cancellationToken).ConfigureAwait(false);

            if (!write.IsSuccess)
            {
                // Persisting failed, so the change is not adopted in memory either —
                // otherwise the running application and the stored file would disagree.
                return write;
            }

            Current = proposed;
            _log.LogInformation(
                "Application settings updated (language {Language}, theme {Theme})",
                proposed.Language,
                proposed.Theme);

            Changed?.Invoke(this, proposed);
            return OperationResult.Success();
        }
        catch (OperationCanceledException)
        {
            return OperationResult.Cancelled();
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
