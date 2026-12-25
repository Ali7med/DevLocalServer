using DevServer.App.Resources;
using DevServer.Core.Abstractions;

namespace DevServer.App.Presentation;

/// <summary>Says what is about to be installed, before it is.</summary>
internal static class InstallText
{
    /// <summary>"This will also install: PHP 8.5.9, nginx 1.31.3, about 95 MB". Empty for nothing.</summary>
    public static string Describe(IReadOnlyList<ApprovalItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        if (items.Count == 0)
        {
            return string.Empty;
        }

        var names = string.Join(Strings.Install_Comma, items.Select(item => $"\u200E{item.Name}\u200E"));
        var size = SizeOf(items);

        return Strings.Format(nameof(Strings.NewProject_AlsoInstalls), size.Length > 0 ? $"{names}{Strings.Install_Comma}{size}" : names);
    }

    /// <summary>How much has to be downloaded. Empty when it is all here, or when nobody says how large any of it is.</summary>
    public static string SizeOf(IReadOnlyList<ApprovalItem> items)
    {
        ArgumentNullException.ThrowIfNull(items);

        var known = items.Sum(item => item.DownloadBytes ?? 0);

        // Not all of them say how large they are, and a sum of the others would promise too little.
        return known == 0 ? string.Empty
            : Strings.Format(
                items.Any(item => item.DownloadBytes is null) ? nameof(Strings.Install_MoreThan) : nameof(Strings.Install_About), SizeText.Of(known));
    }
}
