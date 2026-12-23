using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Core.Capabilities;

/// <summary>Works out what a Project's settings file should say.</summary>
internal static partial class ProjectSettingsValues
{
    /// <param name="always">Written whatever the Project uses.</param>
    /// <param name="known">The name, the address, and the database when there is one.</param>
    /// <param name="packages">What the Project uses, each with its own values.</param>
    public static IReadOnlyDictionary<string, string> Of(
        ProjectSettingsFile file,
        IReadOnlyDictionary<string, string> always,
        IReadOnlyDictionary<string, string> known,
        IReadOnlyList<(PackageId Package, IReadOnlyDictionary<string, string> Values)> packages)
    {
        var written = new Dictionary<string, string>(StringComparer.Ordinal);

        Write(always, known);

        foreach (var (package, own) in packages)
        {
            var all = new Dictionary<string, string>(own, StringComparer.Ordinal);

            foreach (var (name, value) in known)
            {
                all[name] = value;
            }

            foreach (var settings in file.With.Where(settings => settings.Packages.Contains(package)))
            {
                Write(settings.Values, all);
            }
        }

        return written;

        void Write(IReadOnlyDictionary<string, string> declared, IReadOnlyDictionary<string, string> values)
        {
            foreach (var (name, text) in declared)
            {
                // One it cannot fill in is left as the file has it, rather than written half done.
                var complete = true;
                var filled = Placeholder().Replace(text, match =>
                {
                    if (values.TryGetValue(match.Groups[1].Value, out var value))
                    {
                        return value;
                    }

                    complete = false;
                    return string.Empty;
                });

                if (complete)
                {
                    written[name] = filled;
                }
            }
        }
    }

    /// <summary>The databases a Project's settings name, where this application would write one.</summary>
    public static async Task<IReadOnlyList<string>> DatabasesAsync(
        IProjectBuilder builder,
        string folder,
        ProjectSettingsFile file,
        CancellationToken cancellationToken)
    {
        var places = file.With
            .SelectMany(part => part.Values)
            .Where(value => value.Value.Contains(DeclaredDatabaseServer.DatabasePlaceholder, StringComparison.Ordinal))
            .Distinct()
            .ToList();
        var said = await builder
            .ReadSettingsAsync(folder, file, [.. places.Select(place => place.Key).Distinct()], cancellationToken)
            .ConfigureAwait(false);

        return [.. places
            .Select(place => said.GetValueOrDefault(place.Key) is { } value ? SettingsTemplate.DatabaseIn(place.Value, value) : null)
            .OfType<string>()];
    }

    [GeneratedRegex(@"\{(\w+)\}")]
    private static partial Regex Placeholder();
}
