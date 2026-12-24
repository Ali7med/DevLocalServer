namespace DevServer.App.ViewModels;

/// <summary>One thing a Project runs on (CR-88).</summary>
/// <param name="IconKey">The Package's identifier, which chooses its mark.</param>
/// <param name="Choice">The versions it could have instead, or null when there is only this one.</param>
public sealed record ProjectPartItem(string IconKey, string Name, string Version, ProjectRuntimeChoice? Choice)
{
    public bool HasChoice => Choice is not null;
}
