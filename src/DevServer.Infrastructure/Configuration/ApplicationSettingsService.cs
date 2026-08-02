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
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public ApplicationSettingsService(
        IJsonFileStore store,
        IAppPaths paths,
        ILogger<ApplicationSettingsService> log)
    {
        _store = store;
        _paths = paths;
        _log = log;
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

        // Unreadable or corrupt: the file has already been preserved for diagnosis.
        // Defaults apply, the condition is reported, and startup continues.
        if (!read.IsSuccess)
        {
            Current = ApplicationSettings.Defaults;
            _log.LogWarning("Application settings could not be loaded; defaults applied");
            return OperationResult<ApplicationSettings>.SuccessWithProblems(
                Current, [.. read.Problems]);
        }

        // Absent file is not an error: first run.
        if (read.Value is null)
        {
            Current = ApplicationSettings.Defaults;
            _log.LogInformation("No application settings file found; defaults applied");

            // Seed the file. 10-TECHNOLOGY_STACK.md puts these settings in JSON precisely
            // because they are human-editable — a file that does not exist until the user
            // changes something in the UI cannot be found and edited. Failing to seed is
            // reported but never fatal: the application runs correctly on defaults.
            var seed = await _store
                .WriteAsync(_paths.ApplicationSettingsFile, Current, cancellationToken)
                .ConfigureAwait(false);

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
            _log.LogWarning(
                "Application settings are invalid and were not applied; {ProblemCount} problem(s) found",
                blocking.Length);

            return OperationResult<ApplicationSettings>.SuccessWithProblems(Current, [.. problems]);
        }

        Current = read.Value;
        _log.LogInformation(
            "Application settings loaded (language {Language}, theme {Theme})",
            Current.Language,
            Current.Theme);

        return problems.Count > 0
            ? OperationResult<ApplicationSettings>.SuccessWithProblems(Current, [.. problems])
            : OperationResult<ApplicationSettings>.Success(Current);
    }

    public async Task<OperationResult> UpdateAsync(
        Func<ApplicationSettings, ApplicationSettings> change,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);

        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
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

            var write = await _store
                .WriteAsync(_paths.ApplicationSettingsFile, proposed, cancellationToken)
                .ConfigureAwait(false);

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
