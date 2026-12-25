namespace DevServer.Core.Configuration;

/// <summary>
/// Application theme. Listed as an Application Configuration setting in
/// 05-CONFIGURATION_SYSTEM.md.
/// </summary>
public enum AppTheme
{
    Light = 0,
    Dark = 1,

    /// <summary>Whichever of the two Windows shows, also after it is changed there.</summary>
    Windows = 2,
}
