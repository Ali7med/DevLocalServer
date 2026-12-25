using DevServer.Core.Configuration;

namespace DevServer.Core.Abstractions;

/// <summary>What the user chose for Windows itself. Read only: nothing here changes it.</summary>
public interface IWindowsPreferences
{
    /// <summary>The language Windows is shown in, or English when DevServer does not speak it.</summary>
    AppLanguage Language { get; }

    /// <summary>What Windows shows applications in now: light or dark, and never <see cref="AppTheme.Windows"/>.</summary>
    AppTheme Theme { get; }
}
