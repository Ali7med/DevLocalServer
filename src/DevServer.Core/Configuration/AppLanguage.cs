namespace DevServer.Core.Configuration;

/// <summary>
/// Application language. Listed as an Application Configuration setting in
/// 05-CONFIGURATION_SYSTEM.md; the supported set is fixed by CR-7 (Arabic + English).
/// </summary>
/// <remarks>
/// Modelled as an enumeration rather than a free-text culture name so that an
/// unsupported value cannot be persisted or applied — 05-CONFIGURATION_SYSTEM.md
/// requires invalid configuration values to be rejected.
/// </remarks>
public enum AppLanguage
{
    English = 0,
    Arabic = 1,
}
