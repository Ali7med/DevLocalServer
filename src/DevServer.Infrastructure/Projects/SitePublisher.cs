using System.Globalization;
using System.IO;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Packages.Steps;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Projects;

/// <summary>Writes every site of a web server to the one file its settings read (CR-53).</summary>
internal sealed class SitePublisher : ISitePublisher, ISiteReader
{
    private const string FirstPage = "index.*";

    private const string Heading =
        "# Written by DevServer each time this web server starts. Changes made here are lost.\n";

    private readonly IDeclarationSource _templates;
    private readonly ILocalHttps _https;
    private readonly IPortProbe _ports;
    private readonly ILogger<SitePublisher> _log;

    public SitePublisher(IDeclarationSource templates, ILocalHttps https, IPortProbe ports, ILogger<SitePublisher> log)
    {
        _templates = templates;
        _https = https;
        _ports = ports;
        _log = log;
    }

    /// <inheritdoc />
    public async Task<OperationResult<bool>> PublishAsync(
        DeclaredSites declared,
        IReadOnlyList<ProjectSite> sites,
        bool running,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(declared);
        ArgumentNullException.ThrowIfNull(sites);

        var problems = new List<Problem>();

        try
        {
            if (sites.Count > 0 && !await IsIncludedAsync(declared, cancellationToken).ConfigureAwait(false))
            {
                problems.Add(Problem.Warning(ProblemCodes.SitesNotIncluded, declared.IncludedBy));
            }

            var usable = new List<(ProjectSite Site, string Folder)>();

            foreach (var site in sites)
            {
                if (site.AppPort is not null && declared.AppTemplate is null)
                {
                    problems.Add(Problem.Warning(ProblemCodes.SiteAppNotServed, site.ProjectName));
                    continue;
                }

                if (FolderOf(site, declared) is not { } folder)
                {
                    _log.LogWarning("Project {Project} is not served: its folder cannot be used", site.ProjectName);
                    problems.Add(Problem.Warning(ProblemCodes.SiteFolderUnusable, site.ProjectName, site.Location));
                    continue;
                }

                usable.Add((site, folder));
            }

            var certified = usable.Count == 0
                ? OperationResult<bool?>.Success(null)
                : await CertifyAsync(declared, [.. usable.SelectMany(entry => entry.Site.Aliases.Prepend(entry.Site.Host))], running, cancellationToken)
                    .ConfigureAwait(false);

            problems.AddRange(certified.Problems);

            var templates = new List<(string Name, bool Once)> { (declared.Template, false) };

            if (certified.Value is not null)
            {
                templates.Add((declared.SecureTemplate!, false));

                if (declared.SecureServerTemplate is { } once)
                {
                    templates.Insert(0, (once, true));
                }
            }

            var content = new StringBuilder(Heading);

            foreach (var (usual, once) in templates)
            {
                foreach (var (site, folder) in once ? usable.Take(1) : usable)
                {
                    var name = once ? usual : TemplateOf(declared, site, usual);

                    if (await _templates.ReadTemplateAsync(name, cancellationToken).ConfigureAwait(false) is not { } template)
                    {
                        return OperationResult<bool>.Failure(Problem.Error(ProblemCodes.SitesNotWritten, name));
                    }

                    if (!TemplateRenderer.TryRender(template, Values(declared, site, folder), out var rendered, out var unresolved))
                    {
                        return OperationResult<bool>.Failure(Problem.Error(
                            ProblemCodes.SitesNotWritten, name, string.Join(", ", unresolved)));
                    }

                    content.Append('\n').Append(rendered);
                }
            }

            // Last, because some servers take the first one whose name fits.
            foreach (var name in new[] { declared.UnknownTemplate, certified.Value is null ? null : declared.SecureUnknownTemplate }.OfType<string>())
            {
                if (await UnknownAsync(declared, name, cancellationToken).ConfigureAwait(false) is not { } refusal)
                {
                    return OperationResult<bool>.Failure(Problem.Error(ProblemCodes.SitesNotWritten, name));
                }

                content.Append('\n').Append(refusal);
            }

            var text = content.ToString();
            var changed = certified.Value == true || !File.Exists(declared.File) ||
                await File.ReadAllTextAsync(declared.File, cancellationToken).ConfigureAwait(false) != text;

            if (changed &&
                await TemplateRenderer
                    .WriteAtomicallyAsync(declared.File, text, declared.Template, _log, cancellationToken)
                    .ConfigureAwait(false) is { } refused)
            {
                return OperationResult<bool>.Failure(Problem.Error(ProblemCodes.SitesNotWritten, declared.File, refused.Detail));
            }

            var folders = await WriteFoldersAsync(declared, usable, cancellationToken).ConfigureAwait(false);

            if (!folders.IsSuccess)
            {
                return folders;
            }

            changed |= folders.Value;

            return problems.Count > 0
                ? OperationResult<bool>.SuccessWithProblems(changed, [.. problems])
                : OperationResult<bool>.Success(changed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogError(ex, "The sites in {File} could not be written", declared.File);
            return OperationResult<bool>.Failure(Problem.Error(ProblemCodes.SitesNotWritten, declared.File, ex.GetType().Name));
        }
    }

    /// <inheritdoc />
    public bool ServesFolders(DeclaredSites declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        try
        {
            return declared.FoldersFile is { } file && File.Exists(declared.IncludedBy) &&
                Mentions(File.ReadAllText(declared.IncludedBy), file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// The pages that also have a folder under the web server's own address. Written even when there
    /// are none, because the settings that read the file expect it.
    /// </summary>
    private async Task<OperationResult<bool>> WriteFoldersAsync(
        DeclaredSites declared,
        IReadOnlyList<(ProjectSite Site, string Folder)> usable,
        CancellationToken cancellationToken)
    {
        if (declared is not { FolderTemplate: { } name, FoldersFile: { } file })
        {
            return OperationResult<bool>.Success(false);
        }

        if (await _templates.ReadTemplateAsync(name, cancellationToken).ConfigureAwait(false) is not { } template)
        {
            return OperationResult<bool>.Failure(Problem.Error(ProblemCodes.SitesNotWritten, name));
        }

        var content = new StringBuilder(Heading);

        foreach (var (site, folder) in usable.Where(entry => entry.Site.Path is not null))
        {
            if (!TemplateRenderer.TryRender(template, Values(declared, site, folder), out var rendered, out var unresolved))
            {
                return OperationResult<bool>.Failure(Problem.Error(
                    ProblemCodes.SitesNotWritten, name, string.Join(", ", unresolved)));
            }

            content.Append('\n').Append(rendered);
        }

        var text = content.ToString();

        if (File.Exists(file) && await File.ReadAllTextAsync(file, cancellationToken).ConfigureAwait(false) == text)
        {
            return OperationResult<bool>.Success(false);
        }

        return await TemplateRenderer
            .WriteAtomicallyAsync(file, text, name, _log, cancellationToken)
            .ConfigureAwait(false) is { } refused
                ? OperationResult<bool>.Failure(Problem.Error(ProblemCodes.SitesNotWritten, file, refused.Detail))
                : OperationResult<bool>.Success(true);
    }

    /// <inheritdoc />
    public async Task<bool> ServesAsync(
        DeclaredSites declared,
        ProjectSite site,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(declared);
        ArgumentNullException.ThrowIfNull(site);

        try
        {
            return File.Exists(declared.File) &&
                FolderOf(site, declared) is { } folder &&
                await _templates.ReadTemplateAsync(TemplateOf(declared, site, declared.Template), cancellationToken).ConfigureAwait(false) is { } template &&
                TemplateRenderer.TryRender(template, Values(declared, site, folder), out var rendered, out _) &&
                (await File.ReadAllTextAsync(declared.File, cancellationToken).ConfigureAwait(false))
                    .Contains(rendered, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <inheritdoc />
    public async Task<bool> RefusesUnknownNamesAsync(DeclaredSites declared, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(declared);

        try
        {
            return declared.UnknownTemplate is { } name &&
                File.Exists(declared.File) &&
                await IsIncludedAsync(declared, cancellationToken).ConfigureAwait(false) &&
                await UnknownAsync(declared, name, cancellationToken).ConfigureAwait(false) is { } refusal &&
                (await File.ReadAllTextAsync(declared.File, cancellationToken).ConfigureAwait(false))
                    .Contains(refusal, StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>What refuses every other name, or null when it cannot be written.</summary>
    private async Task<string?> UnknownAsync(DeclaredSites declared, string name, CancellationToken cancellationToken) =>
        await _templates.ReadTemplateAsync(name, cancellationToken).ConfigureAwait(false) is { } template &&
        TemplateRenderer.TryRender(template, Values(declared), out var rendered, out _)
            ? rendered
            : null;

    /// <inheritdoc />
    public bool ServesSecurely(DeclaredSites declared)
    {
        ArgumentNullException.ThrowIfNull(declared);

        try
        {
            return _https.IsOn && File.Exists(declared.File) && Mentions(File.ReadAllText(declared.File), CertificateOf(declared));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Null when the sites are served without HTTPS, otherwise whether the certificate is new.
    /// HTTPS that cannot be had is reported and never costs the Projects their plain address.
    /// </summary>
    private async Task<OperationResult<bool?>> CertifyAsync(
        DeclaredSites declared,
        IReadOnlyCollection<string> hosts,
        bool running,
        CancellationToken cancellationToken)
    {
        if (declared is not { SecurePort: { } port, SecureTemplate: not null } || !_https.IsOn)
        {
            return OperationResult<bool?>.Success(null);
        }

        if (!(running && ServesSecurely(declared)) &&
            await _ports.IsInUseAsync(port, cancellationToken).ConfigureAwait(false))
        {
            var holder = await _ports.DescribeListenerAsync(port, cancellationToken).ConfigureAwait(false);

            return OperationResult<bool?>.SuccessWithProblems(
                null, Problem.Warning(ProblemCodes.SitesSecurePortInUse, detail: $"{port}: {holder}"));
        }

        var certified = await _https
            .CertifyAsync(CertificateOf(declared), KeyOf(declared), hosts, cancellationToken)
            .ConfigureAwait(false);

        return certified.IsSuccess
            ? OperationResult<bool?>.Success(certified.Value)
            : OperationResult<bool?>.SuccessWithProblems(
                null, [.. certified.Problems.Select(problem => problem with { Severity = ProblemSeverity.Warning })]);
    }

    private static Dictionary<string, string> Values(DeclaredSites declared, ProjectSite site, string folder) =>
        new(Values(declared), StringComparer.Ordinal)
        {
            ["host"] = site.Host,
            ["hosts"] = string.Join(' ', site.Aliases.Prepend(site.Host)),
            ["path"] = site.Path ?? string.Empty,
            ["documentRoot"] = Forward(folder),
            ["runtimeAddress"] = site.RuntimeAddress,
            ["appHost"] = site.AppIsOnIpv6 ? "[::1]" : "127.0.0.1",
            ["appPort"] = site.AppPort?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
        };

    /// <summary>What is the same for every site.</summary>
    private static Dictionary<string, string> Values(DeclaredSites declared) =>
        new(StringComparer.Ordinal)
        {
            ["root"] = Forward(declared.InstallRoot),
            ["port"] = declared.Port.ToString(CultureInfo.InvariantCulture),
            ["securePort"] = declared.SecurePort?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            ["certificate"] = Forward(CertificateOf(declared)),
            ["certificateKey"] = Forward(KeyOf(declared)),
        };

    private static string CertificateOf(DeclaredSites declared) => Path.ChangeExtension(declared.File, ".crt");

    private static string KeyOf(DeclaredSites declared) => Path.ChangeExtension(declared.File, ".key");

    private static bool Mentions(string settings, string file) =>
        settings.Contains(Forward(file), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the web server reads the file. An installation made before sites existed does not,
    /// and would go on answering with its one folder and no error.
    /// </summary>
    private static async Task<bool> IsIncludedAsync(DeclaredSites declared, CancellationToken cancellationToken) =>
        File.Exists(declared.IncludedBy) &&
        Mentions(await File.ReadAllTextAsync(declared.IncludedBy, cancellationToken).ConfigureAwait(false), declared.File);

    /// <summary>The folder that is given out. A program of the Project's own gives out what it likes.</summary>
    private static string? FolderOf(ProjectSite site, DeclaredSites declared) =>
        site.AppPort is null ? PublishedFolder(site, declared.PublicFolders) : site.Location;

    private static string TemplateOf(DeclaredSites declared, ProjectSite site, string usual) =>
        site.AppPort is null ? usual
        : usual == declared.SecureTemplate ? declared.SecureAppTemplate ?? usual
        : declared.AppTemplate ?? usual;

    /// <summary>
    /// The folder to publish, or null when it is missing or its name cannot be written: one name
    /// the web server misreads would stop it, and every other Project with it.
    /// </summary>
    private static string? PublishedFolder(ProjectSite site, IReadOnlyList<string> publicFolders)
    {
        var project = Path.GetFullPath(site.Location);
        var folder = project;

        if (!string.IsNullOrWhiteSpace(site.PublicFolder))
        {
            folder = Path.GetFullPath(Path.Combine(project, site.PublicFolder.Trim()));

            var inside = Path.TrimEndingDirectorySeparator(folder) == Path.TrimEndingDirectorySeparator(project) ||
                folder.StartsWith(Path.TrimEndingDirectorySeparator(project) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

            if (!inside)
            {
                return null;
            }
        }
        else if (!HasFirstPage(project))
        {
            folder = publicFolders.Select(name => Path.Combine(project, name)).FirstOrDefault(HasFirstPage) ?? project;
        }

        return Directory.Exists(folder) && !folder.Contains('$') ? folder : null;
    }

    private static bool HasFirstPage(string folder) =>
        Directory.Exists(folder) && Directory.EnumerateFiles(folder, FirstPage).Any();

    private static string Forward(string path) =>
        Path.TrimEndingDirectorySeparator(path).Replace('\\', '/');
}
