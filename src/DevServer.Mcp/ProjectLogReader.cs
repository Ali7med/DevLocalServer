using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Mcp;

/// <summary>Reads what a project writes itself: the log of its own code, and what the commands that run with it say.</summary>
internal sealed class ProjectLogReader(IProjectLogs own, IProjectProcesses processes, ILogFiles files)
{
    /// <summary>The files its code writes errors to, as they are now.</summary>
    public async Task<IReadOnlyList<string>> PathsAsync(Project project, CancellationToken cancellationToken) =>
        [.. (await own.OfAsync(project, cancellationToken).ConfigureAwait(false)).Where(log => log.IsThere).Select(log => log.Path)];

    public async Task<IReadOnlyList<LogText>> ReadAsync(Project project, int lines, string? contains, CancellationToken cancellationToken)
    {
        var read = new List<LogText>();

        foreach (var log in await own.OfAsync(project, cancellationToken).ConfigureAwait(false))
        {
            read.Add(new LogText(
                "project",
                log.Path,
                log.IsThere ? await TailAsync(files, log.Path, lines, contains, cancellationToken).ConfigureAwait(false) : [],
                log switch
                {
                    { Off.Count: > 0 } => $"Nothing is written to it now, because {string.Join(" and ", log.Off)} {(log.Off.Count == 1 ? "is" : "are")} off in {log.SetIn}. The user can turn it on in DevServer, on the Logs page.",
                    { IsThere: false } => "It is not there yet. It comes with the first entry.",
                    _ => null,
                }));
        }

        foreach (var process in await processes.ListAsync(project.Id, cancellationToken).ConfigureAwait(false))
        {
            if (process is { IsOn: true, Command.Length: > 0 })
            {
                var path = files.OfService(ServiceName.ForProject(project.Id, process.Id)).Path;
                read.Add(new LogText(process.Name ?? process.Id, path, await TailAsync(files, path, lines, contains, cancellationToken).ConfigureAwait(false)));
            }
        }

        return read;
    }

    /// <summary>The newest lines, newest last.</summary>
    public static async Task<IReadOnlyList<string>> TailAsync(ILogFiles files, string path, int lines, string? contains, CancellationToken cancellationToken) =>
    [
        .. ((await files.ReadAsync(path, 0, cancellationToken).ConfigureAwait(false))?.Lines ?? [])
            .Where(line => line.Length > 0 && (contains is null || line.Contains(contains, StringComparison.OrdinalIgnoreCase)))
            .TakeLast(lines)
            .Select(line => PageAnswer.Cut(line, 2_000)),
    ];
}
