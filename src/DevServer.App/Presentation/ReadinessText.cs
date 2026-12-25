using DevServer.App.Resources;
using DevServer.Core.Abstractions;

namespace DevServer.App.Presentation;

/// <summary>Says what a project still lacks on this computer.</summary>
internal static class ReadinessText
{
    public static string Describe(ProjectNeed need)
    {
        ArgumentNullException.ThrowIfNull(need);

        var name = LeftToRight(need.Name);

        return need.Kind switch
        {
            ProjectNeedKind.Interrupted => Strings.Projects_Need_Interrupted,
            ProjectNeedKind.Package => Strings.Format(nameof(Strings.Projects_Need_Package), name),
            ProjectNeedKind.Program => Strings.Format(nameof(Strings.Projects_Need_Program), name, LeftToRight(need.Detail ?? string.Empty)),
            ProjectNeedKind.Folder => Strings.Format(
                need is { CanBeBrought: false, Detail: not null } ? nameof(Strings.Projects_Need_Folder_NoList) : nameof(Strings.Projects_Need_Folder), name),
            ProjectNeedKind.Unbuilt => Strings.Format(nameof(Strings.Projects_Need_Unbuilt), name),
            ProjectNeedKind.Settings => need.CanBeBrought
                ? Strings.Format(nameof(Strings.Projects_Need_Settings), name)
                : Strings.Format(nameof(Strings.Projects_Need_Settings_NoSource), name, LeftToRight(need.Detail ?? string.Empty)),
            ProjectNeedKind.Key => Strings.Format(nameof(Strings.Projects_Need_Key), name, LeftToRight(need.Detail ?? string.Empty)),
            ProjectNeedKind.Database => need.Name.Length == 0
                ? Strings.Projects_Need_Database
                : Strings.Format(nameof(Strings.Projects_Need_Database_Named), name),
            ProjectNeedKind.DatabaseUnseen => Strings.Format(nameof(Strings.Projects_Need_DatabaseUnseen), name),
            _ => Strings.Format(nameof(Strings.Projects_Need_DatabaseElsewhere), name),
        };
    }

    /// <summary>A file, a program and a command are left-to-right, and would change places in an Arabic sentence.</summary>
    private static string LeftToRight(string name) => $"\u200E{name}\u200E";
}
