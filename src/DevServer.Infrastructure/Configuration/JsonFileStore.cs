using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Configuration;

/// <summary>
/// Reads and writes human-editable JSON configuration with atomic replacement.
/// </summary>
/// <remarks>
/// <para>
/// A crash part-way through a write must not destroy the previous file, so content is
/// written to a temporary file and then moved over the target — the move is the only
/// step that changes what a reader sees (14-SOLUTION_ARCHITECTURE.md §10.6).
/// </para>
/// <para>
/// A file that exists but cannot be parsed is <em>preserved</em>, not deleted: it is the
/// only evidence of what went wrong, and the user may have edited it by hand.
/// </para>
/// </remarks>
internal sealed class JsonFileStore : IJsonFileStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        // Enums are written by name so a hand-edited file stays readable and a
        // reordered enum cannot silently change a user's setting.
        Converters = { new JsonStringEnumConverter() },
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly ILogger<JsonFileStore> _log;
    private readonly IClock _clock;

    public JsonFileStore(ILogger<JsonFileStore> log, IClock clock)
    {
        _log = log;
        _clock = clock;
    }

    public async Task<OperationResult<T?>> ReadAsync<T>(
        string path,
        CancellationToken cancellationToken = default)
        where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);

        if (!File.Exists(path))
        {
            _log.LogDebug("Configuration file {Path} not present; caller will apply defaults", path);
            return OperationResult<T?>.Success(null);
        }

        try
        {
            await using var stream = new FileStream(
                path, FileMode.Open, FileAccess.Read, FileShare.Read,
                bufferSize: 4096, useAsync: true);

            var value = await JsonSerializer
                .DeserializeAsync<T>(stream, Options, cancellationToken)
                .ConfigureAwait(false);

            // A file containing literal "null" parses successfully but yields nothing.
            // Treated as corrupt rather than as "absent", because the file does exist.
            if (value is null)
            {
                var backup = PreserveCorruptFile(path);
                return OperationResult<T?>.Failure(Problem.Error(
                    ProblemCodes.ConfigurationFileCorrupt,
                    component: path,
                    detail: $"File deserialized to null. Preserved as: {backup ?? "(preserve failed)"}"));
            }

            return OperationResult<T?>.Success(value);
        }
        catch (OperationCanceledException)
        {
            return OperationResult<T?>.Cancelled();
        }
        catch (JsonException ex)
        {
            var backup = PreserveCorruptFile(path);
            _log.LogWarning(ex, "Configuration file {Path} is not valid JSON; preserved as {Backup}", path, backup);

            return OperationResult<T?>.Failure(Problem.Error(
                ProblemCodes.ConfigurationFileCorrupt,
                component: path,
                detail: $"{ex.Message} Preserved as: {backup ?? "(preserve failed)"}"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Configuration file {Path} could not be read", path);

            return OperationResult<T?>.Failure(Problem.Error(
                ProblemCodes.ConfigurationFileUnreadable,
                component: path,
                detail: ex.Message));
        }
    }

    public async Task<OperationResult> WriteAsync<T>(
        string path,
        T value,
        CancellationToken cancellationToken = default)
        where T : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(value);

        var temporaryPath = path + ".tmp";

        try
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            await using (var stream = new FileStream(
                             temporaryPath, FileMode.Create, FileAccess.Write, FileShare.None,
                             bufferSize: 4096, useAsync: true))
            {
                await JsonSerializer
                    .SerializeAsync(stream, value, Options, cancellationToken)
                    .ConfigureAwait(false);

                // Force the bytes out before the move, so the replacement cannot expose
                // a truncated file if the process dies immediately afterwards.
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            File.Move(temporaryPath, path, overwrite: true);

            _log.LogDebug("Configuration file {Path} written", path);
            return OperationResult.Success();
        }
        catch (OperationCanceledException)
        {
            TryDeleteTemporary(temporaryPath);
            return OperationResult.Cancelled();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            TryDeleteTemporary(temporaryPath);
            _log.LogError(ex, "Configuration file {Path} could not be written", path);

            return OperationResult.Failure(Problem.Error(
                ProblemCodes.ConfigurationWriteFailed,
                component: path,
                detail: ex.Message));
        }
    }

    /// <summary>
    /// Moves an unparseable file aside so it survives for diagnosis and the application
    /// can continue from defaults.
    /// </summary>
    private string? PreserveCorruptFile(string path)
    {
        try
        {
            var stamp = _clock.UtcNow.ToString("yyyyMMdd'T'HHmmss'Z'", System.Globalization.CultureInfo.InvariantCulture);
            var backupPath = $"{path}.corrupt-{stamp}.bak";
            File.Move(path, backupPath, overwrite: true);
            return backupPath;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Preserving is best-effort. Failing to preserve must not escalate into a
            // second failure on top of the one being reported — but it is never silent.
            _log.LogWarning(ex, "Could not preserve corrupt configuration file {Path}", path);
            return null;
        }
    }

    private void TryDeleteTemporary(string temporaryPath)
    {
        try
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "Temporary file {Path} could not be removed", temporaryPath);
        }
    }
}
