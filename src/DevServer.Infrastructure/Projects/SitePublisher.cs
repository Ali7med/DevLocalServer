using System.IO;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Packages.Steps;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Projects;

/// <summary>Writes every site of a web server to the one file its settings read (CR-53).</summary>
internal sealed class SitePublisher : ISitePublisher
{
    private const string FirstPage = "index.*";

    private readonly IDeclarationSource _templates;
    private readonly ILogger<SitePublisher> _log;

    public SitePublisher(IDeclarationSource templates, ILogger<SitePublisher> log)
    {
        _templates = templates;
        _log = log;
    }

    /// <inheritdoc />
    public async Task<OperationResult<bool>> PublishAsync(
        DeclaredSites declared,
        IReadOnlyList<ProjectSite> sites,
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

            var template = await _templates.ReadTemplateAsync(declared.Template, cancellationToken).ConfigureAwait(false);

            if (template is null)
            {
                return OperationResult<bool>.Failure(Problem.Error(ProblemCodes.SitesNotWritten, declared.Template));
            }

            var content = new StringBuilder("# Written by DevServer each time this web server starts. Changes made here are lost.\n");

            foreach (var site in sites)
            {
                if (PublishedFolder(site, declared.PublicFolders) is not { } folder)
                {
                    _log.LogWarning("Project {Project} is not served: its folder cannot be used", site.ProjectName);
                    problems.Add(Problem.Warning(ProblemCodes.SiteFolderUnusable, site.ProjectName, site.Location));
                    continue;
                }

                var values = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["root"] = Forward(declared.InstallRoot),
                    ["port"] = declared.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    ["host"] = site.Host,
                    ["documentRoot"] = Forward(folder),
                    ["runtimeAddress"] = site.RuntimeAddress,
                };

                if (!TemplateRenderer.TryRender(template, values, out var rendered, out var unresolved))
                {
                    return OperationResult<bool>.Failure(Problem.Error(
                        ProblemCodes.SitesNotWritten, declared.Template, string.Join(", ", unresolved)));
                }

                content.Append('\n').Append(rendered);
            }

            var text = content.ToString();
            var changed = !File.Exists(declared.File) ||
                await File.ReadAllTextAsync(declared.File, cancellationToken).ConfigureAwait(false) != text;

            if (changed &&
                await TemplateRenderer
                    .WriteAtomicallyAsync(declared.File, text, declared.Template, _log, cancellationToken)
                    .ConfigureAwait(false) is { } refused)
            {
                return OperationResult<bool>.Failure(Problem.Error(ProblemCodes.SitesNotWritten, declared.File, refused.Detail));
            }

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

    /// <summary>
    /// Whether the web server reads the file. An installation made before sites existed does not,
    /// and would go on answering with its one folder and no error.
    /// </summary>
    private static async Task<bool> IsIncludedAsync(DeclaredSites declared, CancellationToken cancellationToken) =>
        File.Exists(declared.IncludedBy) &&
        (await File.ReadAllTextAsync(declared.IncludedBy, cancellationToken).ConfigureAwait(false))
            .Contains(Forward(declared.File), StringComparison.OrdinalIgnoreCase);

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
