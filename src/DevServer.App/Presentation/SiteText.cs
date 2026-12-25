using System.Globalization;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;

namespace DevServer.App.Presentation;

/// <summary>Says in one line what came of asking for a Project's first page.</summary>
internal static class SiteText
{
    public static string Describe(SiteFinding finding)
    {
        ArgumentNullException.ThrowIfNull(finding);

        var time = Time(finding.Milliseconds);
        var text = finding switch
        {
            { Cause: { } cause } => Because(cause, finding),
            { State: SiteState.NotYet } => Strings.SiteCheck_NotYet,
            { State: SiteState.Silent, TookTooLong: true } => Strings.SiteCheck_TooLong,
            { State: SiteState.Silent } => Strings.SiteCheck_Silent,
            { State: SiteState.Fails, Message: { } message, Status: >= 500 and var status } =>
                Strings.Format(nameof(Strings.SiteCheck_Error), status, LeftToRight(message)),
            { State: SiteState.Fails, Message: { } message } => Strings.Format(nameof(Strings.SiteCheck_ErrorInPage), LeftToRight(message)),
            { State: SiteState.Fails } => Strings.Format(nameof(Strings.SiteCheck_ErrorUnsaid), finding.Status),
            { State: SiteState.Declines, Status: 401 } => Strings.Format(nameof(Strings.SiteCheck_SignIn), time),
            { State: SiteState.Declines, Status: 404 } => Strings.Format(nameof(Strings.SiteCheck_NoPage), time),
            { State: SiteState.Declines } => Strings.Format(nameof(Strings.SiteCheck_Declines), time, finding.Status),
            { LeadsTo: { Length: > 0 } to } => Strings.Format(nameof(Strings.SiteCheck_Leads), time, LeftToRight(to)),
            _ => Strings.Format(nameof(Strings.SiteCheck_Answers), time),
        };

        return finding is { File: { } file, Line: { } line }
            ? Strings.Format(nameof(Strings.SiteCheck_At), text, LeftToRight(file), line)
            : text;
    }

    /// <summary>What the button beside it does, or null when nothing here helps.</summary>
    public static string? ButtonOf(SiteRemedy? remedy) => remedy switch
    {
        SiteRemedy.Prepare => Strings.Projects_Prepare,
        SiteRemedy.MakeTables => Strings.SiteCheck_Do_Tables,
        SiteRemedy.Fix fix => Fixes.Describe(fix.What).Text,
        SiteRemedy.UseVersion version => Strings.Format(nameof(Strings.SiteCheck_Do_Version), version.Name, version.Version),
        SiteRemedy.FindVersion version => Strings.Format(nameof(Strings.SiteCheck_Do_FindVersion), version.Name),
        SiteRemedy.OpenSettings => Strings.SiteCheck_Do_Settings,
        SiteRemedy.OpenFolder => Strings.Common_OpenFolder,
        _ => null,
    };

    /// <summary>The key of the text for a known reason: <c>no-first-page</c> has <c>SiteCheck_Cause_NoFirstPage</c>.</summary>
    internal static string KeyOf(string cause) =>
        "SiteCheck_Cause_" + string.Concat(cause.Split('-').Select(word => char.ToUpperInvariant(word[0]) + word[1..]));

    private static string Because(string cause, SiteFinding finding)
    {
        var key = KeyOf(cause);

        // Some reasons are known without what they are about, and a sentence with a gap in it says nothing.
        key = finding.In is null && Has($"{key}_Plain") ? $"{key}_Plain"
            : finding.Name is null && Has($"{key}_Unnamed") ? $"{key}_Unnamed"
            : key;

        var text = Strings.Format(key, LeftToRight(finding.Name ?? string.Empty), LeftToRight(finding.In ?? string.Empty));

        return finding.Message is { } said ? Strings.Format(nameof(Strings.SiteCheck_Said), text, LeftToRight(said)) : text;
    }

    private static bool Has(string key) => Strings.Get(key) != key;

    private static string Time(long milliseconds) => milliseconds < 1000
        ? Strings.Format(nameof(Strings.SiteCheck_Ms), milliseconds)
        : Strings.Format(nameof(Strings.SiteCheck_Seconds), (milliseconds / 1000d).ToString("0.0", CultureInfo.InvariantCulture));

    /// <summary>A message, a file and an address are left-to-right, and would change places in an Arabic sentence.</summary>
    private static string LeftToRight(string text) => $"\u200E{text}\u200E";
}
