namespace DevServer.Core.Domain;

/// <summary>
/// What kind of thing a Package is, exactly as 03-PACKAGE_SYSTEM.md enumerates them.
/// </summary>
/// <remarks>
/// This classifies packages by role, never by product. "Database server" is a role;
/// naming a specific database engine here would put tool knowledge in the Core and
/// break Rule 3 — the conformance checks in DevServer.Tests fail the build if it
/// happens.
/// </remarks>
public enum PackageType
{
    /// <summary>A language runtime.</summary>
    Runtime = 0,

    /// <summary>A server that serves HTTP.</summary>
    WebServer = 1,

    /// <summary>A server that stores and queries data.</summary>
    DatabaseServer = 2,

    /// <summary>A tool used while developing, not while running a project.</summary>
    DevelopmentTool = 3,

    /// <summary>A tool invoked from a terminal.</summary>
    CommandLineTool = 4,
}
