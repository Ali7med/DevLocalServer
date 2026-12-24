namespace DevServer.App.ViewModels;

/// <summary>What the Projects page shows. One thing at a time, each with the whole page for itself (CR-88).</summary>
public enum ProjectsMode
{
    /// <summary>All of them.</summary>
    List = 0,

    /// <summary>The one that was opened.</summary>
    Project = 1,

    /// <summary>The form that makes one from nothing.</summary>
    New = 2,

    /// <summary>The form that adds a folder.</summary>
    Folder = 3,

    /// <summary>The form that brings them over from another tool.</summary>
    Import = 4,
}
