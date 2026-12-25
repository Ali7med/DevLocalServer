using System.Collections.Concurrent;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Packages.Declarations;

/// <summary>Reads <c>OutsideServers.json</c>, and finds what it describes among the services of Windows (CR-107).</summary>
public sealed class DeclaredOutsideServers : IOutsideServers
{
    private const string Instance = "instance";

    private readonly IDeclarationSource _content;
    private readonly IWindowsServices _windows;
    private readonly ILogger<DeclaredOutsideServers> _log;
    private readonly string _programs;

    /// <summary>What was on a list, by the name it has here. Whoever holds a server has it from there.</summary>
    private readonly ConcurrentDictionary<string, string> _known = new(StringComparer.OrdinalIgnoreCase);

    private IReadOnlyList<Kind>? _kinds;

    public DeclaredOutsideServers(IDeclarationSource content, IWindowsServices windows, ILogger<DeclaredOutsideServers> log)
        : this(content, windows, log, System.Environment.GetFolderPath(System.Environment.SpecialFolder.ProgramFiles))
    {
    }

    internal DeclaredOutsideServers(IDeclarationSource content, IWindowsServices windows, ILogger<DeclaredOutsideServers> log, string programs)
    {
        _content = content;
        _windows = windows;
        _log = log;
        _programs = programs;
    }

    /// <inheritdoc />
    public async Task<IReadOnlyList<InstalledService>> ListAsync(CancellationToken cancellationToken = default)
    {
        _kinds ??= Parse(await _content.ReadOutsideServersAsync(cancellationToken).ConfigureAwait(false));

        var found = new List<InstalledService>();

        foreach (var kind in _kinds)
        {
            foreach (var service in _windows.Named(kind.Service))
            {
                var entry = Of(kind, service, kind.Service.Match(service.Name).Groups[Instance] is { Success: true } instance ? instance.Value : null);
                _known[ServiceName.Derive(entry.Record.PackageId, entry.Record.Version).Value] = service.Name;
                found.Add(entry);
            }
        }

        return found;
    }

    /// <inheritdoc />
    public string? ServiceOf(ServiceName name) => name.Value is { } value ? _known.GetValueOrDefault(value) : null;

    /// <summary>How to work with what is in one of them, or null for a record that is of none.</summary>
    /// <param name="connection">Who signs in instead of the user of Windows, or null (CR-109).</param>
    internal DeclaredDatabaseServer? Databases(InstallationRecord record, DatabaseConnection? connection = null)
    {
        if (record.Outside is not { } outside || _kinds?.FirstOrDefault(kind => kind.Id == record.PackageId) is not { } kind)
        {
            return null;
        }

        // One that is somewhere else than its installer puts it is on the search path.
        return Describe(
            kind, ProgramOf(kind) ?? Path.GetFileName(kind.Programs[0]), outside.Address, connection, kind.Databases.Arguments!,
            kind.Account.Replace("{service}", outside.Service, StringComparison.Ordinal));
    }

    /// <summary>The same for one the user added, or null when it is of another kind or its programs are not here (CR-109).</summary>
    internal DeclaredDatabaseServer? Databases(DatabaseConnection connection)
    {
        if (_kinds?.FirstOrDefault(kind => kind.Id == connection.PackageId) is not { Databases.Connect: { Address: { } form } connect } kind ||
            ProgramOf(kind) is not { } program)
        {
            return null;
        }

        var port = connection.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var isNamed = connection.Port == 0;
        var address = isNamed ? connection.Host
            : form.Replace("{host}", connection.Host, StringComparison.Ordinal).Replace("{port}", port, StringComparison.Ordinal);
        var isShared = connection.Folder.Length > 0;

        return Describe(
            kind, program, address, connection, DatabaseConnectDeclaration.Changed(kind.Databases.Arguments!, connect.Elsewhere), isShared ? null : connect.Account) with
        {
            Address = isNamed ? connection.Host : $"{connection.Host}:{port}",
            Host = connection.Host,
            Port = connection.Port,
            Exchange = isShared ? connection.Folder : null,
        };
    }

    /// <summary>The kinds one can be added of. Known once a list was asked for.</summary>
    internal IReadOnlyList<DatabaseKind> Kinds() =>
    [
        .. (_kinds ?? []).Where(kind => kind.Databases.Connect?.Address is not null).Select(kind => new DatabaseKind(
            kind.Id, kind.Name, kind.Databases.Connect!.Port, string.Empty)
        {
            IsOutside = true,
            IsInstalled = ProgramOf(kind) is not null,
            Programs = kind.Databases.Connect.Programs ?? string.Empty,
        }),
    ];

