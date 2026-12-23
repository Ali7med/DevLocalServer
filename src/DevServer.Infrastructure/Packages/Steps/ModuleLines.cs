using System.IO;
using System.Text;
using DevServer.Core.Abstractions;

namespace DevServer.Infrastructure.Packages.Steps;

/// <summary>Writes the lines that turn modules on, and reads the ones the user wrote (CR-62).</summary>
internal static class ModuleLines
{
    /// <summary>
    /// One line for each name whose file is there. A line for a missing one makes the program
    /// complain at every start, and a second line for one the user already turned on does too.
    /// </summary>
    internal static string Compose(
        string names,
        IReadOnlyDictionary<string, string> parameters,
        byte[]? userSection)
    {
        string Parameter(string name) => parameters.GetValueOrDefault(StepParameters.ModulesPrefix + name, string.Empty);

        var (folder, prefix, suffix) = (Parameter("folder"), Parameter("prefix"), Parameter("suffix"));
        var (setting, coreSetting) = (Parameter("setting"), Parameter("coreSetting"));
        var core = ModuleList.Parse(Parameter("core"));

        var byUser = userSection is null ? [] : InUserSection(userSection, [setting, coreSetting], prefix, suffix);

        return string.Join('\n', ModuleList.Parse(names)
            .Where(name => !byUser.Contains(name, StringComparer.OrdinalIgnoreCase))
            .Where(name => File.Exists(Path.Combine(folder, prefix + name + suffix)))
            .Select(name => $"{(core.Contains(name, StringComparer.OrdinalIgnoreCase) ? coreSetting : setting)}={name}"));
    }

    /// <summary>The names the user turned on below the dividing line, by name or by file.</summary>
    internal static IReadOnlyList<string> InUserSection(
        byte[] section, IReadOnlyList<string> settings, string prefix, string suffix)
    {
        var names = new List<string>();

        foreach (var line in Encoding.UTF8.GetString(section).Split('\n'))
        {
            var equals = line.IndexOf('=');

            if (equals < 0 || !settings.Contains(line[..equals].Trim(), StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            // A comment may follow the value.
            var value = line[(equals + 1)..].Split(';')[0].Trim().Trim('"', '\'');
            var name = value[(value.LastIndexOfAny(['/', '\\']) + 1)..];

            if (name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                name = name[..^suffix.Length];
            }

            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                name = name[prefix.Length..];
            }

            if (ModuleList.IsName(name))
            {
                names.Add(name);
            }
        }

        return names;
    }
}
