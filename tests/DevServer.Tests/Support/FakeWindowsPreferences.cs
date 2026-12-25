using DevServer.Core.Abstractions;
using DevServer.Core.Configuration;

namespace DevServer.Tests.Support;

/// <summary>What Windows is set to, as the test says. The real settings of this computer are never touched.</summary>
internal sealed class FakeWindowsPreferences : IWindowsPreferences
{
    public AppLanguage Language { get; set; } = AppLanguage.English;

    public AppTheme Theme { get; set; } = AppTheme.Dark;
}
