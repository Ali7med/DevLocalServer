using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Packages that are pages rather than programs: opened in a browser, served by whichever web
/// server is installed (CR-56).
/// </summary>
public interface IDeclaredToolSource
{
    /// <summary>What an installation declares about being opened, or null when it is not a page.</summary>
    DeclaredTool? Tool(InstallationRecord record);

    /// <summary>Every such Package the catalog knows, installed or not.</summary>
    IReadOnlyList<PackageId> Tools();

    /// <summary>
    /// The host names they use. Known before they are installed, so that installing one never
    /// takes the address of a Project that was there first.
    /// </summary>
    IReadOnlyList<string> Hosts();

    /// <summary>Whether any of them can manage this database.</summary>
    bool Manages(PackageId database);

    /// <summary>The page a Package's own service serves, or null when it has none (CR-64).</summary>
    DeclaredPage? Page(PackageId package);
}

/// <summary>A page served by the Package it belongs to.</summary>
/// <param name="Name">The Package's name.</param>
/// <param name="Path">Where it is on the service's port, starting with a slash.</param>
public sealed record DeclaredPage(string Name, string Path);

/// <summary>One installed page, as its declaration describes it.</summary>
public sealed record DeclaredTool
{
    public required PackageId PackageId { get; init; }

    public required string Name { get; init; }

    /// <summary>The first part of its address, such as "tool" of <c>tool.localhost</c>.</summary>
    public required string Host { get; init; }

    /// <summary>The folder the web server publishes.</summary>
    public required string Folder { get; init; }

    /// <summary>Where the list of databases is written for the page to read.</summary>
    public required string ConnectionsFile { get; init; }

    public required IReadOnlyList<ToolConnection> Connections { get; init; }
}

/// <summary>A database server the page can manage.</summary>
/// <param name="Database">The Package it is.</param>
/// <param name="User">The user it was created with.</param>
/// <param name="Open">What follows <c>?</c> in the address to open this one; <c>{port}</c> is its port.</param>
/// <param name="OpenDatabase">The same for one of the databases on it, whose name is <c>{database}</c>, or null when the page has no such address.</param>
public sealed record ToolConnection(PackageId Database, string User, string Open, string? OpenDatabase = null);
