using System.Globalization;
using System.Resources;

namespace DevServer.App.Resources;

/// <summary>
/// Typed access to the localized string resources.
/// </summary>
/// <remarks>
/// <para>
/// Written by hand rather than generated, so the accessor exists whether the solution is
/// built in Visual Studio or from the command line — a generated designer file is
/// produced only by the IDE.
/// </para>
/// <para>
/// Every property reads through <see cref="ResourceManager"/> at call time, so the value
/// follows <see cref="CultureInfo.CurrentUICulture"/> as it stands when the property is
/// read. That is what allows a language change to take effect when the shell is rebuilt
/// (14-SOLUTION_ARCHITECTURE.md §7.3; CR-7).
/// </para>
/// </remarks>
public static class Strings
{
    private static readonly ResourceManager Manager =
        new("DevServer.App.Resources.Strings", typeof(Strings).Assembly);

    /// <summary>
    /// Looks up a key. Returns the key itself when it is missing, so a gap in a
    /// translation shows up as an obvious defect instead of an empty label.
    /// </summary>
    public static string Get(string key) =>
        Manager.GetString(key, CultureInfo.CurrentUICulture) ?? key;

    /// <summary>
    /// Looks up a key and substitutes the given values into it.
    /// </summary>
    /// <remarks>
    /// Formatted with <see cref="CultureInfo.CurrentCulture"/>, so any number or date
    /// substituted here is written the way the active language writes it. A missing key
    /// still returns the key, and formatting it is harmless because a key contains no
    /// placeholders.
    /// </remarks>
    public static string Format(string key, params object?[] values) =>
        string.Format(CultureInfo.CurrentCulture, Get(key), values);

    public static string App_Title => Get(nameof(App_Title));
    public static string App_Subtitle => Get(nameof(App_Subtitle));

    public static string Nav_Home => Get(nameof(Nav_Home));
    public static string Nav_Settings => Get(nameof(Nav_Settings));
    public static string Nav_Packages => Get(nameof(Nav_Packages));
    public static string Nav_Services => Get(nameof(Nav_Services));

    public static string Home_Title => Get(nameof(Home_Title));
    public static string Home_Description => Get(nameof(Home_Description));
    public static string Home_Status_Heading => Get(nameof(Home_Status_Heading));
    public static string Home_Status_Configuration => Get(nameof(Home_Status_Configuration));
    public static string Home_Status_Storage => Get(nameof(Home_Status_Storage));
    public static string Home_Status_Logging => Get(nameof(Home_Status_Logging));
    public static string Home_Status_Ready => Get(nameof(Home_Status_Ready));
    public static string Home_Status_Degraded => Get(nameof(Home_Status_Degraded));
    public static string Home_Locations_Heading => Get(nameof(Home_Locations_Heading));
    public static string Home_Location_Configuration => Get(nameof(Home_Location_Configuration));
    public static string Home_Location_Data => Get(nameof(Home_Location_Data));
    public static string Home_Location_Logs => Get(nameof(Home_Location_Logs));
    public static string Home_SchemaVersion => Get(nameof(Home_SchemaVersion));
    public static string Home_StartupNotices_Heading => Get(nameof(Home_StartupNotices_Heading));
    public static string Home_StartupNotices_None => Get(nameof(Home_StartupNotices_None));

    // The overview. Only the fixed strings are declared here; every value keyed by
    // something a module reported — a service state, a package kind, an update reason, a
    // problem code, the sentence a shadowing answer becomes — is resolved through Get at
    // the boundary that maps it (ServiceText, PackageText, ProblemText, ShadowText), for
    // the reason the Packages block below gives.
    public static string Home_Refresh => Get(nameof(Home_Refresh));
    public static string Home_CancelLoad => Get(nameof(Home_CancelLoad));
    public static string Home_Loading => Get(nameof(Home_Loading));
    public static string Home_LoadFailed => Get(nameof(Home_LoadFailed));
    public static string Home_Notices_Heading => Get(nameof(Home_Notices_Heading));

    public static string Home_Services_Heading => Get(nameof(Home_Services_Heading));
    public static string Home_Services_StopAll => Get(nameof(Home_Services_StopAll));
    public static string Home_Services_Empty => Get(nameof(Home_Services_Empty));
    public static string Home_Services_StopFailed => Get(nameof(Home_Services_StopFailed));
    public static string Home_Services_Info => Get(nameof(Home_Services_Info));
    public static string Home_Services_Terminated => Get(nameof(Home_Services_Terminated));
    public static string Home_Services_RequirementNotRunning => Get(nameof(Home_Services_RequirementNotRunning));

