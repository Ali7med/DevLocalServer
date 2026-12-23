namespace DevServer.Core.Abstractions;

/// <summary>Reads back what a web server was last told to serve (CR-53).</summary>
public interface ISiteReader
{
    /// <summary>
    /// Whether the settings hold this site exactly as it should be now: its name, its folder and its
    /// runtime. They are written just before the web server starts, so this says what it serves.
    /// </summary>
    Task<bool> ServesAsync(DeclaredSites declared, ProjectSite site, CancellationToken cancellationToken = default);
}
