using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ProjectManager;
using DevServer.Core.Modules.ServiceManager;

namespace DevServer.Core.Capabilities;

/// <summary>Looks whether a known reason is really so on this computer, and what of it DevServer can put right.</summary>
internal sealed class SiteRemedies(
    IProjectOperations projects,
    IProjectTypeSource types,
    IProjectPreparation preparation,
    IProjectEnvironmentSetup setup,
    IProjectBuilder builder,
    IProjectFolder folder,
    IInstalledServices installed,
    IServiceOperations services,
    IDatabases databases,
    IPackageModules modules)
{
    /// <returns>Null when the reason does not hold after all, and the next one is tried.</returns>
    public async Task<Found?> ForAsync(Project project, PageCause cause, string? name, SiteFacts facts, CancellationToken cancellationToken)
    {
        if (cause.Without.Count > 0 && (facts.AnswersItself || await HasOneAsync(project, cause.Without, cancellationToken).ConfigureAwait(false)))
        {
            return null;
        }

        InstalledService? stopped = null;

        switch (cause.State)
        {
            case PageState.ProgramStopped when facts.Program is not { IsRunning: false, Command.Length: > 0 }:
            case PageState.HasProgram when !facts.AnswersItself:
                return null;

            case PageState.DatabaseStopped or PageState.ServerStopped:
                stopped = await StoppedAsync(project, facts, cause.State == PageState.DatabaseStopped, cancellationToken).ConfigureAwait(false);

                if (stopped is null)
                {
                    return null;
                }

                name = stopped.Title;
                break;
        }

        return cause.Remedy switch
        {
            PageRemedy.Prepare => new Found(name, null, await CanPrepareAsync(project, cancellationToken).ConfigureAwait(false) ? new SiteRemedy.Prepare() : null),
            PageRemedy.MakeTables => new Found(
                name, null, (await KindOfAsync(project, cancellationToken).ConfigureAwait(false))?.MakesTables == true ? new SiteRemedy.MakeTables() : null),
            PageRemedy.StartServer => new Found(
                name, null, stopped is null ? null : new SiteRemedy.Fix(new ProblemFix.StartOther(stopped.Subject, stopped.Title))),
            PageRemedy.TurnOnModule => await ModuleAsync(cause, name, facts, cancellationToken).ConfigureAwait(false),
            PageRemedy.UseVersion => await VersionAsync(project, cause, name, cancellationToken).ConfigureAwait(false),
            PageRemedy.CheckLogin => await SettingsAsync(project, name, login: true, cancellationToken).ConfigureAwait(false),
            PageRemedy.CheckPlace => await SettingsAsync(project, name, login: false, cancellationToken).ConfigureAwait(false),
            PageRemedy.OpenFolder => new Found(name ?? project.Location, null, new SiteRemedy.OpenFolder(project.Location)),
            _ => new Found(name, null, null),
        };
    }

    private async Task<bool> HasOneAsync(Project project, IReadOnlyList<string> files, CancellationToken cancellationToken)
    {
        var chosen = (await projects.GetConfigurationAsync(project.Id, cancellationToken).ConfigureAwait(false)).Value?
            .Values.GetValueOrDefault(ProjectSites.PublicFolderKey);

        foreach (var file in files)
        {
            // Of a folder the user chose only what is in it counts.
            var place = chosen is not { Length: > 0 } ? file : file.Contains('/') ? null : $"{chosen}/{file}";

            if (place is not null && await folder.HasFileAsync(project.Location, place, cancellationToken).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<InstalledService?> StoppedAsync(Project project, SiteFacts facts, bool isDatabase, CancellationToken cancellationToken)
    {
        // What only helps, as a mail catcher does, keeps no page from being made.
        var subjects = facts.Servers
            .Where(server => facts.Kinds.TryGetValue(server.Installation.PackageId, out var kind) &&
                (isDatabase ? kind == PackageType.DatabaseServer : kind is PackageType.WebServer or PackageType.Runtime))
            .ToList();

        // The one its settings lead to goes before the ones it was given: they need not be the same.
        if (isDatabase && (await KindOfAsync(project, cancellationToken).ConfigureAwait(false))?.Settings is { } file)
        {
            var servers = await databases.ServersAsync(cancellationToken).ConfigureAwait(false);

            if (ProjectDatabasePlace.On(file, await SaidAsync(project, file, cancellationToken).ConfigureAwait(false), servers) is { } own)
            {
                return servers.First(server => server.PackageId == own.Package && server.Version == own.Version).IsRunning
                    ? null
                    : await OfAsync(own.Package, own.Version, cancellationToken).ConfigureAwait(false);
            }
        }

        var reports = await services.StatusAsync(subjects, cancellationToken).ConfigureAwait(false);

        foreach (var (subject, report) in subjects.Zip(reports))
        {
            if (report is { IsDeclared: true, IsRunning: false })
            {
                return await OfAsync(subject.Installation.PackageId, subject.Installation.Version, cancellationToken).ConfigureAwait(false);
            }
        }

        return null;
    }

    private async Task<InstalledService?> OfAsync(PackageId package, string version, CancellationToken cancellationToken) =>
        (await installed.OfAsync(package, cancellationToken).ConfigureAwait(false)).FirstOrDefault(entry => entry.Record.Version == version);

    private async Task<bool> CanPrepareAsync(Project project, CancellationToken cancellationToken)
    {
        // What was seen when the page was opened may be the very thing that is wrong.
        preparation.Forget();
        var looked = await preparation.LookAsync(project.Id, cancellationToken).ConfigureAwait(false);

        return looked.CanPrepare || looked.Unseen.Any(need => need.CanBeBrought);
    }

    private async Task<Found?> ModuleAsync(PageCause cause, string? name, SiteFacts facts, CancellationToken cancellationToken)
    {
        if (name is null || facts.Servers.FirstOrDefault(server => server.Installation.PackageId == cause.Package) is not { } subject ||
            await OfAsync(subject.Installation.PackageId, subject.Installation.Version, cancellationToken).ConfigureAwait(false) is not { } runtime ||
            await modules.ReadAsync(subject.Installation, cancellationToken).ConfigureAwait(false) is not { } known)
        {
            return null;
        }

        var module = known.Modules.FirstOrDefault(entry => string.Equals(entry.Name, name, StringComparison.OrdinalIgnoreCase));
        var isOn = ModuleList.Parse(runtime.Subject.ConfigurationValues.GetValueOrDefault(known.Value)).Contains(name, StringComparer.OrdinalIgnoreCase);

        // It is on, so whatever is wrong is something else.
        return isOn || module is { IsSetByUser: true } ? null : new Found(
            name,
            runtime.Title,
            module is { IsPresent: true } or { Addition.Version: not null }
                ? new SiteRemedy.Fix(new ProblemFix.TurnOnModule(runtime.Subject, runtime.Title, module.Name, IsFetched: !module.IsPresent))
                : null);
    }

    private async Task<Found?> VersionAsync(Project project, PageCause cause, string? wanted, CancellationToken cancellationToken)
    {
        if ((await setup.RuntimesAsync(project.Id, cancellationToken).ConfigureAwait(false)).FirstOrDefault(entry => entry.PackageId == cause.Package) is not { } runtime ||
            wanted is null || !PackageVersion.TryParse(wanted, out _))
        {
            return null;
        }

        // The oldest that will do is the nearest to what the Project ran on until now.
        var fitting = runtime.Installed
            .Where(version => PackageVersion.Satisfies(version, wanted, maximum: null))
            .Select(version => PackageVersion.TryParse(version, out var parsed) ? (Text: version, Parsed: parsed) : default)
            .Where(version => version.Parsed is not null)
            .OrderBy(version => version.Parsed)
            .Select(version => version.Text)
            .FirstOrDefault();

        return new Found(
            $"{runtime.Name} {wanted}",
            $"{runtime.Name} {runtime.Version}".TrimEnd(),
            fitting is null ? new SiteRemedy.FindVersion(runtime.Name) : new SiteRemedy.UseVersion(runtime.PackageId, runtime.Name, fitting));
    }

    private async Task<Found?> SettingsAsync(Project project, string? name, bool login, CancellationToken cancellationToken)
    {
        if ((await KindOfAsync(project, cancellationToken).ConfigureAwait(false))?.Settings is not { } file)
        {
            return new Found(name, null, null);
        }

        var names = ProjectDatabasePlace.NamesOf(file, await SaidAsync(project, file, cancellationToken).ConfigureAwait(false), login);

        return new Found(
            name,
            names.Count == 0 ? file.File : $"{file.File}: {string.Join(", ", names)}",
            await folder.HasFileAsync(project.Location, file.File, cancellationToken).ConfigureAwait(false)
                ? new SiteRemedy.OpenSettings(Path.Combine(project.Location, file.File.Replace('/', Path.DirectorySeparatorChar)))
                : null);
    }

    private Task<IReadOnlyDictionary<string, string>> SaidAsync(Project project, ProjectSettingsFile file, CancellationToken cancellationToken) =>
        builder.ReadSettingsAsync(project.Location, file, [.. file.With.SelectMany(part => part.Values.Keys).Distinct()], cancellationToken);

    private async Task<ProjectTypeMarks?> KindOfAsync(Project project, CancellationToken cancellationToken) =>
        (await types.ReadAsync(cancellationToken).ConfigureAwait(false)).Value?.FirstOrDefault(type => type.Type == project.Type);

    /// <param name="Name">What the reason is about.</param>
    /// <param name="In">Where that is set, or what is there instead.</param>
    internal sealed record Found(string? Name, string? In, SiteRemedy? Remedy);
}