    public static string Home_Tools_Heading => Get(nameof(Home_Tools_Heading));
    public static string Home_Tools_Empty => Get(nameof(Home_Tools_Empty));
    public static string Home_Tools_Installed => Get(nameof(Home_Tools_Installed));
    public static string Home_Tools_Resolved => Get(nameof(Home_Tools_Resolved));
    public static string Home_Tools_ResolvedNone => Get(nameof(Home_Tools_ResolvedNone));
    public static string Home_Tools_Switch => Get(nameof(Home_Tools_Switch));
    public static string Home_Tools_DefaultRefused => Get(nameof(Home_Tools_DefaultRefused));
    public static string Home_Tools_Manage => Get(nameof(Home_Tools_Manage));

    public static string Home_Actions_Heading => Get(nameof(Home_Actions_Heading));
    public static string Home_Action_Packages => Get(nameof(Home_Action_Packages));
    public static string Home_Action_Catalog => Get(nameof(Home_Action_Catalog));
    public static string Home_Action_Services => Get(nameof(Home_Action_Services));
    public static string Home_Action_Settings => Get(nameof(Home_Action_Settings));

    public static string Home_Storage_Heading => Get(nameof(Home_Storage_Heading));
    public static string Home_Location_Packages => Get(nameof(Home_Location_Packages));
    public static string Home_Location_Cache => Get(nameof(Home_Location_Cache));
    public static string Home_Storage_Used => Get(nameof(Home_Storage_Used));

    // The three things the figure can be, and none of them is a number: it has not been
    // taken yet, it is being taken, or it could not be taken at all. The last of those has
    // to have words, because the only number available for it is zero and zero means
    // something else entirely.
    public static string Home_Storage_NotMeasured => Get(nameof(Home_Storage_NotMeasured));
    public static string Home_Storage_Measuring => Get(nameof(Home_Storage_Measuring));
    public static string Home_Storage_Unavailable => Get(nameof(Home_Storage_Unavailable));

    // The unit travels with the number in one resource, so the two cannot be separated by
    // a bidirectional run and the active language chooses both (`14` §7.2 rule 12).
    public static string Home_Storage_Bytes => Get(nameof(Home_Storage_Bytes));
    public static string Home_Storage_Kilobytes => Get(nameof(Home_Storage_Kilobytes));
    public static string Home_Storage_Megabytes => Get(nameof(Home_Storage_Megabytes));
    public static string Home_Storage_Gigabytes => Get(nameof(Home_Storage_Gigabytes));

    public static string Settings_Title => Get(nameof(Settings_Title));
    public static string Settings_Description => Get(nameof(Settings_Description));
    public static string Settings_Appearance_Heading => Get(nameof(Settings_Appearance_Heading));
    public static string Settings_Language => Get(nameof(Settings_Language));
    public static string Settings_Language_English => Get(nameof(Settings_Language_English));
    public static string Settings_Language_Arabic => Get(nameof(Settings_Language_Arabic));
    public static string Settings_Theme => Get(nameof(Settings_Theme));
    public static string Settings_Theme_Light => Get(nameof(Settings_Theme_Light));
    public static string Settings_Theme_Dark => Get(nameof(Settings_Theme_Dark));
    public static string Settings_Saved => Get(nameof(Settings_Saved));
    public static string Settings_SaveFailed => Get(nameof(Settings_SaveFailed));

