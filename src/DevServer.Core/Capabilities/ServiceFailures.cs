using System.IO;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <inheritdoc />
public sealed partial class ServiceFailures : IServiceFailures
{
    /// <summary>A shorter name of a setting is a word that many sentences have.</summary>
    private const int LettersOfASetting = 4;

    private readonly IPackageIndexSource _catalog;
    private readonly IVersionManager _versions;
    private readonly ILogFiles _logs;
    private readonly IPackageOperationPlanner _planner;
    private readonly IUserSettingsFiles _settings;

    public ServiceFailures(
        IPackageIndexSource catalog,
        IVersionManager versions,
        ILogFiles logs,
        IPackageOperationPlanner planner,
        IUserSettingsFiles settings)
    {
        _catalog = catalog;
        _versions = versions;
        _logs = logs;
        _planner = planner;
        _settings = settings;
    }

    /// <inheritdoc />
    public async Task<ServiceFailure?> ExplainAsync(
        IReadOnlyList<Problem> problems, ServiceSubject? asked = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(problems);

        // One that ended a second later did not start either, as far as whoever pressed the button is concerned.
        if (problems.FirstOrDefault(problem => problem.Code
                is ProblemCodes.ServiceStartFailed or ProblemCodes.ServiceTerminatedUnexpectedly) is not { } failed ||
            await FindAsync(failed, asked?.Installation, cancellationToken).ConfigureAwait(false) is not var (record, name))
        {
            return null;
        }

        var log = _logs.OfService(ServiceName.Derive(record.PackageId, record.Version)).Path;
        var lines = (await _logs.ReadAsync(log, cancellationToken: cancellationToken).ConfigureAwait(false))?.Lines ?? [];
        var said = LastWords.Of(lines);

        // Some keep their errors in a file of their own, and say nothing where the others do.
        if (LastWords.Complaint(lines) is null && LastWords.Began(lines) is { } began)
        {
            foreach (var file in await _logs.OfAsync(record, cancellationToken).ConfigureAwait(false))
            {
                if (file.Kind == LogKind.Errors &&
                    await _logs.ReadAsync(file.Path, cancellationToken: cancellationToken).ConfigureAwait(false) is { } tail &&
                    LastWords.Since(tail.Lines, began) is var recent && LastWords.Complaint(recent) is { } complaint)
                {
                    (said, log, lines) = (complaint, file.Path, recent);
                    break;
                }
            }
        }

        return new ServiceFailure
        {
            Name = name,
            Said = said ?? (lines.Count == 0 ? LastWords.OfSentence(failed.Detail) : null),
            Log = log,
            SettingsFile = said is null ? null : SettingsFileOf(record, said, lines),
        };
    }

    /// <summary>
    /// The file whose user has something to do with it: it is named, or a setting is that the user wrote in it.
    /// </summary>
    private string? SettingsFileOf(InstallationRecord record, string said, IReadOnlyList<string> lines)
    {
        var files = _settings.Among(_planner.SettingsFiles(record));

        return files.FirstOrDefault(file => said.Contains(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase))
            ?? files.FirstOrDefault(file => SettingsIn(_settings.UserPartOf(file)).Any(
                setting => (!setting.All(char.IsAsciiLetter) || AboutASetting().IsMatch(said)) &&
                    Regex.IsMatch(said, $@"(?<![\w-]){Regex.Escape(setting)}(?![\w-])", RegexOptions.IgnoreCase)))
            ?? (files is [var only] && LastWords.Complaints(lines).Any(line => AboutSettings().IsMatch(line)) ? only : null);
    }

    /// <summary>The names in front of a sign or a colon, in the lines that are no remark.</summary>
    private static IEnumerable<string> SettingsIn(string? text) => text is null ? [] : Setting()
        .Matches(text)
        .Select(match => match.Groups["name"].Value)
        .Where(name => name.Length >= LettersOfASetting);

    private async Task<(InstallationRecord Record, string Name)?> FindAsync(
        Problem failed, InstallationRecord? asked, CancellationToken cancellationToken)
    {
        var packages = (await _catalog.ReadAsync(cancellationToken).ConfigureAwait(false)).Value ?? [];

        if (asked is not null && (failed.Component is null || failed.Component == NameOf(asked)))
        {
            return (asked, Title(asked));
        }

        foreach (var package in packages.Where(package =>
            failed.Component?.StartsWith($"{ServiceName.Prefix}{package.PackageId.Value}_", StringComparison.Ordinal) == true))
        {
            foreach (var record in await _versions.InstalledAsync(package.PackageId, cancellationToken).ConfigureAwait(false))
            {
                if (NameOf(record) == failed.Component)
                {
                    return (record, Title(record));
                }
            }
        }

        return null;

        string Title(InstallationRecord record) =>
            $"{packages.FirstOrDefault(package => package.PackageId == record.PackageId)?.Name ?? record.PackageId.Value} {record.Version}";
    }

    private static string NameOf(InstallationRecord record) => ServiceName.Derive(record.PackageId, record.Version).Value;

    [GeneratedRegex(@"(?m)^[ \t]*(?![#;])(?<name>[\w.-]+)[ \t]*[:=]")]
    private static partial Regex Setting();

    /// <summary>What a sentence has to say before a plain word in it, such as "user" or "port", is a setting.</summary>
    [GeneratedRegex(@"\b(?:variable|option|setting|parameter|directive|argument|config\w*|keyword)s?\b", RegexOptions.IgnoreCase)]
    private static partial Regex AboutASetting();

    [GeneratedRegex(@"\bconfig(?:uration)? file\b", RegexOptions.IgnoreCase)]
    private static partial Regex AboutSettings();
}