    /// <summary>
    /// Its own programs come in a folder with the version of the program in it, and the newest reads what every one writes.
    /// Null when there is none, there and on the search path.
    /// </summary>
    private string? ProgramOf(Kind kind) =>
        kind.Programs.Select(place => Path.Combine(_programs, place.Replace('/', Path.DirectorySeparatorChar))).FirstOrDefault(File.Exists)
            ?? (System.Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
                .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(Path.IsPathFullyQualified)
                .Select(folder => Path.Combine(folder, Path.GetFileName(kind.Programs[0])))
                .FirstOrDefault(File.Exists);

    private static DeclaredDatabaseServer Describe(
        Kind kind, string program, string address, DatabaseConnection? connection, IReadOnlyList<string> arguments, string? account)
    {
        var databases = kind.Databases;
        var connect = connection is { User.Length: > 0 } ? databases.Connect : null;

        DatabaseCommand Command(string text) => new(
            program,
            [
                .. (connect?.Changed(arguments) ?? arguments).Select(argument => argument
                    .Replace("{server}", address, StringComparison.Ordinal)
                    .Replace(DeclaredDatabaseSource.UserPlaceholder, connection?.User, StringComparison.Ordinal)),
                text,
            ]);

        return new DeclaredDatabaseServer
        {
            // Windows says who is asking, and there is no name and no password to give, unless the user gave them.
            User = connect is null ? string.Empty : connection!.User,
            Environment = connect?.With(new Dictionary<string, string>(StringComparer.Ordinal), connection!.Password) ?? new Dictionary<string, string>(StringComparer.Ordinal),
            Port = 0,
            Address = address,
            Account = account,
            Own = databases.Own ?? [],
            List = Command(databases.List!),
            Create = Command(databases.Create!),
            Remove = Command(databases.Remove!),
            Save = Command(databases.Save!),
            Load = Command(databases.Load!),
            Content = databases.Content is { } content ? Command(content) : null,
            Format = databases.Format is { Extension: { Length: > 0 } extension, Begins: { Count: > 0 } begins } ? new DatabaseFormat(extension, begins) : null,
        };
    }

    private static InstalledService Of(Kind kind, WindowsService service, string? instance)
    {
        var record = new InstallationRecord
        {
            PackageId = kind.Id,

            // One of them is told from another by its name. The version of the program changes under it.
            Version = instance ?? service.Name,
            InstallRoot = Path.GetDirectoryName(service.Program) ?? string.Empty,
            DeclarationRevision = string.Empty,
            InstalledAt = DateTimeOffset.UnixEpoch,
            CreatedPaths = [],
            Outside = new OutsideServer(
                service.Name, instance is null ? kind.UsualAddress : kind.Address.Replace($"{{{Instance}}}", instance, StringComparison.Ordinal)),
        };

        return new InstalledService
        {
            Subject = new Core.Modules.ServiceManager.ServiceSubject
            {
                Installation = record,
                ConfigurationValues = new Dictionary<string, string>(StringComparer.Ordinal) { ["server"] = record.Outside.Address },
            },
            Settings = OperationResult<PackageConfiguration>.Success(new PackageConfiguration
            {
                PackageId = kind.Id, Version = record.Version, DeclarationRevision = string.Empty, Values = new Dictionary<string, string>(StringComparer.Ordinal),
            }),
            Package = new PackageSummary { PackageId = kind.Id, Name = kind.Name, Type = PackageType.DatabaseServer, Revision = string.Empty, Versions = [] },
        };
    }

    private IReadOnlyList<Kind> Parse(string? text)
    {
        try
        {
            return [.. (text is null ? null : JsonSerializer.Deserialize<Document>(text, JsonSerializerOptions.Web))?.Servers?.Select(Read) ?? []];
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            // Then there are none to show, and everything else goes on.
            _log.LogError(ex, "OutsideServers.json could not be read");
            return [];
        }
    }

    internal static Kind Read(Entry entry)
    {
        if (!PackageId.TryCreate(entry.Id, out var id) || entry.Name is not { Length: > 0 } name || entry.Service is not { Length: > 0 } service ||
            entry.UsualService is not { Length: > 0 } usual || entry.Address is not { Length: > 0 } address || entry.UsualAddress is not { Length: > 0 } usualAddress ||
            entry.Program is not { Count: > 0 } programs || programs.Any(place => Path.IsPathRooted(place) || place.Contains("..", StringComparison.Ordinal)) ||
            entry.Databases is not { Arguments.Count: > 0, List.Length: > 0, Create.Length: > 0, Remove.Length: > 0, Save.Length: > 0, Load.Length: > 0 } databases ||
            new[] { databases.Create, databases.Remove, databases.Save, databases.Load }.Any(
                command => !command!.Contains(DeclaredDatabaseServer.DatabasePlaceholder, StringComparison.Ordinal)))
        {
            throw new ArgumentException($"A server without what is needed to use it: {entry.Id}");
        }

        return new Kind(
            id.Value, name, new Regex($"{service}|^{Regex.Escape(usual)}$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant),
            address, usualAddress, entry.Account ?? string.Empty, programs, databases);
    }

    internal sealed record Kind(
        PackageId Id, string Name, Regex Service, string Address, string UsualAddress, string Account, IReadOnlyList<string> Programs, Work Databases);

    internal sealed record Document(IReadOnlyList<Entry>? Servers);

    internal sealed record Entry(
        string? Id, string? Name, string? Service, string? Address, string? UsualService, string? UsualAddress, string? Account,
        IReadOnlyList<string>? Program, Work? Databases);

    internal sealed record Work(
        IReadOnlyList<string>? Own, IReadOnlyList<string>? Arguments, string? List, string? Create, string? Remove, string? Save, string? Load,
        string? Content, FileKind? Format, DatabaseConnectDeclaration? Connect = null);

    internal sealed record FileKind(string? Extension, IReadOnlyList<string>? Begins);
}