    // The Packages screen. Only the fixed strings are declared here; the ones keyed by a
    // reported value — a Package state, a package kind, a version's availability, an update
    // reason, a catalog description code — are resolved through Get at the boundary that
    // maps that value (DevServer.App.Presentation.PackageText), exactly as problem codes
    // are resolved through ProblemText. Declaring a property per enum member would be a
    // second list of the same members, and the day one of those enums grew, only one of the
    // two lists would.
    public static string Packages_Title => Get(nameof(Packages_Title));
    public static string Packages_Description => Get(nameof(Packages_Description));
    public static string Packages_List_Heading => Get(nameof(Packages_List_Heading));
    public static string Packages_Loading => Get(nameof(Packages_Loading));
    public static string Packages_Empty => Get(nameof(Packages_Empty));
    public static string Packages_LoadFailed => Get(nameof(Packages_LoadFailed));
    public static string Packages_Notices_Heading => Get(nameof(Packages_Notices_Heading));
    public static string Packages_Refresh => Get(nameof(Packages_Refresh));
    public static string Packages_CancelLoad => Get(nameof(Packages_CancelLoad));
    public static string Packages_NoSelection => Get(nameof(Packages_NoSelection));
    public static string Packages_Field_Type => Get(nameof(Packages_Field_Type));
    public static string Packages_Field_State => Get(nameof(Packages_Field_State));
    public static string Packages_Field_InstalledVersions => Get(nameof(Packages_Field_InstalledVersions));

    public static string Packages_Field_InstallPath => Get(nameof(Packages_Field_InstallPath));

    public static string Packages_MakeDefault => Get(nameof(Packages_MakeDefault));

    public static string Packages_IsDefault => Get(nameof(Packages_IsDefault));

    public static string Packages_TakePrecedence => Get(nameof(Packages_TakePrecedence));

    public static string Packages_Outcome_Precedence_Refused => Get(nameof(Packages_Outcome_Precedence_Refused));

    public static string Packages_Outcome_Default_Refused => Get(nameof(Packages_Outcome_Default_Refused));

    public static string Packages_Outcome_Choices_Refused => Get(nameof(Packages_Outcome_Choices_Refused));

    public static string Packages_Choose_Heading => Get(nameof(Packages_Choose_Heading));

    public static string Packages_Choose_Apply => Get(nameof(Packages_Choose_Apply));

    public static string Packages_Choose_Installed => Get(nameof(Packages_Choose_Installed));
    public static string Packages_Field_InstalledVersion => Get(nameof(Packages_Field_InstalledVersion));
    public static string Packages_Field_LatestVersion => Get(nameof(Packages_Field_LatestVersion));
    public static string Packages_Field_ResolvedVersion => Get(nameof(Packages_Field_ResolvedVersion));
    public static string Packages_Field_Update => Get(nameof(Packages_Field_Update));
    public static string Packages_Field_UpdateTo => Get(nameof(Packages_Field_UpdateTo));
    public static string Packages_LatestNote => Get(nameof(Packages_LatestNote));
    public static string Packages_Versions_Heading => Get(nameof(Packages_Versions_Heading));
    public static string Packages_Versions_None => Get(nameof(Packages_Versions_None));
    public static string Packages_NotInstalled => Get(nameof(Packages_NotInstalled));
    public static string Packages_None => Get(nameof(Packages_None));
    public static string Packages_Cached => Get(nameof(Packages_Cached));

    // The four operations. Only the labels the view names directly are declared here; the
    // sentences an outcome is built from are resolved through Get and Format at the boundary
    // that maps a report (DevServer.App.ViewModels.PackageOperationOutcome), for the same
    // reason the enum-keyed strings above are — a property per outcome shape would be a
    // second list of the same cases, and only one of the two would be kept current.
    public static string Packages_Actions_Heading => Get(nameof(Packages_Actions_Heading));

    // CR-29b: the settings a package's declaration substitutes, and why the four buttons
    // below them are disabled until every one is filled in. The label for an individual
    // value is not here — it is resolved from the name the declaration uses, which is open
    // rather than a fixed list (see PackageText.Value).
    public static string Packages_Values_Heading => Get(nameof(Packages_Values_Heading));
    public static string Packages_Values_Note => Get(nameof(Packages_Values_Note));
    public static string Packages_Values_Incomplete => Get(nameof(Packages_Values_Incomplete));

    public static string Packages_Install => Get(nameof(Packages_Install));
    public static string Packages_Install_Choose => Get(nameof(Packages_Install_Choose));
    public static string Packages_Update => Get(nameof(Packages_Update));
    public static string Packages_Remove => Get(nameof(Packages_Remove));
    public static string Packages_Repair => Get(nameof(Packages_Repair));
    public static string Packages_Installed_Choose => Get(nameof(Packages_Installed_Choose));
    public static string Packages_CancelOperation => Get(nameof(Packages_CancelOperation));
    public static string Packages_Outcome_Heading => Get(nameof(Packages_Outcome_Heading));
    public static string Packages_Outcome_FromCache => Get(nameof(Packages_Outcome_FromCache));

