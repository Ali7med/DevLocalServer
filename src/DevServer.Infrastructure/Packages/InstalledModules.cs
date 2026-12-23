using System.Diagnostics;
using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Infrastructure.Packages.Steps;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Packages;

/// <summary>Reads the folder the modules are in, and the user's part of the settings file.</summary>
internal sealed class InstalledModules : IPackageModules
{
    private readonly IDeclaredModuleSource _declared;
    private readonly ILogger<InstalledModules> _log;

    public InstalledModules(IDeclaredModuleSource declared, ILogger<InstalledModules> log)
    {
        _declared = declared;
        _log = log;
    }

    public Task<PackageModules?> ReadAsync(InstallationRecord record, CancellationToken cancellationToken = default) =>
        _declared.Modules(record) is { } modules
            ? Task.Run<PackageModules?>(() => Read(modules), cancellationToken)
            : Task.FromResult<PackageModules?>(null);

    private PackageModules Read(DeclaredModules modules)
    {
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        IReadOnlyList<string> byUser = [];

        try
        {
            foreach (var file in Directory.EnumerateFiles(modules.Folder, modules.Prefix + "*" + modules.Suffix))
            {
                files[Path.GetFileName(file)[modules.Prefix.Length..^modules.Suffix.Length]] = file;
            }

            if (modules.SettingsFile is { } settings && File.Exists(settings) && UserSection.Read(settings) is { } section)
            {
                byUser = ModuleLines.InUserSection(section, modules.Settings, modules.Prefix, modules.Suffix);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.LogWarning(ex, "The modules in {Folder} could not be read", modules.Folder);
        }

        var names = files.Keys
            .Concat(modules.Additions.Select(addition => addition.Name))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Where(name => ModuleList.IsName(name) && !modules.Hidden.Contains(name, StringComparer.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase);

        return new PackageModules(modules.Value,
        [
            .. names.Select(name =>
            {
                var addition = modules.Additions.FirstOrDefault(
                    candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));

                var file = files.GetValueOrDefault(name);

                return new PackageModule
                {
                    Name = name,
                    IsPresent = file is not null,
                    IsSetByUser = byUser.Contains(name, StringComparer.OrdinalIgnoreCase),
                    Addition = addition,
                    Version = addition is not null && file is not null ? VersionOf(file) : null,
                };
            }),
        ]);
    }

    private static string? VersionOf(string file)
    {
        try
        {
            return FileVersionInfo.GetVersionInfo(file).FileVersion;
        }
        catch (IOException)
        {
            return null;
        }
    }
}
