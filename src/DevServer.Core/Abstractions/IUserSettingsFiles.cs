namespace DevServer.Core.Abstractions;

/// <summary>Finds the settings files a user may write in (CR-59).</summary>
public interface IUserSettingsFiles
{
    /// <summary>
    /// Of these files, the ones that have a part this application never overwrites. Editing any
    /// other is lost work, so no other is offered.
    /// </summary>
    IReadOnlyList<string> Among(IReadOnlyList<string> files);
}