    public static string Packages_Outcome_PreviousConfigurationUnreadable =>
        Get(nameof(Packages_Outcome_PreviousConfigurationUnreadable));

    public static string Packages_Progress_Retrieving => Get(nameof(Packages_Progress_Retrieving));
    public static string Packages_Progress_Verifying => Get(nameof(Packages_Progress_Verifying));

    // The browse page: the whole catalog under the kind each Package declares. The category
    // headings are not declared here — a category is a PackageType, and its wording is
    // resolved through Get by PackageText along with every other reported value, so a kind
    // added to that enum surfaces as its own missing key rather than as a heading nobody
    // remembered to add.
    public static string Packages_Browse => Get(nameof(Packages_Browse));
    public static string Browse_Title => Get(nameof(Browse_Title));
    public static string Browse_Description => Get(nameof(Browse_Description));
    public static string Browse_Back => Get(nameof(Browse_Back));
    public static string Browse_Loading => Get(nameof(Browse_Loading));
    public static string Browse_CancelLoad => Get(nameof(Browse_CancelLoad));
    public static string Browse_Empty => Get(nameof(Browse_Empty));
    public static string Browse_LoadFailed => Get(nameof(Browse_LoadFailed));
    public static string Browse_Notices_Heading => Get(nameof(Browse_Notices_Heading));
    public static string Browse_Show => Get(nameof(Browse_Show));
    public static string Browse_Choose_Heading => Get(nameof(Browse_Choose_Heading));
    public static string Browse_Choose_Explanation => Get(nameof(Browse_Choose_Explanation));
    public static string Browse_Choose_Installed => Get(nameof(Browse_Choose_Installed));
    public static string Browse_Apply => Get(nameof(Browse_Apply));
    public static string Browse_Saved => Get(nameof(Browse_Saved));
    public static string Browse_SaveFailed => Get(nameof(Browse_SaveFailed));
    public static string Browse_Absent_Heading => Get(nameof(Browse_Absent_Heading));
    public static string Browse_Absent_Redis => Get(nameof(Browse_Absent_Redis));

    // The services screen (CR-3, CR-16). The state and start-type words are not declared
    // here — they are keyed by a reported value and resolved through Get by
    // DevServer.App.Presentation.ServiceText, exactly as problem codes and package states
    // are, so a member added to either enum surfaces as its own missing key.
    public static string Services_Title => Get(nameof(Services_Title));
    public static string Services_Description => Get(nameof(Services_Description));
    public static string Services_List_Heading => Get(nameof(Services_List_Heading));
    public static string Services_Loading => Get(nameof(Services_Loading));
    public static string Services_Empty => Get(nameof(Services_Empty));
    public static string Services_LoadFailed => Get(nameof(Services_LoadFailed));
    public static string Services_Refresh => Get(nameof(Services_Refresh));
    public static string Services_Start => Get(nameof(Services_Start));
    public static string Services_Stop => Get(nameof(Services_Stop));
    public static string Services_Restart => Get(nameof(Services_Restart));
    public static string Services_Notices_Heading => Get(nameof(Services_Notices_Heading));
    public static string Services_RequirementNotRunning => Get(nameof(Services_RequirementNotRunning));
    public static string Services_Field_State => Get(nameof(Services_Field_State));
    public static string Services_Field_StartType => Get(nameof(Services_Field_StartType));
    public static string Services_Field_Name => Get(nameof(Services_Field_Name));
    public static string Services_NoSelection => Get(nameof(Services_NoSelection));
    public static string Services_OutlivesApplication => Get(nameof(Services_OutlivesApplication));

    public static string Common_Close => Get(nameof(Common_Close));
    public static string Common_Ok => Get(nameof(Common_Ok));
    public static string Common_Dismiss => Get(nameof(Common_Dismiss));

    public static string Error_Unexpected_Title => Get(nameof(Error_Unexpected_Title));
    public static string Error_Unexpected_Message => Get(nameof(Error_Unexpected_Message));
    public static string Error_Fatal_Title => Get(nameof(Error_Fatal_Title));
    public static string Error_Fatal_Storage => Get(nameof(Error_Fatal_Storage));
    public static string Error_Fatal_Paths => Get(nameof(Error_Fatal_Paths));
}
