using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <inheritdoc />
public sealed class ProjectLogs(IProjectTypeSource types, IProjectLogFiles files) : IProjectLogs
{
    /// <summary>One for each part of a Project is plenty. More would hide the others in the list.</summary>
    private const int MostSets = 5;

    /// <inheritdoc />
    public async Task<IReadOnlyList<ProjectLog>> OfAsync(Project project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);

        var found = new List<ProjectLog>();

        if (await KindOfAsync(project, cancellationToken).ConfigureAwait(false) is not { } kind)
        {
            return found;
        }

        foreach (var mark in kind.Logs)
        {
            var off = await OffAsync(project, kind, mark, cancellationToken).ConfigureAwait(false);
            var written = (await files.FindAsync(project.Location, mark.File, cancellationToken).ConfigureAwait(false)).Take(MostSets)
                .Select(file => new ProjectLog
                {
                    Name = file.Name,
                    Set = file.Set,
                    Path = file.Path,

                    // One from before it was turned off can still be read, and says why it does not go on.
                    Off = off,
                    SetIn = off.Count > 0 ? kind.Settings!.File : null,
                })
                .ToList();

            found.AddRange(written.Count > 0 ? written : [NotThere(project, kind, mark, off)]);
        }

        return found;
    }

    private static ProjectLog NotThere(Project project, ProjectTypeMarks kind, ProjectLogMark mark, IReadOnlyList<string> off)
    {
        var name = mark.File.Contains('*') ? mark.File[..Math.Max(0, mark.File.LastIndexOf('/'))] : mark.File;

        return new ProjectLog
        {
            Name = name,
            Set = mark.File,
            Path = Path.Combine(project.Location, name.Replace('/', Path.DirectorySeparatorChar)),
            State = off.Count > 0 ? ProjectLogState.Off : ProjectLogState.NotYet,
            Off = off,
            SetIn = off.Count > 0 ? kind.Settings!.File : null,
        };
    }

    private async Task<IReadOnlyList<string>> OffAsync(Project project, ProjectTypeMarks kind, ProjectLogMark mark, CancellationToken cancellationToken)
    {
        if (mark.Needs.Count == 0 || kind.Settings is not { } settings ||
            await files.SwitchesAsync(project.Location, settings.File, mark.Needs, cancellationToken).ConfigureAwait(false) is not { } switches)
        {
            return [];
        }

        return [.. mark.Needs.Where(name => !switches.GetValueOrDefault(name))];
    }

    /// <inheritdoc />
    public async Task<OperationResult> TurnOnAsync(Project project, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);

        if (await KindOfAsync(project, cancellationToken).ConfigureAwait(false) is not { Settings: { } settings } kind)
        {
            return OperationResult.Success();
        }

        foreach (var mark in kind.Logs.Where(mark => mark.Needs.Count > 0))
        {
            var switched = await files.SwitchAsync(project.Location, settings.File, mark.Needs, mark.Off, cancellationToken).ConfigureAwait(false);

            if (!switched.IsSuccess)
            {
                return switched;
            }
        }

        return OperationResult.Success();
    }

    private async Task<ProjectTypeMarks?> KindOfAsync(Project project, CancellationToken cancellationToken) =>
        (await types.ReadAsync(cancellationToken).ConfigureAwait(false)).Value?.FirstOrDefault(type => type.Type == project.Type);
}
