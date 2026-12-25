using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>
/// The parts of a Package that its settings file turns on one by one (CR-62).
/// </summary>
/// <remarks>
/// Which there are is read from the folder of each installation and not written here: it differs
/// between versions, and a user may add their own.
/// </remarks>
public sealed record ModulesDeclaration
{
    /// <summary>The value that holds the names that are on, separated by commas.</summary>
    public required string Value { get; init; }

    /// <summary>The template value that becomes one line for each of them.</summary>
    public required string Lines { get; init; }

    /// <summary>Where they are, inside the installation.</summary>
    public required string Folder { get; init; }

    /// <summary>What a file name has before and after the name.</summary>
    public required string Prefix { get; init; }

    public required string Suffix { get; init; }

    /// <summary>The setting that turns one on.</summary>
    public required string Setting { get; init; }

    /// <summary>The ones that are turned on with <see cref="CoreSetting"/> instead.</summary>
    public IReadOnlyList<string> Core { get; init; } = [];

    public string CoreSetting { get; init; } = string.Empty;

    /// <summary>
    /// Never offered: they need a program this catalog does not have, or are only for the
    /// vendor's own tests.
    /// </summary>
    public IReadOnlyList<string> Hidden { get; init; } = [];

    /// <summary>The name in a file name, or null for a file that is not one of them.</summary>
    internal string? NameOf(string path)
    {
        var file = Path.GetFileName(path);

        return file.Length > Prefix.Length + Suffix.Length &&
            file.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) &&
            file.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase)
                ? file[Prefix.Length..^Suffix.Length]
                : null;
    }
}

/// <summary>Works out which files an operation has to fetch for the modules that are on.</summary>
internal static class ModuleAdditions
{
    /// <summary>
    /// What the catalog can add to this version of a Package. Only what is made for its release
    /// line: a module of another line does not load.
    /// </summary>
    public static IEnumerable<PlannedAddition> For(PackageCatalog catalog, PackageDeclaration owner, string version)
    {
        if (owner.Modules is not { } modules)
        {
            yield break;
        }

        foreach (var addition in catalog.Declarations.Where(declaration => declaration.PartOf == owner.Id))
        {
            var target = TargetOf(addition);

            // Where nothing says so, it is made for the same lines as what it belongs to.
            if (target is null || modules.NameOf(target) is not { } name || (addition.Updates ?? owner.Updates) is not { } feed)
            {
                continue;
            }

            var newest = addition.Versions
                .Where(candidate =>
                    UpdateFeedReader.LineOf(feed, candidate.Version) == PackageVersion.LineOf(version, feed.Line))
                .OrderByDescending(candidate => PackageVersion.TryParse(candidate.Version, out var order) ? order.Value : default)
                .FirstOrDefault();

            if (newest is not null)
            {
                yield return new PlannedAddition
                {
                    Name = name,
                    PackageId = addition.Id,
                    Version = newest.Version,
                    ShownVersion = newest.Version[(PackageVersion.LineOf(newest.Version, feed.Line).Length + 1)..],
                    Target = target,
                    Entry = addition.Operations[OperationName.Install].OfType<PlaceArtifactStep>().First().Entry?

                        // Some put the files for every line into one archive, with the line in the name: 85 for 8.5.
                        .Replace("{lineDigits}", PackageVersion.LineOf(version, feed.Line).Replace(".", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal),
                    Artifact = new Core.Modules.PackageManager.DeclaredArtifact
                    {
                        Location = newest.Source,
                        AlternativeLocations = newest.Alternatives,
                        IntegrityReference = newest.Reference,
                    },
                };
            }
        }
    }

    /// <summary>The further archives one version of a Package is made of (CR-80).</summary>
    public static IEnumerable<PlannedAddition> PartsOf(PackageDeclaration owner, string version) =>
        (owner.Versions.FirstOrDefault(candidate => candidate.Version == version)?.Parts ?? []).Select(part => new PlannedAddition
        {
            Name = part.Name,
            PackageId = owner.Id,
            Version = version,
            ShownVersion = version,
            Target = string.Empty,
            IsPart = true,
            Artifact = new Core.Modules.PackageManager.DeclaredArtifact { Location = part.Source, IntegrityReference = part.Reference },
        });

    /// <summary>The steps with one more for each addition: after the archive, before the settings.</summary>
    public static IReadOnlyList<DeclaredStep> Insert(
        IReadOnlyList<DeclaredStep> steps, IReadOnlyList<PlannedAddition> additions)
    {
        if (additions.Count == 0)
        {
            return steps;
        }

        var after = 0;

        for (var index = 0; index < steps.Count; index++)
        {
            if (StepResolver.NeedsArtifact(steps[index].Kind))
            {
                after = index + 1;
            }
        }

        return
        [
            .. steps.Take(after),
            .. additions.Select<PlannedAddition, DeclaredStep>(addition => addition.IsPart
                ? (steps.OfType<ExtractArchiveStep>().FirstOrDefault() ?? new ExtractArchiveStep()) with { Addition = addition.Artifact.IntegrityReference }
                : new PlaceArtifactStep
                {
                    Target = addition.Target,
                    Entry = addition.Entry,
                    Addition = addition.Artifact.IntegrityReference,
                }),
            .. steps.Skip(after),
        ];
    }

    internal static string? TargetOf(PackageDeclaration addition) =>
        addition.Operations.GetValueOrDefault(OperationName.Install)?.OfType<PlaceArtifactStep>().FirstOrDefault()?.Target;
}

/// <summary>Reads which modules a Package has out of the catalog.</summary>
public sealed class DeclaredModuleSource : IDeclaredModuleSource
{
    private readonly PackageCatalogProvider _provider;

    public DeclaredModuleSource(PackageCatalogProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);

        _provider = provider;
    }

    public DeclaredModules? Modules(InstallationRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (!_provider.IsLoaded ||
            _provider.Current.Find(record.PackageId).Value is not { Modules: { } modules } declaration)
        {
            return null;
        }

        var settings = declaration.Operations.Values
            .SelectMany(steps => steps)
            .OfType<RenderTemplateStep>()
            .FirstOrDefault(step => step.Values.ContainsKey(modules.Lines))?.Target;

        var available = ModuleAdditions.For(_provider.Current, declaration, record.Version).ToArray();

        return new DeclaredModules
        {
            Value = modules.Value,
            Folder = Path.Combine(record.InstallRoot, modules.Folder),
            Prefix = modules.Prefix,
            Suffix = modules.Suffix,
            Settings = [.. new[] { modules.Setting, modules.CoreSetting }.Where(setting => setting.Length > 0)],
            SettingsFile = settings is null
                ? null
                : Path.Combine(
                    record.InstallRoot,
                    settings.Replace(DeclaredSiteSource.RootPrefix, string.Empty, StringComparison.Ordinal)),
            Hidden = modules.Hidden,
            Additions = [.. _provider.Current.Declarations
                .Where(addition => addition.PartOf == declaration.Id)
                .Select(addition => (Addition: addition, Name: modules.NameOf(ModuleAdditions.TargetOf(addition) ?? string.Empty)))
                .Where(entry => entry.Name is not null)
                .Select(entry => new DeclaredAddition(
                    entry.Name!,
                    entry.Addition.Name,
                    available.FirstOrDefault(candidate => candidate.Name == entry.Name)?.ShownVersion,
                    entry.Addition.IsPersonal))],
        };
    }
}
