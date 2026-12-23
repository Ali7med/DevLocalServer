using System.Globalization;
using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>The <c>databases</c> part of a declaration (`17` §3.12, CR-65).</summary>
public sealed record DatabasesDeclaration
{
    public required string User { get; init; }

    public IReadOnlyList<string> Own { get; init; } = [];

    public IReadOnlyDictionary<string, string> Environment { get; init; } =
        new Dictionary<string, string>(StringComparer.Ordinal);

    public required DatabaseProgram List { get; init; }

    public required DatabaseProgram Create { get; init; }

    public required DatabaseProgram Remove { get; init; }

    public required DatabaseProgram Save { get; init; }

    public required DatabaseProgram Load { get; init; }

    /// <summary>Those that work on one database, and so have to say where its name goes.</summary>
    internal IReadOnlyList<DatabaseProgram> OfOne => [Create, Remove, Save, Load];
}

/// <param name="Executable">Relative to the installation.</param>
/// <param name="Arguments">With <c>{port}</c> and <c>{database}</c>.</param>
public sealed record DatabaseProgram(string Executable, IReadOnlyList<string> Arguments);

/// <summary>Turns the declared programs into ones that can be run.</summary>
public sealed class DeclaredDatabaseSource : IDeclaredDatabaseSource
{
    internal const string PortPlaceholder = "{port}";

    private readonly PackageCatalogProvider _provider;
    private readonly IServiceEndpointSource _endpoints;

    public DeclaredDatabaseSource(PackageCatalogProvider provider, IServiceEndpointSource endpoints)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(endpoints);

        _provider = provider;
        _endpoints = endpoints;
    }

    /// <inheritdoc />
    public DeclaredDatabaseServer? Server(
        InstallationRecord record,
        IReadOnlyDictionary<string, string> configurationValues)
    {
        ArgumentNullException.ThrowIfNull(record);

        if (!_provider.IsLoaded ||
            _provider.Current.Find(record.PackageId).Value is not { Databases: { } databases } ||
            _endpoints.Endpoints(record.PackageId, configurationValues) is not [{ } endpoint, ..])
        {
            return null;
        }

        var port = endpoint.Port.ToString(CultureInfo.InvariantCulture);

        DatabaseCommand Resolve(DatabaseProgram program) => new(
            Path.Combine(record.InstallRoot, program.Executable.Replace('/', Path.DirectorySeparatorChar)),
            [.. program.Arguments.Select(argument => argument.Replace(PortPlaceholder, port, StringComparison.Ordinal))]);

        return new DeclaredDatabaseServer
        {
            User = databases.User,
            Port = endpoint.Port,
            Own = databases.Own,
            Environment = databases.Environment,
            List = Resolve(databases.List),
            Create = Resolve(databases.Create),
            Remove = Resolve(databases.Remove),
            Save = Resolve(databases.Save),
            Load = Resolve(databases.Load),
        };
    }
}
