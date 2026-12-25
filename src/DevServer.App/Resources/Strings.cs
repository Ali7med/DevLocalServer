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

    private static CultureInfo? _display;

    /// <summary>
    /// The language every lookup answers in.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>Held here rather than read from the thread, because the thread's answer is not
    /// reliably the application's answer.</b> This read
    /// <see cref="CultureInfo.CurrentUICulture"/> at first, which is the ordinary way to do
    /// it and looks correct until a screen is opened by a click rather than during startup.
    /// The application then showed an Arabic navigation rail beside an English page: the
    /// rail was built while the startup path still held the culture it had just applied,
    /// and the page was built later, from a dispatcher operation carrying a different one.
    /// Nothing in the resource files was wrong, and nothing about the view models was
    /// wrong — the same lookup simply answered in two languages within one window.
    /// </para>
    /// <para>
    /// The display language is one fact about the running application, not a property of
    /// whichever thread happens to ask. Kept as a field it can only have one value, so
    /// there is no arrangement of threads, awaits or queued work that can produce a window
    /// in two languages.
    /// </para>
    /// <para>
    /// Written by <c>LocalizationService</c>, which owns the choice. Unset, it defers to
    /// the thread — which is right for the moment before a language has been applied, and
    /// for a test that never applies one.
    /// </para>
    /// </remarks>
    public static CultureInfo Display
    {
        get => _display ?? CultureInfo.CurrentUICulture;
        set => _display = value;
    }

    /// <summary>
    /// Looks up a key. Returns the key itself when it is missing, so a gap in a
    /// translation shows up as an obvious defect instead of an empty label.
    /// </summary>
    public static string Get(string key) =>
        Manager.GetString(key, Display) ?? key;

    /// <summary>
    /// Looks up a key and substitutes the given values into it.
    /// </summary>
    /// <remarks>
    /// Formatted with <see cref="Display"/> for the reason the lookup uses it: a count and
    /// the sentence it is written into have to come from the same language. A missing key
    /// still returns the key, and formatting it is harmless because a key contains no
    /// placeholders.
    /// </remarks>
    public static string Format(string key, params object?[] values) =>
        string.Format(Display, Get(key), values);

    public static string App_Title => Get(nameof(App_Title));
    public static string App_Subtitle => Get(nameof(App_Subtitle));

    public static string Nav_Settings => Get(nameof(Nav_Settings));
    public static string Nav_Packages => Get(nameof(Nav_Packages));
    public static string Nav_Services => Get(nameof(Nav_Services));
    public static string Nav_Projects => Get(nameof(Nav_Projects));
    public static string Nav_Environments => Get(nameof(Nav_Environments));
    public static string Diagnostics_Title => Get(nameof(Diagnostics_Title));
    public static string Diagnostics_Description => Get(nameof(Diagnostics_Description));
    public static string Diagnostics_Run => Get(nameof(Diagnostics_Run));
    public static string Diagnostics_RunFailed => Get(nameof(Diagnostics_RunFailed));
    public static string Diagnostics_Clean => Get(nameof(Diagnostics_Clean));
    public static string Diagnostics_Repair => Get(nameof(Diagnostics_Repair));
    public static string Diagnostics_Repair_Refused => Get(nameof(Diagnostics_Repair_Refused));
    public static string Diagnostics_Repair_Failed => Get(nameof(Diagnostics_Repair_Failed));
    public static string Diagnostics_Repair_RolledBack => Get(nameof(Diagnostics_Repair_RolledBack));
    public static string Diagnostics_Repair_Succeeded => Get(nameof(Diagnostics_Repair_Succeeded));
    public static string Diagnostics_Report => Get(nameof(Diagnostics_Report));
    public static string Diagnostics_Report_Heading => Get(nameof(Diagnostics_Report_Heading));
    public static string Diagnostics_Report_Explanation => Get(nameof(Diagnostics_Report_Explanation));
    public static string Diagnostics_Report_Save => Get(nameof(Diagnostics_Report_Save));
    public static string Diagnostics_Report_Folder => Get(nameof(Diagnostics_Report_Folder));
    public static string Diagnostics_Report_Failed => Get(nameof(Diagnostics_Report_Failed));
    public static string Diagnostics_NotAssessed_Heading => Get(nameof(Diagnostics_NotAssessed_Heading));
    public static string Diagnostics_RecentRuns_Heading => Get(nameof(Diagnostics_RecentRuns_Heading));
    public static string Diagnostics_RecentRuns_Findings => Get(nameof(Diagnostics_RecentRuns_Findings));
    public static string Diagnostics_RecentRuns_NotAssessed => Get(nameof(Diagnostics_RecentRuns_NotAssessed));
    public static string Diagnostics_Category_MissingPackage => Get(nameof(Diagnostics_Category_MissingPackage));
    public static string Diagnostics_Category_InvalidConfiguration =>
        Get(nameof(Diagnostics_Category_InvalidConfiguration));
    public static string Diagnostics_Category_PortConflict => Get(nameof(Diagnostics_Category_PortConflict));
    public static string Diagnostics_Category_MissingProjectDependency =>
        Get(nameof(Diagnostics_Category_MissingProjectDependency));
    public static string Diagnostics_Category_UnavailableService =>
        Get(nameof(Diagnostics_Category_UnavailableService));

    public static string Home_Status_Heading => Get(nameof(Home_Status_Heading));
    public static string Home_Status_Configuration => Get(nameof(Home_Status_Configuration));
    public static string Home_Status_Storage => Get(nameof(Home_Status_Storage));
    public static string Home_Status_Logging => Get(nameof(Home_Status_Logging));
    public static string Home_Status_Ready => Get(nameof(Home_Status_Ready));
    public static string Home_Status_Degraded => Get(nameof(Home_Status_Degraded));
    public static string Home_Location_Configuration => Get(nameof(Home_Location_Configuration));
    public static string Home_Location_Data => Get(nameof(Home_Location_Data));
    public static string Home_Location_Logs => Get(nameof(Home_Location_Logs));
    public static string Home_SchemaVersion => Get(nameof(Home_SchemaVersion));
    public static string Home_StartupNotices_Heading => Get(nameof(Home_StartupNotices_Heading));

    // The overview. Only the fixed strings are declared here; every value keyed by
    // something a module reported — a service state, a package kind, an update reason, a
    // problem code, the sentence a shadowing answer becomes — is resolved through Get at
    // the boundary that maps it (ServiceText, PackageText, ProblemText, ShadowText), for
    // the reason the Packages block below gives.
    public static string Home_Refresh => Get(nameof(Home_Refresh));
    public static string Home_LoadFailed => Get(nameof(Home_LoadFailed));
    public static string Home_Notices_Heading => Get(nameof(Home_Notices_Heading));

    public static string Home_Services_StopFailed => Get(nameof(Home_Services_StopFailed));
    public static string Home_Services_Terminated => Get(nameof(Home_Services_Terminated));
    public static string Home_Services_RequirementNotRunning => Get(nameof(Home_Services_RequirementNotRunning));



    public static string Home_Storage_Heading => Get(nameof(Home_Storage_Heading));
    public static string Home_Location_Packages => Get(nameof(Home_Location_Packages));
    public static string Home_Location_Cache => Get(nameof(Home_Location_Cache));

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
    public static string Settings_Theme_Windows => Get(nameof(Settings_Theme_Windows));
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
    public static string Packages_SearchTerm_Placeholder => Get(nameof(Packages_SearchTerm_Placeholder));
    public static string Packages_CancelLoad => Get(nameof(Packages_CancelLoad));
    public static string Packages_NoSelection => Get(nameof(Packages_NoSelection));
    public static string Packages_Field_Type => Get(nameof(Packages_Field_Type));
    public static string Packages_Field_State => Get(nameof(Packages_Field_State));
    public static string Packages_Field_InstalledVersions => Get(nameof(Packages_Field_InstalledVersions));

    public static string Packages_Field_InstallPath => Get(nameof(Packages_Field_InstallPath));

    public static string Packages_MakeDefault => Get(nameof(Packages_MakeDefault));

    public static string Packages_IsDefault => Get(nameof(Packages_IsDefault));

    public static string Packages_TakePrecedence => Get(nameof(Packages_TakePrecedence));
    public static string Packages_Configuration_Heading => Get(nameof(Packages_Configuration_Heading));
    public static string Packages_Configuration_Save => Get(nameof(Packages_Configuration_Save));
    public static string Packages_Configuration_SaveFailed => Get(nameof(Packages_Configuration_SaveFailed));
    public static string Packages_Configuration_ReadFailed => Get(nameof(Packages_Configuration_ReadFailed));

    public static string Packages_Outcome_Precedence_Refused => Get(nameof(Packages_Outcome_Precedence_Refused));

    public static string Packages_Outcome_Default_Refused => Get(nameof(Packages_Outcome_Default_Refused));




    public static string Packages_Field_ResolvedVersion => Get(nameof(Packages_Field_ResolvedVersion));
    public static string Packages_Field_Update => Get(nameof(Packages_Field_Update));
    public static string Packages_Field_UpdateTo => Get(nameof(Packages_Field_UpdateTo));
    public static string Packages_LatestNote => Get(nameof(Packages_LatestNote));
    public static string Packages_Versions_Heading => Get(nameof(Packages_Versions_Heading));
    public static string Packages_Versions_None => Get(nameof(Packages_Versions_None));
    public static string Packages_Check_Running => Get(nameof(Packages_Check_Running));
    public static string Packages_Check_NothingNew => Get(nameof(Packages_Check_NothingNew));
    public static string Packages_Check_Found => Get(nameof(Packages_Check_Found));
    public static string Packages_Check_Unread => Get(nameof(Packages_Check_Unread));
    public static string Packages_Check_Unread_Many => Get(nameof(Packages_Check_Unread_Many));
    public static string Packages_Check_Failed => Get(nameof(Packages_Check_Failed));
    public static string Services_OpenTool => Get(nameof(Services_OpenTool));
    public static string Services_SuggestTool => Get(nameof(Services_SuggestTool));
    public static string Packages_NotInstalled => Get(nameof(Packages_NotInstalled));
    public static string Packages_Elsewhere_VersionUnknown => Get(nameof(Packages_Elsewhere_VersionUnknown));
    public static string Packages_Elsewhere_State => Get(nameof(Packages_Elsewhere_State));
    public static string Packages_Elsewhere_Update => Get(nameof(Packages_Elsewhere_Update));
    public static string Packages_Elsewhere_Note => Get(nameof(Packages_Elsewhere_Note));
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
    public static string Packages_Discover => Get(nameof(Packages_Discover));
    public static string Packages_Install_Choose => Get(nameof(Packages_Install_Choose));
    public static string Packages_Update => Get(nameof(Packages_Update));
    public static string Packages_Remove => Get(nameof(Packages_Remove));
    public static string Packages_Repair => Get(nameof(Packages_Repair));
    public static string Packages_Installed_Choose => Get(nameof(Packages_Installed_Choose));
    public static string Packages_CancelOperation => Get(nameof(Packages_CancelOperation));
    public static string Packages_Place_Mail => Get(nameof(Packages_Place_Mail));
    public static string Packages_Place_Mail_Hint => Get(nameof(Packages_Place_Mail_Hint));
    public static string Packages_Place_Files => Get(nameof(Packages_Place_Files));
    public static string Packages_Place_Files_Hint => Get(nameof(Packages_Place_Files_Hint));
    public static string PackageDescription_Meilisearch => Get(nameof(PackageDescription_Meilisearch));
    public static string PackageDescription_RustFs => Get(nameof(PackageDescription_RustFs));
    public static string PackageDescription_WpCli => Get(nameof(PackageDescription_WpCli));
    public static string Packages_Update_To => Get(nameof(Packages_Update_To));
    public static string Packages_Places_Heading => Get(nameof(Packages_Places_Heading));
    public static string Packages_Place_Address => Get(nameof(Packages_Place_Address));
    public static string Packages_Place_SettingsFile => Get(nameof(Packages_Place_SettingsFile));
    public static string Packages_Place_SettingsFile_Hint => Get(nameof(Packages_Place_SettingsFile_Hint));
    public static string Packages_Place_Data => Get(nameof(Packages_Place_Data));
    public static string Packages_Settings_Heading => Get(nameof(Packages_Settings_Heading));
    public static string Packages_Settings_Save => Get(nameof(Packages_Settings_Save));
    public static string Packages_Settings_Undo => Get(nameof(Packages_Settings_Undo));
    public static string Packages_Settings_Note => Get(nameof(Packages_Settings_Note));
    public static string Packages_Value_Extensions => Get(nameof(Packages_Value_Extensions));
    public static string Logs_Title => Get(nameof(Logs_Title));
    public static string Logs_Description => Get(nameof(Logs_Description));
    public static string Logs_Kind_Errors => Get(nameof(Logs_Kind_Errors));
    public static string Logs_Kind_Requests => Get(nameof(Logs_Kind_Requests));
    public static string Logs_Kind_Service => Get(nameof(Logs_Kind_Service));
    public static string Logs_Sources => Get(nameof(Logs_Sources));
    public static string Logs_Lines => Get(nameof(Logs_Lines));
    public static string Logs_Search => Get(nameof(Logs_Search));
    public static string Logs_Filter_All => Get(nameof(Logs_Filter_All));
    public static string Logs_Filter_Problems => Get(nameof(Logs_Filter_Problems));
    public static string Logs_Filter_Errors => Get(nameof(Logs_Filter_Errors));
    public static string Logs_Clear => Get(nameof(Logs_Clear));
    public static string Logs_Clear_Hint => Get(nameof(Logs_Clear_Hint));
    public static string Logs_Copy => Get(nameof(Logs_Copy));
    public static string Logs_Copy_Hint => Get(nameof(Logs_Copy_Hint));
    public static string Logs_OpenFile => Get(nameof(Logs_OpenFile));
    public static string Logs_ToEnd => Get(nameof(Logs_ToEnd));
    public static string Logs_Empty => Get(nameof(Logs_Empty));
    public static string Logs_ReadFailed => Get(nameof(Logs_ReadFailed));
    public static string Logs_Nothing_Written => Get(nameof(Logs_Nothing_Written));
    public static string Logs_Nothing_New => Get(nameof(Logs_Nothing_New));
    public static string Logs_Nothing_Found => Get(nameof(Logs_Nothing_Found));
    public static string Logs_Nothing_Wrong => Get(nameof(Logs_Nothing_Wrong));
    public static string Logs_Partial => Get(nameof(Logs_Partial));
    public static string Packages_Modules_Count => Get(nameof(Packages_Modules_Count));
    public static string Packages_Modules_ByUser => Get(nameof(Packages_Modules_ByUser));
    public static string Packages_Modules_NotAvailable => Get(nameof(Packages_Modules_NotAvailable));
    public static string Packages_Modules_WillDownload => Get(nameof(Packages_Modules_WillDownload));
    public static string Packages_Value_Port_Invalid => Get(nameof(Packages_Value_Port_Invalid));
    public static string Packages_Value_Port_Taken => Get(nameof(Packages_Value_Port_Taken));
    public static string Packages_Value_Port_Someone => Get(nameof(Packages_Value_Port_Someone));
    public static string Packages_Value_Folder_Missing => Get(nameof(Packages_Value_Folder_Missing));
    public static string Packages_Value_Address_Invalid => Get(nameof(Packages_Value_Address_Invalid));
    public static string Packages_Browse_Folder => Get(nameof(Packages_Browse_Folder));
    public static string Packages_Versions_Other => Get(nameof(Packages_Versions_Other));
    public static string Packages_Terminal_Heading => Get(nameof(Packages_Terminal_Heading));
    public static string Packages_Maintenance_Heading => Get(nameof(Packages_Maintenance_Heading));
    public static string Packages_Maintenance_Note => Get(nameof(Packages_Maintenance_Note));
    public static string Packages_Outcome_Repaired_NotRestarted => Get(nameof(Packages_Outcome_Repaired_NotRestarted));
    public static string Packages_Outcome_Settings_Saved => Get(nameof(Packages_Outcome_Settings_Saved));
    public static string Packages_Outcome_Settings_Restarted => Get(nameof(Packages_Outcome_Settings_Restarted));
    public static string Packages_Outcome_Settings_NotRestarted => Get(nameof(Packages_Outcome_Settings_NotRestarted));
    public static string Packages_Outcome_Settings_Refused => Get(nameof(Packages_Outcome_Settings_Refused));
    public static string Packages_Outcome_Settings_StillUsing => Get(nameof(Packages_Outcome_Settings_StillUsing));
    public static string Common_Copy => Get(nameof(Common_Copy));
    public static string Common_Open => Get(nameof(Common_Open));
    public static string Packages_Elsewhere_Working => Get(nameof(Packages_Elsewhere_Working));
    public static string Packages_Elsewhere_Finished => Get(nameof(Packages_Elsewhere_Finished));
    public static string Packages_Outcome_Open_Refused => Get(nameof(Packages_Outcome_Open_Refused));
    public static string Common_RootFolder => Get(nameof(Common_RootFolder));
    public static string Common_OpenFolder => Get(nameof(Common_OpenFolder));
    public static string Common_FolderMissing => Get(nameof(Common_FolderMissing));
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

    // The status icon (task #33): the tray tooltip's non-colour channel. Tray_Tooltip_Problem
    // is not declared here — it carries {0}/{1} placeholders and is resolved through Format
    // at the one call site that has both values, the same shape Services_StartedBy_Person
    // and Services_StartedBy_Project already use above.
    public static string Tray_Tooltip_Ok => Get(nameof(Tray_Tooltip_Ok));
    public static string Tray_Reason_Terminated => Get(nameof(Tray_Reason_Terminated));
    public static string Tray_Reason_Impaired => Get(nameof(Tray_Reason_Impaired));

    // The Projects screen (T-301–T-304, T-307, T-310; CR-24). ProjectStatus_* is keyed by
    // a reported value and resolved through Get by DevServer.App.Presentation.ProjectText,
    // the same shape ServiceText and PackageText already use.
    public static string Projects_Making_Heading => Get(nameof(Projects_Making_Heading));
    public static string Projects_SettingUp_Heading => Get(nameof(Projects_SettingUp_Heading));
    public static string Projects_Making_Status => Get(nameof(Projects_Making_Status));
    public static string Projects_SettingUp_Status => Get(nameof(Projects_SettingUp_Status));
    public static string Projects_TakingAway => Get(nameof(Projects_TakingAway));
    public static string Projects_Step_Preparing => Get(nameof(Projects_Step_Preparing));
    public static string Projects_Step_Installing => Get(nameof(Projects_Step_Installing));
    public static string Projects_Step_Files => Get(nameof(Projects_Step_Files));
    public static string Projects_Step_Database => Get(nameof(Projects_Step_Database));
    public static string Projects_Step_Finishing => Get(nameof(Projects_Step_Finishing));
    public static string Projects_Making_Hint => Get(nameof(Projects_Making_Hint));
    public static string Projects_SettingUp_Hint => Get(nameof(Projects_SettingUp_Hint));
    public static string Projects_Making_Long => Get(nameof(Projects_Making_Long));
    public static string Projects_Making_Stop => Get(nameof(Projects_Making_Stop));
    public static string Projects_Making_Stop_Title => Get(nameof(Projects_Making_Stop_Title));
    public static string Projects_Making_Stop_Message => Get(nameof(Projects_Making_Stop_Message));
    public static string Projects_Making_Stop_No => Get(nameof(Projects_Making_Stop_No));

    public static string Projects_Making_OneAtATime => Get(nameof(Projects_Making_OneAtATime));
    public static string Projects_Unfinished_Status => Get(nameof(Projects_Unfinished_Status));
    public static string Projects_Unfinished_Text => Get(nameof(Projects_Unfinished_Text));
    public static string Projects_Unfinished_Again => Get(nameof(Projects_Unfinished_Again));
    public static string Projects_Unfinished_Remove => Get(nameof(Projects_Unfinished_Remove));
    public static string NewProject_FailedElsewhere => Get(nameof(NewProject_FailedElsewhere));

    public static string NewProject_ProgramFailed => Get(nameof(NewProject_ProgramFailed));
    public static string Projects_RunsOn => Get(nameof(Projects_RunsOn));
    public static string Projects_OtherEnvironment => Get(nameof(Projects_OtherEnvironment));
    public static string Projects_Folder => Get(nameof(Projects_Folder));
    public static string Projects_ShowLog => Get(nameof(Projects_ShowLog));
    public static string Projects_OpenPage => Get(nameof(Projects_OpenPage));
    public static string SiteCheck_Check => Get(nameof(SiteCheck_Check));
    public static string SiteCheck_Check_Hint => Get(nameof(SiteCheck_Check_Hint));
    public static string SiteCheck_Label => Get(nameof(SiteCheck_Label));
    public static string SiteCheck_Checking => Get(nameof(SiteCheck_Checking));
    public static string SiteCheck_Ms => Get(nameof(SiteCheck_Ms));
    public static string SiteCheck_Seconds => Get(nameof(SiteCheck_Seconds));
    public static string SiteCheck_Answers => Get(nameof(SiteCheck_Answers));
    public static string SiteCheck_Leads => Get(nameof(SiteCheck_Leads));
    public static string SiteCheck_SignIn => Get(nameof(SiteCheck_SignIn));
    public static string SiteCheck_NoPage => Get(nameof(SiteCheck_NoPage));
    public static string SiteCheck_Declines => Get(nameof(SiteCheck_Declines));
    public static string SiteCheck_NotYet => Get(nameof(SiteCheck_NotYet));
    public static string SiteCheck_Silent => Get(nameof(SiteCheck_Silent));
    public static string SiteCheck_TooLong => Get(nameof(SiteCheck_TooLong));
    public static string SiteCheck_NotDone => Get(nameof(SiteCheck_NotDone));
    public static string SiteCheck_Error => Get(nameof(SiteCheck_Error));
    public static string SiteCheck_ErrorInPage => Get(nameof(SiteCheck_ErrorInPage));
    public static string SiteCheck_ErrorUnsaid => Get(nameof(SiteCheck_ErrorUnsaid));
    public static string SiteCheck_At => Get(nameof(SiteCheck_At));
    public static string SiteCheck_Said => Get(nameof(SiteCheck_Said));
    public static string SiteCheck_Cause_StopsToShow => Get(nameof(SiteCheck_Cause_StopsToShow));
    public static string SiteCheck_Cause_StopsToShowItself => Get(nameof(SiteCheck_Cause_StopsToShowItself));
    public static string SiteCheck_Cause_Libraries => Get(nameof(SiteCheck_Cause_Libraries));
    public static string SiteCheck_Cause_Key => Get(nameof(SiteCheck_Cause_Key));
    public static string SiteCheck_Cause_Settings => Get(nameof(SiteCheck_Cause_Settings));
    public static string SiteCheck_Cause_FrontEnd => Get(nameof(SiteCheck_Cause_FrontEnd));
    public static string SiteCheck_Cause_DatabaseStopped => Get(nameof(SiteCheck_Cause_DatabaseStopped));
    public static string SiteCheck_Cause_DatabaseMissing => Get(nameof(SiteCheck_Cause_DatabaseMissing));
    public static string SiteCheck_Cause_DatabaseLogin => Get(nameof(SiteCheck_Cause_DatabaseLogin));
    public static string SiteCheck_Cause_DatabaseLogin_Unnamed => Get(nameof(SiteCheck_Cause_DatabaseLogin_Unnamed));
    public static string SiteCheck_Cause_DatabaseLogin_Plain => Get(nameof(SiteCheck_Cause_DatabaseLogin_Plain));
    public static string SiteCheck_Cause_DatabasePlace => Get(nameof(SiteCheck_Cause_DatabasePlace));
    public static string SiteCheck_Cause_DatabasePlace_Plain => Get(nameof(SiteCheck_Cause_DatabasePlace_Plain));
    public static string SiteCheck_Cause_Tables => Get(nameof(SiteCheck_Cause_Tables));
    public static string SiteCheck_Cause_Extension => Get(nameof(SiteCheck_Cause_Extension));
    public static string SiteCheck_Cause_Version => Get(nameof(SiteCheck_Cause_Version));
    public static string SiteCheck_Cause_Write => Get(nameof(SiteCheck_Cause_Write));
    public static string SiteCheck_Cause_ProgramStopped => Get(nameof(SiteCheck_Cause_ProgramStopped));
    public static string SiteCheck_Cause_ProgramSilent => Get(nameof(SiteCheck_Cause_ProgramSilent));
    public static string SiteCheck_Cause_ServerStopped => Get(nameof(SiteCheck_Cause_ServerStopped));
    public static string SiteCheck_Cause_RuntimeStopped => Get(nameof(SiteCheck_Cause_RuntimeStopped));
    public static string SiteCheck_Cause_NoFirstPage => Get(nameof(SiteCheck_Cause_NoFirstPage));
    public static string SiteCheck_Cause_NoAccess => Get(nameof(SiteCheck_Cause_NoAccess));
    public static string SiteCheck_Do_Tables => Get(nameof(SiteCheck_Do_Tables));
    public static string SiteCheck_Do_Version => Get(nameof(SiteCheck_Do_Version));
    public static string SiteCheck_Do_FindVersion => Get(nameof(SiteCheck_Do_FindVersion));
    public static string SiteCheck_Do_Settings => Get(nameof(SiteCheck_Do_Settings));
    public static string SiteCheck_Tables_Title => Get(nameof(SiteCheck_Tables_Title));
    public static string SiteCheck_Tables_Message => Get(nameof(SiteCheck_Tables_Message));
    public static string SiteCheck_Tables_Done => Get(nameof(SiteCheck_Tables_Done));
    public static string Fix_TurnOnModule => Get(nameof(Fix_TurnOnModule));
    public static string Fix_TurnOnModule_Doing => Get(nameof(Fix_TurnOnModule_Doing));
    public static string Problem_PageProblemsUnreadable => Get(nameof(Problem_PageProblemsUnreadable));
    public static string Settings_SiteCheck_Heading => Get(nameof(Settings_SiteCheck_Heading));
    public static string Settings_SiteCheck_Description => Get(nameof(Settings_SiteCheck_Description));
    public static string Settings_SiteCheck_Switch => Get(nameof(Settings_SiteCheck_Switch));
    public static string Projects_AddCommand_Heading => Get(nameof(Projects_AddCommand_Heading));
    public static string Projects_Choice_New => Get(nameof(Projects_Choice_New));
    public static string Projects_Choice_Folder => Get(nameof(Projects_Choice_Folder));
    public static string Projects_Choice_Import => Get(nameof(Projects_Choice_Import));
    public static string Projects_Shared_Chip => Get(nameof(Projects_Shared_Chip));
    public static string NewProject_Kind => Get(nameof(NewProject_Kind));
    public static string Projects_Processes_None => Get(nameof(Projects_Processes_None));
    public static string Import_Over => Get(nameof(Import_Over));
    public static string Import_Show => Get(nameof(Import_Show));
    public static string Projects_Address => Get(nameof(Projects_Address));
    public static string Projects_Title => Get(nameof(Projects_Title));
    public static string Projects_Description => Get(nameof(Projects_Description));
    public static string Projects_Refresh => Get(nameof(Projects_Refresh));
    public static string Projects_LoadFailed => Get(nameof(Projects_LoadFailed));
    public static string Projects_Add_Heading => Get(nameof(Projects_Add_Heading));
    public static string Projects_Field_Name => Get(nameof(Projects_Field_Name));
    public static string Projects_Field_Location => Get(nameof(Projects_Field_Location));
    public static string Projects_Browse => Get(nameof(Projects_Browse));
    public static string Projects_Browse_Title => Get(nameof(Projects_Browse_Title));
    public static string Projects_Field_Type => Get(nameof(Projects_Field_Type));
    public static string Projects_Field_Type_Help => Get(nameof(Projects_Field_Type_Help));
    public static string Projects_Register => Get(nameof(Projects_Register));
    public static string Projects_RegisterFailed => Get(nameof(Projects_RegisterFailed));
    public static string Projects_Field_Environment => Get(nameof(Projects_Field_Environment));
    public static string Projects_NoEnvironment => Get(nameof(Projects_NoEnvironment));
    public static string Projects_AssignEnvironment => Get(nameof(Projects_AssignEnvironment));
    public static string Projects_AssignFailed => Get(nameof(Projects_AssignFailed));
    public static string Projects_Verify => Get(nameof(Projects_Verify));
    public static string Projects_VerifyFailed => Get(nameof(Projects_VerifyFailed));
    public static string Projects_Requirements_Satisfied => Get(nameof(Projects_Requirements_Satisfied));
    public static string Projects_Remove_Heading => Get(nameof(Projects_Remove_Heading));
    public static string Projects_Remove_Hint => Get(nameof(Projects_Remove_Hint));
    public static string Projects_Remove => Get(nameof(Projects_Remove));
    public static string Projects_RemoveFailed => Get(nameof(Projects_RemoveFailed));
    public static string Projects_DatabaseDeleted => Get(nameof(Projects_DatabaseDeleted));
    public static string Projects_Identification_ManualRequired =>
        Get(nameof(Projects_Identification_ManualRequired));
    public static string Projects_PublicFolder_Heading => Get(nameof(Projects_PublicFolder_Heading));
    public static string Projects_PublicFolder_Hint => Get(nameof(Projects_PublicFolder_Hint));
    public static string Projects_PublicFolder_Found => Get(nameof(Projects_PublicFolder_Found));
    public static string Projects_PublicFolder_Title => Get(nameof(Projects_PublicFolder_Title));
    public static string Projects_PublicFolder_Choose => Get(nameof(Projects_PublicFolder_Choose));
    public static string Projects_PublicFolder_Find => Get(nameof(Projects_PublicFolder_Find));
    public static string Projects_PublicFolder_Outside => Get(nameof(Projects_PublicFolder_Outside));


    public static string Projects_ConfigurationSaveFailed => Get(nameof(Projects_ConfigurationSaveFailed));

    // Project Operations (T-308; `04`; CR-43, CR-46).
    public static string Projects_Start => Get(nameof(Projects_Start));
    public static string Projects_Stop => Get(nameof(Projects_Stop));
    public static string Projects_Restart => Get(nameof(Projects_Restart));
    public static string Projects_StartFailed => Get(nameof(Projects_StartFailed));
    public static string Projects_StopFailed => Get(nameof(Projects_StopFailed));
    public static string Projects_RestartFailed => Get(nameof(Projects_RestartFailed));
    public static string Settings_Https_Heading => Get(nameof(Settings_Https_Heading));
    public static string Settings_Https_Description => Get(nameof(Settings_Https_Description));
    public static string Settings_Https_On => Get(nameof(Settings_Https_On));
    public static string Settings_Https_Off => Get(nameof(Settings_Https_Off));
    public static string Settings_Https_TurnOn => Get(nameof(Settings_Https_TurnOn));
    public static string Settings_Https_TurnOff => Get(nameof(Settings_Https_TurnOff));
    public static string Settings_Https_Waiting => Get(nameof(Settings_Https_Waiting));
    public static string Settings_Https_Refused => Get(nameof(Settings_Https_Refused));
    public static string Settings_Https_TurnedOn => Get(nameof(Settings_Https_TurnedOn));
    public static string Settings_Https_TurnedOff => Get(nameof(Settings_Https_TurnedOff));
    public static string Services_Port => Get(nameof(Services_Port));
    public static string Services_Outside => Get(nameof(Services_Outside));
    public static string Services_Summary => Get(nameof(Services_Summary));
    public static string Services_Starting => Get(nameof(Services_Starting));
    public static string Services_Stopping => Get(nameof(Services_Stopping));
    public static string Services_Restarting => Get(nameof(Services_Restarting));
    public static string Services_ControlFailed => Get(nameof(Services_ControlFailed));
    public static string Services_DidNotStart => Get(nameof(Services_DidNotStart));
    public static string Services_DidNotStart_Silent => Get(nameof(Services_DidNotStart_Silent));
    public static string Services_ShowLog => Get(nameof(Services_ShowLog));
    public static string Services_OpenSettingsFile => Get(nameof(Services_OpenSettingsFile));
    public static string Services_ShowDetails => Get(nameof(Services_ShowDetails));
    public static string Projects_RuntimeChanged => Get(nameof(Projects_RuntimeChanged));
    public static string Projects_OpenTerminal => Get(nameof(Projects_OpenTerminal));
    public static string Projects_TerminalFailed => Get(nameof(Projects_TerminalFailed));
    public static string Projects_ReadyToStart => Get(nameof(Projects_ReadyToStart));
    public static string Projects_NeedsPackages => Get(nameof(Projects_NeedsPackages));
    public static string Projects_NeedsPackages_And => Get(nameof(Projects_NeedsPackages_And));
    public static string Projects_NeedsPackages_Or => Get(nameof(Projects_NeedsPackages_Or));
    public static string Projects_Recognised => Get(nameof(Projects_Recognised));
    public static string Projects_NoAddress => Get(nameof(Projects_NoAddress));
    public static string Projects_OpenSite => Get(nameof(Projects_OpenSite));

    // The Environments screen (T-304; `05`; CR-2). EnvironmentStatus_* is keyed the same
    // way, resolved by DevServer.App.Presentation.EnvironmentText.
    public static string Environments_Title => Get(nameof(Environments_Title));
    public static string Environments_Description => Get(nameof(Environments_Description));
    public static string Environments_Refresh => Get(nameof(Environments_Refresh));
    public static string Environments_LoadFailed => Get(nameof(Environments_LoadFailed));
    public static string Environments_Create_Heading => Get(nameof(Environments_Create_Heading));
    public static string Environments_Field_Name => Get(nameof(Environments_Field_Name));
    public static string Environments_Field_Supplies => Get(nameof(Environments_Field_Supplies));
    public static string Environments_AddSupply => Get(nameof(Environments_AddSupply));
    public static string Environments_RemoveSupply => Get(nameof(Environments_RemoveSupply));
    public static string Environments_Create => Get(nameof(Environments_Create));
    public static string Environments_CreateFailed => Get(nameof(Environments_CreateFailed));
    public static string Environments_Empty => Get(nameof(Environments_Empty));
    public static string Environments_Field_CreatedAt => Get(nameof(Environments_Field_CreatedAt));
    public static string Environments_Field_Package => Get(nameof(Environments_Field_Package));
    public static string Environments_Field_Version => Get(nameof(Environments_Field_Version));
    public static string Environments_NoSupplies => Get(nameof(Environments_NoSupplies));
    public static string Environments_UsedBy => Get(nameof(Environments_UsedBy));
    public static string Environments_Unused => Get(nameof(Environments_Unused));

    // Activation (T-309; `05`; CR-46).
    public static string Environments_Activate => Get(nameof(Environments_Activate));
    public static string Environments_Deactivate => Get(nameof(Environments_Deactivate));
    public static string Environments_ActivateFailed => Get(nameof(Environments_ActivateFailed));
    public static string Environments_DeactivateFailed => Get(nameof(Environments_DeactivateFailed));

    /// <summary>
    /// The format an operation that partly took effect is reported in — <c>{0}</c> is what did
    /// not complete, <c>{1}</c> is why. Resolved by
    /// <see cref="DevServer.App.Presentation.OperationText"/>.
    /// </summary>
    public static string Operation_Partial => Get(nameof(Operation_Partial));

    public static string Common_Cancel => Get(nameof(Common_Cancel));

    public static string Common_Close => Get(nameof(Common_Close));
    public static string Common_Remove => Get(nameof(Common_Remove));
    public static string Common_Ok => Get(nameof(Common_Ok));
    public static string Common_Dismiss => Get(nameof(Common_Dismiss));

    public static string Error_Unexpected_Title => Get(nameof(Error_Unexpected_Title));
    public static string Error_Unexpected_Message => Get(nameof(Error_Unexpected_Message));
    public static string Error_Fatal_Title => Get(nameof(Error_Fatal_Title));
    public static string Error_Fatal_Storage => Get(nameof(Error_Fatal_Storage));
    public static string Error_Fatal_Paths => Get(nameof(Error_Fatal_Paths));

    public static string Update_Available => Get(nameof(Update_Available));
    public static string Update_Downloading => Get(nameof(Update_Downloading));
    public static string Update_Installing => Get(nameof(Update_Installing));
    public static string Update_Tooltip => Get(nameof(Update_Tooltip));
    public static string Update_Found => Get(nameof(Update_Found));
    public static string Update_Newest => Get(nameof(Update_Newest));
    public static string Update_Checking => Get(nameof(Update_Checking));
    public static string Update_CheckNow => Get(nameof(Update_CheckNow));
    public static string Update_Confirm_Title => Get(nameof(Update_Confirm_Title));
    public static string Update_Confirm_Message => Get(nameof(Update_Confirm_Message));
    public static string Update_Failed_Title => Get(nameof(Update_Failed_Title));

    public static string NewProject_Open => Get(nameof(NewProject_Open));
    public static string NewProject_Heading => Get(nameof(NewProject_Heading));
    public static string NewProject_Field_Parent => Get(nameof(NewProject_Field_Parent));
    public static string NewProject_Help => Get(nameof(NewProject_Help));
    public static string NewProject_Browse_Title => Get(nameof(NewProject_Browse_Title));
    public static string NewProject_Create => Get(nameof(NewProject_Create));
    public static string NewProject_Failed => Get(nameof(NewProject_Failed));
    public static string NewProject_NeedsPackages => Get(nameof(NewProject_NeedsPackages));
    public static string NewProject_Stage_Preparing => Get(nameof(NewProject_Stage_Preparing));
    public static string NewProject_Stage_Files => Get(nameof(NewProject_Stage_Files));
    public static string NewProject_Stage_Database => Get(nameof(NewProject_Stage_Database));
    public static string NewProject_Stage_Finishing => Get(nameof(NewProject_Stage_Finishing));

    public static string Nav_Databases => Get(nameof(Nav_Databases));
    public static string Databases_Description => Get(nameof(Databases_Description));
    public static string Databases_Schedule_Heading => Get(nameof(Databases_Schedule_Heading));
    public static string Databases_Schedule_Daily => Get(nameof(Databases_Schedule_Daily));
    public static string Databases_Schedule_Weekly => Get(nameof(Databases_Schedule_Weekly));
    public static string Databases_Schedule_Off => Get(nameof(Databases_Schedule_Off));
    public static string Databases_Schedule_Help => Get(nameof(Databases_Schedule_Help));
    public static string Databases_Kept => Get(nameof(Databases_Kept));
    public static string Databases_Folder => Get(nameof(Databases_Folder));
    public static string Databases_Folder_Change => Get(nameof(Databases_Folder_Change));
    public static string Databases_Folder_Title => Get(nameof(Databases_Folder_Title));
    public static string Databases_FolderEmpty => Get(nameof(Databases_FolderEmpty));
    public static string Databases_Empty => Get(nameof(Databases_Empty));
    public static string Databases_Running => Get(nameof(Databases_Running));
    public static string Databases_Stopped => Get(nameof(Databases_Stopped));
    public static string Databases_StartToSee => Get(nameof(Databases_StartToSee));
    public static string Databases_None => Get(nameof(Databases_None));
    public static string Databases_NeedsTools => Get(nameof(Databases_NeedsTools));
    public static string Databases_None_MakesItself => Get(nameof(Databases_None_MakesItself));
    public static string Databases_NoBackup => Get(nameof(Databases_NoBackup));
    public static string Databases_LastBackup => Get(nameof(Databases_LastBackup));
    public static string Databases_Today => Get(nameof(Databases_Today));
    public static string Databases_Yesterday => Get(nameof(Databases_Yesterday));
    public static string Databases_Gone => Get(nameof(Databases_Gone));
    public static string Databases_Backups => Get(nameof(Databases_Backups));
    public static string Databases_BackUp => Get(nameof(Databases_BackUp));
    public static string Databases_Restore => Get(nameof(Databases_Restore));
    public static string Databases_Delete => Get(nameof(Databases_Delete));
    public static string Databases_Reason_Asked => Get(nameof(Databases_Reason_Asked));
    public static string Databases_Reason_Scheduled => Get(nameof(Databases_Reason_Scheduled));
    public static string Databases_Reason_BeforeRestore => Get(nameof(Databases_Reason_BeforeRestore));
    public static string Databases_Reason_BeforeImport => Get(nameof(Databases_Reason_BeforeImport));
    public static string Databases_Reason_BeforeDelete => Get(nameof(Databases_Reason_BeforeDelete));
    public static string Databases_Reason_Rescued => Get(nameof(Databases_Reason_Rescued));
    public static string Databases_Starting => Get(nameof(Databases_Starting));
    public static string Databases_StartFailed => Get(nameof(Databases_StartFailed));
    public static string Databases_BackingUp => Get(nameof(Databases_BackingUp));
    public static string Databases_BackupDone => Get(nameof(Databases_BackupDone));
    public static string Databases_BackupFailed => Get(nameof(Databases_BackupFailed));
    public static string Databases_Restoring => Get(nameof(Databases_Restoring));
    public static string Databases_RestoreDone => Get(nameof(Databases_RestoreDone));
    public static string Databases_RestoreFailed => Get(nameof(Databases_RestoreFailed));
    public static string Databases_Restore_Title => Get(nameof(Databases_Restore_Title));
    public static string Databases_Restore_Message => Get(nameof(Databases_Restore_Message));
    public static string Databases_Delete_Title => Get(nameof(Databases_Delete_Title));
    public static string Databases_Delete_Message => Get(nameof(Databases_Delete_Message));
    public static string Databases_DeleteFailed => Get(nameof(Databases_DeleteFailed));
    public static string Databases_DeletingBackup => Get(nameof(Databases_DeletingBackup));
    public static string Databases_LoadFailed => Get(nameof(Databases_LoadFailed));
    public static string Databases_New => Get(nameof(Databases_New));
    public static string Databases_Import => Get(nameof(Databases_Import));
    public static string Databases_New_Heading => Get(nameof(Databases_New_Heading));
    public static string Databases_Import_Heading => Get(nameof(Databases_Import_Heading));
    public static string Databases_Name => Get(nameof(Databases_Name));
    public static string Databases_Name_Help => Get(nameof(Databases_Name_Help));
    public static string Databases_Name_Taken => Get(nameof(Databases_Name_Taken));
    public static string Databases_Create => Get(nameof(Databases_Create));
    public static string Databases_Creating => Get(nameof(Databases_Creating));
    public static string Databases_Created => Get(nameof(Databases_Created));
    public static string Databases_CreateFailed => Get(nameof(Databases_CreateFailed));
    public static string Databases_Import_File => Get(nameof(Databases_Import_File));
    public static string Databases_Import_OtherFile => Get(nameof(Databases_Import_OtherFile));
    public static string Databases_Import_Into => Get(nameof(Databases_Import_Into));
    public static string Databases_Import_Note => Get(nameof(Databases_Import_Note));
    public static string Databases_Import_IntoNew => Get(nameof(Databases_Import_IntoNew));
    public static string Databases_Import_Start => Get(nameof(Databases_Import_Start));
    public static string Databases_Import_Title => Get(nameof(Databases_Import_Title));
    public static string Databases_Import_Filter => Get(nameof(Databases_Import_Filter));
    public static string Databases_Import_OwnFilter => Get(nameof(Databases_Import_OwnFilter));
    public static string Databases_Import_Ask_Title => Get(nameof(Databases_Import_Ask_Title));
    public static string Databases_Import_Ask_Message => Get(nameof(Databases_Import_Ask_Message));
    public static string Databases_Import_Replace => Get(nameof(Databases_Import_Replace));
    public static string Databases_Import_Add => Get(nameof(Databases_Import_Add));
    public static string Databases_Import_Checking => Get(nameof(Databases_Import_Checking));
    public static string Databases_Import_Saving => Get(nameof(Databases_Import_Saving));
    public static string Databases_Import_Importing => Get(nameof(Databases_Import_Importing));
    public static string Databases_Import_Undoing => Get(nameof(Databases_Import_Undoing));
    public static string Databases_ImportDone => Get(nameof(Databases_ImportDone));
    public static string Databases_ImportFailed => Get(nameof(Databases_ImportFailed));
    public static string Databases_ServerSaid => Get(nameof(Databases_ServerSaid));
    public static string Databases_Stopping => Get(nameof(Databases_Stopping));
    public static string Databases_More => Get(nameof(Databases_More));
    public static string Databases_ImportInto => Get(nameof(Databases_ImportInto));
    public static string Databases_Export => Get(nameof(Databases_Export));
    public static string Databases_Export_Title => Get(nameof(Databases_Export_Title));
    public static string Databases_Export_Filter => Get(nameof(Databases_Export_Filter));
    public static string Databases_Export_OwnFilter => Get(nameof(Databases_Export_OwnFilter));
    public static string Databases_Exporting => Get(nameof(Databases_Exporting));
    public static string Databases_ExportDone => Get(nameof(Databases_ExportDone));
    public static string Databases_ExportFailed => Get(nameof(Databases_ExportFailed));
    public static string Databases_Drop => Get(nameof(Databases_Drop));
    public static string Databases_Drop_Title => Get(nameof(Databases_Drop_Title));
    public static string Databases_Drop_Message => Get(nameof(Databases_Drop_Message));
    public static string Databases_Drop_Used => Get(nameof(Databases_Drop_Used));
    public static string Databases_Drop_Confirm => Get(nameof(Databases_Drop_Confirm));
    public static string Databases_Dropping => Get(nameof(Databases_Dropping));
    public static string Databases_Dropped => Get(nameof(Databases_Dropped));
    public static string Databases_DropFailed => Get(nameof(Databases_DropFailed));
    public static string Databases_OpenFailed => Get(nameof(Databases_OpenFailed));
    public static string Databases_Opening => Get(nameof(Databases_Opening));
    public static string Databases_Connection_Add => Get(nameof(Databases_Connection_Add));
    public static string Databases_Connection_Add_Heading => Get(nameof(Databases_Connection_Add_Heading));
    public static string Databases_Connection_Change => Get(nameof(Databases_Connection_Change));
    public static string Databases_Connection_Change_Named => Get(nameof(Databases_Connection_Change_Named));
    public static string Databases_Connection_Change_Heading => Get(nameof(Databases_Connection_Change_Heading));
    public static string Databases_Connection_Remove => Get(nameof(Databases_Connection_Remove));
    public static string Databases_Connection_Remove_Named => Get(nameof(Databases_Connection_Remove_Named));
    public static string Databases_Connection_Remove_Title => Get(nameof(Databases_Connection_Remove_Title));
    public static string Databases_Connection_Remove_Message => Get(nameof(Databases_Connection_Remove_Message));
    public static string Databases_Connection_Kind => Get(nameof(Databases_Connection_Kind));
    public static string Databases_Connection_NotYet => Get(nameof(Databases_Connection_NotYet));
    public static string Databases_Connection_NotInstalled => Get(nameof(Databases_Connection_NotInstalled));
    public static string Databases_Connection_Install => Get(nameof(Databases_Connection_Install));
    public static string Databases_Connection_InstallFailed => Get(nameof(Databases_Connection_InstallFailed));
    public static string Databases_Connection_Programs => Get(nameof(Databases_Connection_Programs));
    public static string Databases_Connection_Needs => Get(nameof(Databases_Connection_Needs));
    public static string Databases_Connection_Host_Instance => Get(nameof(Databases_Connection_Host_Instance));
    public static string Databases_Connection_Host_Port => Get(nameof(Databases_Connection_Host_Port));
    public static string Databases_Connection_Folder => Get(nameof(Databases_Connection_Folder));
    public static string Databases_Connection_Folder_Help => Get(nameof(Databases_Connection_Folder_Help));
    public static string Databases_Connection_Folder_Needed => Get(nameof(Databases_Connection_Folder_Needed));
    public static string Databases_Connection_Folder_Choose => Get(nameof(Databases_Connection_Folder_Choose));
    public static string Databases_Connection_Name => Get(nameof(Databases_Connection_Name));
    public static string Databases_Connection_Name_Taken => Get(nameof(Databases_Connection_Name_Taken));
    public static string Databases_Connection_Host => Get(nameof(Databases_Connection_Host));
    public static string Databases_Connection_Host_Help => Get(nameof(Databases_Connection_Host_Help));
    public static string Databases_Connection_Port => Get(nameof(Databases_Connection_Port));
    public static string Databases_Connection_Port_Help => Get(nameof(Databases_Connection_Port_Help));
    public static string Databases_Connection_Port_Elsewhere => Get(nameof(Databases_Connection_Port_Elsewhere));
    public static string Databases_Connection_User => Get(nameof(Databases_Connection_User));
    public static string Databases_Connection_User_Help => Get(nameof(Databases_Connection_User_Help));
    public static string Databases_Connection_User_Windows => Get(nameof(Databases_Connection_User_Windows));
    public static string Databases_Connection_User_None => Get(nameof(Databases_Connection_User_None));
    public static string Databases_Connection_Password => Get(nameof(Databases_Connection_Password));
    public static string Databases_Connection_Password_Help => Get(nameof(Databases_Connection_Password_Help));
    public static string Databases_Connection_BacksUp => Get(nameof(Databases_Connection_BacksUp));
    public static string Databases_Connection_Encrypted => Get(nameof(Databases_Connection_Encrypted));
    public static string Databases_Connection_Save => Get(nameof(Databases_Connection_Save));
    public static string Databases_Connection_SaveAnyway => Get(nameof(Databases_Connection_SaveAnyway));
    public static string Databases_Connection_Usual => Get(nameof(Databases_Connection_Usual));
    public static string Databases_Connection_Trying => Get(nameof(Databases_Connection_Trying));
    public static string Databases_Connection_Failed => Get(nameof(Databases_Connection_Failed));
    public static string Databases_Connection_SaveFailed => Get(nameof(Databases_Connection_SaveFailed));
    public static string Databases_Connection_Windows => Get(nameof(Databases_Connection_Windows));
    public static string Databases_Connection_Answers => Get(nameof(Databases_Connection_Answers));
    public static string Databases_Connection_Silent => Get(nameof(Databases_Connection_Silent));
    public static string Databases_Connection_Careful => Get(nameof(Databases_Connection_Careful));

    public static string Import_Open => Get(nameof(Import_Open));
    public static string Import_Heading => Get(nameof(Import_Heading));
    public static string Import_Help => Get(nameof(Import_Help));
    public static string Import_Looking => Get(nameof(Import_Looking));
    public static string Import_NoneFound => Get(nameof(Import_NoneFound));
    public static string Import_ChooseTool => Get(nameof(Import_ChooseTool));
    public static string Import_Tool_Title => Get(nameof(Import_Tool_Title));
    public static string Import_NotATool => Get(nameof(Import_NotATool));
    public static string Import_Sites => Get(nameof(Import_Sites));
    public static string Import_SiteUnknown => Get(nameof(Import_SiteUnknown));
    public static string Import_Field_Parent => Get(nameof(Import_Field_Parent));
    public static string Import_Parent_Title => Get(nameof(Import_Parent_Title));
    public static string Import_Start => Get(nameof(Import_Start));
    public static string Import_Working => Get(nameof(Import_Working));
    public static string Import_Stage_Reading => Get(nameof(Import_Stage_Reading));
    public static string Import_Stage_Database => Get(nameof(Import_Stage_Database));
    public static string Import_Stage_Site => Get(nameof(Import_Stage_Site));
    public static string Import_Stage_SiteFiles => Get(nameof(Import_Stage_SiteFiles));
    public static string Import_NeedsServer => Get(nameof(Import_NeedsServer));
    public static string Import_SiteDone => Get(nameof(Import_SiteDone));
    public static string Import_SiteDoneCheck => Get(nameof(Import_SiteDoneCheck));
    public static string Import_DatabaseDone => Get(nameof(Import_DatabaseDone));
    public static string Import_ItemFailed => Get(nameof(Import_ItemFailed));
    public static string Import_Failed => Get(nameof(Import_Failed));
    public static string Import_LeftOut_Folders => Get(nameof(Import_LeftOut_Folders));
    public static string Import_LeftOut_Links => Get(nameof(Import_LeftOut_Links));
    public static string Import_LeftOut_Events => Get(nameof(Import_LeftOut_Events));
    public static string Import_LeftOut_EventsUnknown => Get(nameof(Import_LeftOut_EventsUnknown));
    public static string Import_LeftOut_Options => Get(nameof(Import_LeftOut_Options));
    public static string Import_LeftOut_More => Get(nameof(Import_LeftOut_More));

    public static string Fix_ChangePort => Get(nameof(Fix_ChangePort));
    public static string Fix_ChangePort_Doing => Get(nameof(Fix_ChangePort_Doing));
    public static string Fix_StopOther => Get(nameof(Fix_StopOther));
    public static string Fix_StopOther_Doing => Get(nameof(Fix_StopOther_Doing));
    public static string Fix_StartOther => Get(nameof(Fix_StartOther));
    public static string Fix_StartOther_Doing => Get(nameof(Fix_StartOther_Doing));
    public static string Fix_Repair => Get(nameof(Fix_Repair));
    public static string Fix_Repair_Doing => Get(nameof(Fix_Repair_Doing));
    public static string Fix_Rescue => Get(nameof(Fix_Rescue));
    public static string Fix_Rescue_Doing => Get(nameof(Fix_Rescue_Doing));
    public static string Rescue_Title => Get(nameof(Rescue_Title));
    public static string Rescue_Message => Get(nameof(Rescue_Message));
    public static string Rescue_Confirm => Get(nameof(Rescue_Confirm));
    public static string Rescue_Copying => Get(nameof(Rescue_Copying));
    public static string Rescue_Reading => Get(nameof(Rescue_Reading));
    public static string Rescue_Filling => Get(nameof(Rescue_Filling));
    public static string Rescue_Done_Title => Get(nameof(Rescue_Done_Title));
    public static string Rescue_Done_Whole => Get(nameof(Rescue_Done_Whole));
    public static string Rescue_Done_Part => Get(nameof(Rescue_Done_Part));
    public static string Rescue_Done_Lost => Get(nameof(Rescue_Done_Lost));
    public static string Rescue_Done_Extras => Get(nameof(Rescue_Done_Extras));
    public static string Rescue_Done_Folder => Get(nameof(Rescue_Done_Folder));
    public static string Fix_Install => Get(nameof(Fix_Install));
    public static string Fix_Install_Doing => Get(nameof(Fix_Install_Doing));
    public static string Fix_Install_Percent => Get(nameof(Fix_Install_Percent));
    public static string Fix_ChooseEnvironment => Get(nameof(Fix_ChooseEnvironment));
    public static string Fix_ChooseEnvironment_Doing => Get(nameof(Fix_ChooseEnvironment_Doing));
    public static string Fix_Failed => Get(nameof(Fix_Failed));

    public static string Projects_Blueprint_Save => Get(nameof(Projects_Blueprint_Save));
    public static string Projects_Blueprint_Saved => Get(nameof(Projects_Blueprint_Saved));
    public static string Projects_Blueprint_SaveFailed => Get(nameof(Projects_Blueprint_SaveFailed));
    public static string Projects_Blueprint_Build => Get(nameof(Projects_Blueprint_Build));
    public static string Projects_Blueprint_Found => Get(nameof(Projects_Blueprint_Found));
    public static string Projects_Blueprint_Failed => Get(nameof(Projects_Blueprint_Failed));
    public static string Projects_Blueprint_Done => Get(nameof(Projects_Blueprint_Done));
    public static string Projects_Blueprint_Replaced => Get(nameof(Projects_Blueprint_Replaced));

    public static string Settings_Names_Heading => Get(nameof(Settings_Names_Heading));
    public static string Settings_Names_Description => Get(nameof(Settings_Names_Description));
    public static string Settings_Names_TurnOn => Get(nameof(Settings_Names_TurnOn));
    public static string Settings_Names_TurnOff => Get(nameof(Settings_Names_TurnOff));
    public static string Settings_Names_TurnedOn => Get(nameof(Settings_Names_TurnedOn));
    public static string Settings_Names_TurnedOff => Get(nameof(Settings_Names_TurnedOff));
    public static string Projects_ShortNameMissing => Get(nameof(Projects_ShortNameMissing));

    public static string PackageDescription_MongoDb => Get(nameof(PackageDescription_MongoDb));
    public static string PackageDescription_MongoDbTools => Get(nameof(PackageDescription_MongoDbTools));

    public static string PackageDescription_Garnet => Get(nameof(PackageDescription_Garnet));
    public static string PackageDescription_DotNet => Get(nameof(PackageDescription_DotNet));
    public static string Packages_Module_Redis_Hint => Get(nameof(Packages_Module_Redis_Hint));
    public static string Packages_Module_Mongodb_Hint => Get(nameof(Packages_Module_Mongodb_Hint));

    public static string Nav_Dumps => Get(nameof(Nav_Dumps));
    public static string Dumps_Title => Get(nameof(Dumps_Title));
    public static string Dumps_Description => Get(nameof(Dumps_Description));
    public static string Dumps_On => Get(nameof(Dumps_On));
    public static string Dumps_On_Hint => Get(nameof(Dumps_On_Hint));
    public static string Dumps_Off => Get(nameof(Dumps_Off));
    public static string Dumps_Off_Hint => Get(nameof(Dumps_Off_Hint));
    public static string Dumps_TurnOn => Get(nameof(Dumps_TurnOn));
    public static string Dumps_TurnOff => Get(nameof(Dumps_TurnOff));
    public static string Dumps_Clear => Get(nameof(Dumps_Clear));
    public static string Dumps_Empty_Off => Get(nameof(Dumps_Empty_Off));
    public static string Dumps_Empty_On => Get(nameof(Dumps_Empty_On));
    public static string Dumps_NoneInstalled => Get(nameof(Dumps_NoneInstalled));
    public static string Dumps_NeedsRepair => Get(nameof(Dumps_NeedsRepair));
    public static string Dumps_Ended => Get(nameof(Dumps_Ended));
    public static string Dumps_Shortened => Get(nameof(Dumps_Shortened));
    public static string Dumps_Copy => Get(nameof(Dumps_Copy));
    public static string Dumps_OpenFile => Get(nameof(Dumps_OpenFile));
    public static string Dumps_LoadFailed => Get(nameof(Dumps_LoadFailed));
    public static string Dumps_CopyFailed => Get(nameof(Dumps_CopyFailed));
    public static string Dumps_OpenFailed => Get(nameof(Dumps_OpenFailed));

    public static string PackageDescription_Cloudflared => Get(nameof(PackageDescription_Cloudflared));
    public static string Projects_Share => Get(nameof(Projects_Share));
    public static string Projects_Share_Confirm_Title => Get(nameof(Projects_Share_Confirm_Title));
    public static string Projects_Share_Confirm_Message => Get(nameof(Projects_Share_Confirm_Message));
    public static string Projects_Share_Confirm_Download => Get(nameof(Projects_Share_Confirm_Download));
    public static string Projects_Share_Opening => Get(nameof(Projects_Share_Opening));
    public static string Projects_Share_Failed => Get(nameof(Projects_Share_Failed));
    public static string Projects_Share_Now => Get(nameof(Projects_Share_Now));
    public static string Projects_Share_Hint => Get(nameof(Projects_Share_Hint));
    public static string Projects_Share_Copy => Get(nameof(Projects_Share_Copy));
    public static string Projects_Share_Stop => Get(nameof(Projects_Share_Stop));
    public static string Projects_Share_Ended => Get(nameof(Projects_Share_Ended));

    public static string Settings_Ai_Heading => Get(nameof(Settings_Ai_Heading));
    public static string Settings_Ai_Description => Get(nameof(Settings_Ai_Description));
    public static string Settings_Ai_Claude => Get(nameof(Settings_Ai_Claude));
    public static string Settings_Ai_Other => Get(nameof(Settings_Ai_Other));
    public static string Settings_Ai_Copy => Get(nameof(Settings_Ai_Copy));
    public static string Settings_Ai_Copied => Get(nameof(Settings_Ai_Copied));

    public static string Diagnostics_Severity_Critical => Get(nameof(Diagnostics_Severity_Critical));
    public static string Diagnostics_Severity_Error => Get(nameof(Diagnostics_Severity_Error));
    public static string Diagnostics_Severity_Warning => Get(nameof(Diagnostics_Severity_Warning));
    public static string Diagnostics_Severity_Information => Get(nameof(Diagnostics_Severity_Information));

    public static string Packages_NextLine => Get(nameof(Packages_NextLine));
    public static string Packages_NextLine_Database => Get(nameof(Packages_NextLine_Database));
    public static string Packages_NextLine_Install => Get(nameof(Packages_NextLine_Install));
    public static string Packages_Update_AlreadyNewest => Get(nameof(Packages_Update_AlreadyNewest));


    public static string Packages_Filter_All => Get(nameof(Packages_Filter_All));
    public static string Packages_Filter_Installed => Get(nameof(Packages_Filter_Installed));
    public static string Packages_Filter_Updates => Get(nameof(Packages_Filter_Updates));
    public static string Packages_Filter_UpdatesCount => Get(nameof(Packages_Filter_UpdatesCount));
    public static string Packages_NothingMatches => Get(nameof(Packages_NothingMatches));

    public static string Packages_Update_Projects => Get(nameof(Packages_Update_Projects));
    public static string Packages_Update_Projects_More => Get(nameof(Packages_Update_Projects_More));
    public static string Packages_Outcome_Projects_Moved => Get(nameof(Packages_Outcome_Projects_Moved));
    public static string Packages_Outcome_Projects_Line => Get(nameof(Packages_Outcome_Projects_Line));
    public static string Packages_Outcome_Projects_Failed => Get(nameof(Packages_Outcome_Projects_Failed));
    public static string Packages_Outcome_Updated_Replaced => Get(nameof(Packages_Outcome_Updated_Replaced));

    public static string Packages_Version_Ended => Get(nameof(Packages_Version_Ended));

    public static string Packages_Outcome_Default_Moved => Get(nameof(Packages_Outcome_Default_Moved));
    public static string Projects_Runtime_None => Get(nameof(Projects_Runtime_None));

    public static string Process_App => Get(nameof(Process_App));
    public static string Process_Queue => Get(nameof(Process_Queue));
    public static string Process_Schedule => Get(nameof(Process_Schedule));
    public static string Process_Vite => Get(nameof(Process_Vite));
    public static string Process_Reverb => Get(nameof(Process_Reverb));
    public static string Projects_Processes_Heading => Get(nameof(Projects_Processes_Heading));
    public static string Projects_Processes_Description => Get(nameof(Projects_Processes_Description));
    public static string Projects_Processes_Running => Get(nameof(Projects_Processes_Running));
    public static string Projects_Processes_Off => Get(nameof(Projects_Processes_Off));
    public static string Projects_Processes_Waiting => Get(nameof(Projects_Processes_Waiting));
    public static string Projects_Processes_Ended => Get(nameof(Projects_Processes_Ended));
    public static string Projects_Processes_Name => Get(nameof(Projects_Processes_Name));
    public static string Projects_Processes_Command => Get(nameof(Projects_Processes_Command));
    public static string Projects_Processes_Command_Hint => Get(nameof(Projects_Processes_Command_Hint));
    public static string Projects_Processes_App_Hint => Get(nameof(Projects_Processes_App_Hint));
    public static string Projects_Processes_Port => Get(nameof(Projects_Processes_Port));
    public static string Projects_Processes_Add => Get(nameof(Projects_Processes_Add));
    public static string Projects_Processes_Save => Get(nameof(Projects_Processes_Save));
    public static string Projects_Processes_Change => Get(nameof(Projects_Processes_Change));
    public static string Projects_Processes_Remove => Get(nameof(Projects_Processes_Remove));
    public static string Projects_Processes_Log => Get(nameof(Projects_Processes_Log));
    public static string Projects_Processes_Failed => Get(nameof(Projects_Processes_Failed));

    public static string PackageDescription_Rust => Get(nameof(PackageDescription_Rust));
    public static string PackageDescription_W64Devkit => Get(nameof(PackageDescription_W64Devkit));
    public static string PackageDescription_LaravelCli => Get(nameof(PackageDescription_LaravelCli));
    public static string NewProject_TakesLong => Get(nameof(NewProject_TakesLong));

    public static string Home_Services_Running => Get(nameof(Home_Services_Running));
    public static string Home_Services_NoneRunning => Get(nameof(Home_Services_NoneRunning));
    public static string Home_Services_Last => Get(nameof(Home_Services_Last));
    public static string Home_Services_StartAgain => Get(nameof(Home_Services_StartAgain));
    public static string Home_Services_UsedBy => Get(nameof(Home_Services_UsedBy));

    public static string Home_Services_Versions => Get(nameof(Home_Services_Versions));
    public static string Home_Services_NamesMore => Get(nameof(Home_Services_NamesMore));
    public static string Home_Services_Unused => Get(nameof(Home_Services_Unused));
    public static string Home_Services_Older => Get(nameof(Home_Services_Older));
    public static string Home_Services_Start => Get(nameof(Home_Services_Start));

    public static string Packages_Value_Key => Get(nameof(Packages_Value_Key));
    public static string Packages_Value_Key_Hint => Get(nameof(Packages_Value_Key_Hint));
    public static string Packages_Place_Address_Meilisearch_Hint => Get(nameof(Packages_Place_Address_Meilisearch_Hint));

    public static string Nav_Downloads => Get(nameof(Nav_Downloads));
    public static string Downloads_Title => Get(nameof(Downloads_Title));
    public static string Downloads_Description => Get(nameof(Downloads_Description));
    public static string Downloads_Current => Get(nameof(Downloads_Current));
    public static string Downloads_NoneCurrent => Get(nameof(Downloads_NoneCurrent));
    public static string Downloads_Together => Get(nameof(Downloads_Together));
    public static string Downloads_Earlier => Get(nameof(Downloads_Earlier));
    public static string Downloads_NoneEarlier => Get(nameof(Downloads_NoneEarlier));
    public static string Downloads_Clear => Get(nameof(Downloads_Clear));
    public static string Downloads_Clear_Confirm => Get(nameof(Downloads_Clear_Confirm));
    public static string Downloads_Stop => Get(nameof(Downloads_Stop));
    public static string Downloads_Pause => Get(nameof(Downloads_Pause));
    public static string Downloads_Resume => Get(nameof(Downloads_Resume));
    public static string Downloads_Paused => Get(nameof(Downloads_Paused));
    public static string Downloads_Paused_Note => Get(nameof(Downloads_Paused_Note));
    public static string Downloads_BeganAgain => Get(nameof(Downloads_BeganAgain));
    public static string Downloads_Unreachable => Get(nameof(Downloads_Unreachable));
    public static string Nav_Downloads_Running => Get(nameof(Nav_Downloads_Running));
    public static string Nav_Downloads_Paused => Get(nameof(Nav_Downloads_Paused));
    public static string Nav_Downloads_Finished => Get(nameof(Nav_Downloads_Finished));
    public static string Nav_Downloads_Failed => Get(nameof(Nav_Downloads_Failed));
    public static string Packages_Progress_Paused => Get(nameof(Packages_Progress_Paused));
    public static string Work_Install => Get(nameof(Work_Install));
    public static string Work_Update => Get(nameof(Work_Update));
    public static string Work_Remove => Get(nameof(Work_Remove));
    public static string Work_Repair => Get(nameof(Work_Repair));
    public static string Work_Now => Get(nameof(Work_Now));
    public static string Work_ShowDownloads => Get(nameof(Work_ShowDownloads));
    public static string Downloads_Connecting => Get(nameof(Downloads_Connecting));
    public static string Downloads_Checking => Get(nameof(Downloads_Checking));
    public static string Downloads_PerSecond => Get(nameof(Downloads_PerSecond));
    public static string Downloads_Progress => Get(nameof(Downloads_Progress));
    public static string Downloads_SizeOf => Get(nameof(Downloads_SizeOf));
    public static string Downloads_Left => Get(nameof(Downloads_Left));
    public static string Downloads_Hours => Get(nameof(Downloads_Hours));
    public static string Downloads_Minutes => Get(nameof(Downloads_Minutes));
    public static string Downloads_WholeMinutes => Get(nameof(Downloads_WholeMinutes));
    public static string Downloads_Seconds => Get(nameof(Downloads_Seconds));
    public static string Downloads_Chart => Get(nameof(Downloads_Chart));
    public static string Downloads_Chart_Point => Get(nameof(Downloads_Chart_Point));
    public static string Downloads_Ago => Get(nameof(Downloads_Ago));
    public static string Downloads_Now => Get(nameof(Downloads_Now));
    public static string Downloads_Average => Get(nameof(Downloads_Average));
    public static string Downloads_Highest => Get(nameof(Downloads_Highest));
    public static string Downloads_From => Get(nameof(Downloads_From));
    public static string Downloads_File => Get(nameof(Downloads_File));
    public static string Downloads_Started => Get(nameof(Downloads_Started));
    public static string Downloads_Column_Name => Get(nameof(Downloads_Column_Name));
    public static string Downloads_Column_Size => Get(nameof(Downloads_Column_Size));
    public static string Downloads_Column_Speed => Get(nameof(Downloads_Column_Speed));
    public static string Downloads_Column_Took => Get(nameof(Downloads_Column_Took));
    public static string Downloads_Column_Result => Get(nameof(Downloads_Column_Result));
    public static string Downloads_None => Get(nameof(Downloads_None));
    public static string Downloads_Completed => Get(nameof(Downloads_Completed));
    public static string Downloads_Stopped => Get(nameof(Downloads_Stopped));
    public static string Downloads_Failed => Get(nameof(Downloads_Failed));
    public static string Problem_DownloadHistoryUnavailable => Get(nameof(Problem_DownloadHistoryUnavailable));
    public static string Tray_Open => Get(nameof(Tray_Open));
    public static string Tray_Quit => Get(nameof(Tray_Quit));
    public static string Packages_Install_Beside_Title => Get(nameof(Packages_Install_Beside_Title));
    public static string Packages_Install_Beside => Get(nameof(Packages_Install_Beside));
    public static string Running_InstallPackage => Get(nameof(Running_InstallPackage));
    public static string Running_UpdatePackage => Get(nameof(Running_UpdatePackage));
    public static string Running_RemovePackage => Get(nameof(Running_RemovePackage));
    public static string Running_RepairPackage => Get(nameof(Running_RepairPackage));
    public static string Running_BackUpDatabase => Get(nameof(Running_BackUpDatabase));
    public static string Running_RestoreDatabase => Get(nameof(Running_RestoreDatabase));
    public static string Running_Import => Get(nameof(Running_Import));
    public static string Running_CreateProject => Get(nameof(Running_CreateProject));
    public static string Running_PrepareProject => Get(nameof(Running_PrepareProject));
    public static string Running_MoveProjects => Get(nameof(Running_MoveProjects));
    public static string Leaving_Title => Get(nameof(Leaving_Title));
    public static string Leaving_Question => Get(nameof(Leaving_Question));
    public static string Leaving_Question_CannotStop => Get(nameof(Leaving_Question_CannotStop));
    public static string Leaving_Wait => Get(nameof(Leaving_Wait));
    public static string Leaving_Stop => Get(nameof(Leaving_Stop));
    public static string Leaving_Stay => Get(nameof(Leaving_Stay));
    public static string Leaving_And => Get(nameof(Leaving_And));
    public static string Leaving_Waiting => Get(nameof(Leaving_Waiting));
    public static string Leaving_Waiting_CannotStop => Get(nameof(Leaving_Waiting_CannotStop));
    public static string Leaving_Stopping => Get(nameof(Leaving_Stopping));
    public static string Leaving_Closing => Get(nameof(Leaving_Closing));
    public static string Leaving_NotStopped => Get(nameof(Leaving_NotStopped));
    public static string UnfinishedRestore_Title => Get(nameof(UnfinishedRestore_Title));
    public static string UnfinishedRestore_Message => Get(nameof(UnfinishedRestore_Message));
    public static string UnfinishedRestore_NothingSaved => Get(nameof(UnfinishedRestore_NothingSaved));
    public static string UnfinishedRestore_PutBack => Get(nameof(UnfinishedRestore_PutBack));
    public static string UnfinishedRestore_Leave => Get(nameof(UnfinishedRestore_Leave));
    public static string UnfinishedRestore_NoServer => Get(nameof(UnfinishedRestore_NoServer));
    public static string UnfinishedRestore_Failed => Get(nameof(UnfinishedRestore_Failed));
    public static string UnfinishedRestore_Done_Title => Get(nameof(UnfinishedRestore_Done_Title));
    public static string UnfinishedRestore_Done => Get(nameof(UnfinishedRestore_Done));
    public static string Projects_Prepare => Get(nameof(Projects_Prepare));
    public static string Projects_NotReady => Get(nameof(Projects_NotReady));
    public static string Projects_NotReady_Missing => Get(nameof(Projects_NotReady_Missing));
    public static string Projects_Prepare_ProgramFailed => Get(nameof(Projects_Prepare_ProgramFailed));
    public static string Projects_Prepared => Get(nameof(Projects_Prepared));
    public static string Projects_Prepared_Database => Get(nameof(Projects_Prepared_Database));
    public static string Projects_Added => Get(nameof(Projects_Added));
    public static string Projects_Added_Unknown => Get(nameof(Projects_Added_Unknown));
    public static string Projects_Need_Interrupted => Get(nameof(Projects_Need_Interrupted));
    public static string Projects_Need_Package => Get(nameof(Projects_Need_Package));
    public static string Projects_Need_Program => Get(nameof(Projects_Need_Program));
    public static string Projects_Need_Folder => Get(nameof(Projects_Need_Folder));
    public static string Projects_Need_Folder_NoList => Get(nameof(Projects_Need_Folder_NoList));
    public static string Projects_Need_Unbuilt => Get(nameof(Projects_Need_Unbuilt));
    public static string Projects_Need_Settings => Get(nameof(Projects_Need_Settings));
    public static string Projects_Need_Settings_NoSource => Get(nameof(Projects_Need_Settings_NoSource));
    public static string Projects_Need_Key => Get(nameof(Projects_Need_Key));
    public static string Projects_Need_Database => Get(nameof(Projects_Need_Database));
    public static string Projects_Need_Database_Named => Get(nameof(Projects_Need_Database_Named));
    public static string Projects_Need_DatabaseUnseen => Get(nameof(Projects_Need_DatabaseUnseen));
    public static string Projects_Need_DatabaseElsewhere => Get(nameof(Projects_Need_DatabaseElsewhere));
    public static string Projects_Logs => Get(nameof(Projects_Logs));
    public static string Logs_Off => Get(nameof(Logs_Off));
    public static string Logs_NotYet => Get(nameof(Logs_NotYet));
    public static string Logs_TurnOn => Get(nameof(Logs_TurnOn));
    public static string Logs_TurnOn_Hint => Get(nameof(Logs_TurnOn_Hint));
    public static string Logs_TurnOn_ByHand => Get(nameof(Logs_TurnOn_ByHand));
    public static string Logs_Trace_Show => Get(nameof(Logs_Trace_Show));
    public static string Logs_Trace_Hide => Get(nameof(Logs_Trace_Hide));
    public static string Problem_EnvironmentInUse => Get(nameof(Problem_EnvironmentInUse));
    public static string Nav_Home => Get(nameof(Nav_Home));
    public static string Home_State_Looking => Get(nameof(Home_State_Looking));
    public static string Home_State_Good => Get(nameof(Home_State_Good));
    public static string Home_State_Good_Note => Get(nameof(Home_State_Good_Note));
    public static string Home_State_Attention => Get(nameof(Home_State_Attention));
    public static string Home_State_Resting => Get(nameof(Home_State_Resting));
    public static string Home_State_Resting_Note => Get(nameof(Home_State_Resting_Note));
    public static string Home_State_Resting_Last => Get(nameof(Home_State_Resting_Last));
    public static string Home_State_New => Get(nameof(Home_State_New));
    public static string Home_State_New_Note => Get(nameof(Home_State_New_Note));
    public static string Home_Projects_All => Get(nameof(Home_Projects_All));
    public static string Home_Projects_AllCount => Get(nameof(Home_Projects_AllCount));
    public static string Home_Fact_Updates => Get(nameof(Home_Fact_Updates));
    public static string Home_Fact_Updates_None => Get(nameof(Home_Fact_Updates_None));
    public static string Home_Fact_Updates_Some => Get(nameof(Home_Fact_Updates_Some));
    public static string Home_Fact_Installed => Get(nameof(Home_Fact_Installed));
    public static string Home_Fact_Backup => Get(nameof(Home_Fact_Backup));
    public static string Home_Fact_Backup_None => Get(nameof(Home_Fact_Backup_None));
    public static string Home_Fact_Backup_Off => Get(nameof(Home_Fact_Backup_Off));
    public static string Home_Fact_Storage => Get(nameof(Home_Fact_Storage));
    public static string Home_Fact_Storage_Note => Get(nameof(Home_Fact_Storage_Note));
    public static string Nav_Mail => Get(nameof(Nav_Mail));
    public static string Nav_Problems => Get(nameof(Nav_Problems));
    public static string Nav_Problems_Server => Get(nameof(Nav_Problems_Server));
    public static string Nav_Problems_Found => Get(nameof(Nav_Problems_Found));
    public static string Nav_Errors => Get(nameof(Nav_Errors));
    public static string Nav_Check => Get(nameof(Nav_Check));
    public static string Running_Heading => Get(nameof(Running_Heading));
    public static string Running_All => Get(nameof(Running_All));
    public static string Running_StopAll => Get(nameof(Running_StopAll));
    public static string Mail_Description => Get(nameof(Mail_Description));
    public static string Mail_Open => Get(nameof(Mail_Open));
    public static string Mail_Opened => Get(nameof(Mail_Opened));
    public static string Mail_SendTo => Get(nameof(Mail_SendTo));
    public static string Mail_Missing => Get(nameof(Mail_Missing));
    public static string Settings_Advanced_Heading => Get(nameof(Settings_Advanced_Heading));
    public static string Settings_Advanced_Show => Get(nameof(Settings_Advanced_Show));
    public static string Settings_Advanced_Hint => Get(nameof(Settings_Advanced_Hint));
    public static string Storage_Heading => Get(nameof(Storage_Heading));
    public static string Storage_Version => Get(nameof(Storage_Version));
    public static string Storage_FreeUp => Get(nameof(Storage_FreeUp));
    public static string Storage_FreeUp_Hint => Get(nameof(Storage_FreeUp_Hint));
    public static string Storage_FreeUp_Title => Get(nameof(Storage_FreeUp_Title));
    public static string Storage_FreeUp_Message => Get(nameof(Storage_FreeUp_Message));
    public static string Storage_FreeUp_Confirm => Get(nameof(Storage_FreeUp_Confirm));
    public static string Storage_FreeUp_Done => Get(nameof(Storage_FreeUp_Done));
    public static string Storage_FreeUp_Busy => Get(nameof(Storage_FreeUp_Busy));
    public static string Storage_FreeUp_Failed => Get(nameof(Storage_FreeUp_Failed));
    public static string Environments_Rename => Get(nameof(Environments_Rename));
    public static string Environments_RenameFailed => Get(nameof(Environments_RenameFailed));
    public static string Environments_Delete => Get(nameof(Environments_Delete));
    public static string Environments_Delete_Title => Get(nameof(Environments_Delete_Title));
    public static string Environments_Delete_Message => Get(nameof(Environments_Delete_Message));
    public static string Environments_DeleteFailed => Get(nameof(Environments_DeleteFailed));
    public static string Dialog_Details => Get(nameof(Dialog_Details));
    public static string Install_Comma => Get(nameof(Install_Comma));
    public static string Install_About => Get(nameof(Install_About));
    public static string Install_MoreThan => Get(nameof(Install_MoreThan));
    public static string NewProject_AlsoInstalls => Get(nameof(NewProject_AlsoInstalls));
    public static string NewProject_WithDatabase => Get(nameof(NewProject_WithDatabase));
    public static string NewProject_Database => Get(nameof(NewProject_Database));
    public static string NewProject_DatabaseModule => Get(nameof(NewProject_DatabaseModule));
    public static string NewProject_InstallAndCreate => Get(nameof(NewProject_InstallAndCreate));
    public static string Approval_Install_One => Get(nameof(Approval_Install_One));
    public static string Approval_Install_Several => Get(nameof(Approval_Install_Several));
    public static string Approval_Installs => Get(nameof(Approval_Installs));
    public static string Approval_Title_NewProject => Get(nameof(Approval_Title_NewProject));
    public static string Approval_Message_NewProject => Get(nameof(Approval_Message_NewProject));
    public static string Approval_Title_ProjectPrepare => Get(nameof(Approval_Title_ProjectPrepare));
    public static string Approval_Message_ProjectPrepare => Get(nameof(Approval_Message_ProjectPrepare));
    public static string Approval_Title_ProjectBlueprint => Get(nameof(Approval_Title_ProjectBlueprint));
    public static string Approval_Message_ProjectBlueprint => Get(nameof(Approval_Message_ProjectBlueprint));
    public static string Approval_Confirm_Install => Get(nameof(Approval_Confirm_Install));
    public static string Approval_Confirm_NewProject => Get(nameof(Approval_Confirm_NewProject));
    public static string Approval_Confirm_ProjectPrepare => Get(nameof(Approval_Confirm_ProjectPrepare));
    public static string Approval_Confirm_ProjectBlueprint => Get(nameof(Approval_Confirm_ProjectBlueprint));
    public static string Approval_Title_PackageInstall => Get(nameof(Approval_Title_PackageInstall));
    public static string Approval_Title_PackageUpdate => Get(nameof(Approval_Title_PackageUpdate));
    public static string Approval_Title_PackageRepair => Get(nameof(Approval_Title_PackageRepair));
    public static string Approval_Title_PackageRemove => Get(nameof(Approval_Title_PackageRemove));
    public static string Approval_Title_PackageConfigure => Get(nameof(Approval_Title_PackageConfigure));
    public static string Approval_Title_EnvironmentRepair => Get(nameof(Approval_Title_EnvironmentRepair));
    public static string Approval_Title_ConfigurationReset => Get(nameof(Approval_Title_ConfigurationReset));
    public static string Approval_Confirm_PackageInstall => Get(nameof(Approval_Confirm_PackageInstall));
    public static string Approval_Confirm_PackageUpdate => Get(nameof(Approval_Confirm_PackageUpdate));
    public static string Approval_Confirm_PackageRepair => Get(nameof(Approval_Confirm_PackageRepair));
    public static string Approval_Confirm_PackageRemove => Get(nameof(Approval_Confirm_PackageRemove));
    public static string Approval_Confirm_PackageConfigure => Get(nameof(Approval_Confirm_PackageConfigure));
    public static string Approval_Confirm_EnvironmentRepair => Get(nameof(Approval_Confirm_EnvironmentRepair));
    public static string Approval_Confirm_ConfigurationReset => Get(nameof(Approval_Confirm_ConfigurationReset));
    public static string Approval_Operation_PackageInstall => Get(nameof(Approval_Operation_PackageInstall));
    public static string Approval_Operation_PackageRemove => Get(nameof(Approval_Operation_PackageRemove));
    public static string Approval_Operation_PackageRepair => Get(nameof(Approval_Operation_PackageRepair));
    public static string Approval_Operation_EnvironmentRepair => Get(nameof(Approval_Operation_EnvironmentRepair));
    public static string Approval_Operation_ConfigurationReset => Get(nameof(Approval_Operation_ConfigurationReset));
    public static string Approval_Operation_PackageUpdate => Get(nameof(Approval_Operation_PackageUpdate));
    public static string Approval_Operation_PackageConfigure => Get(nameof(Approval_Operation_PackageConfigure));
    public static string Projects_Prepare_Brings => Get(nameof(Projects_Prepare_Brings));
    public static string Projects_Share_Confirm => Get(nameof(Projects_Share_Confirm));
    public static string Packages_Install_Beside_Confirm => Get(nameof(Packages_Install_Beside_Confirm));
    public static string Downloads_Clear_Do => Get(nameof(Downloads_Clear_Do));
    public static string Kept_Heading => Get(nameof(Kept_Heading));
    public static string Kept_Unreadable => Get(nameof(Kept_Unreadable));
    public static string Kept_Unused => Get(nameof(Kept_Unused));
    public static string Kept_Used => Get(nameof(Kept_Used));
    public static string Kept_DeleteOne_Title => Get(nameof(Kept_DeleteOne_Title));
    public static string Kept_DeleteOne => Get(nameof(Kept_DeleteOne));
    public static string Kept_DeleteAll => Get(nameof(Kept_DeleteAll));
    public static string Kept_DeleteUnused_Message => Get(nameof(Kept_DeleteUnused_Message));
    public static string Kept_DeleteUnused_None => Get(nameof(Kept_DeleteUnused_None));
    public static string Kept_DeleteUnused => Get(nameof(Kept_DeleteUnused));
    public static string Kept_Description => Get(nameof(Kept_Description));
    public static string Kept_None => Get(nameof(Kept_None));
    public static string Kept_Summary => Get(nameof(Kept_Summary));
    public static string Projects_OpenFolder => Get(nameof(Projects_OpenFolder));
    public static string Projects_Kind_Other => Get(nameof(Projects_Kind_Other));
    public static string Projects_AddAll_Title => Get(nameof(Projects_AddAll_Title));
    public static string Projects_AddAll_Message => Get(nameof(Projects_AddAll_Message));
    public static string Projects_AddAll_Confirm => Get(nameof(Projects_AddAll_Confirm));
    public static string Projects_AddAll_More => Get(nameof(Projects_AddAll_More));
    public static string Projects_AddAll_Done => Get(nameof(Projects_AddAll_Done));
    public static string Projects_AddAll_None => Get(nameof(Projects_AddAll_None));
    public static string Projects_Gone => Get(nameof(Projects_Gone));
    public static string Projects_FolderWaits => Get(nameof(Projects_FolderWaits));
    public static string Projects_Inside_Title => Get(nameof(Projects_Inside_Title));
    public static string Projects_Inside_Message => Get(nameof(Projects_Inside_Message));
    public static string Projects_Inside_Open => Get(nameof(Projects_Inside_Open));
    public static string Projects_Inside_Add => Get(nameof(Projects_Inside_Add));
    public static string Projects_AddedAndStarted => Get(nameof(Projects_AddedAndStarted));
    public static string Projects_Changing => Get(nameof(Projects_Changing));
    public static string Projects_ChangeFailed => Get(nameof(Projects_ChangeFailed));
    public static string Projects_Identity => Get(nameof(Projects_Identity));
    public static string Projects_Identity_Hint => Get(nameof(Projects_Identity_Hint));
    public static string Projects_Identity_Save => Get(nameof(Projects_Identity_Save));
    public static string Projects_StartAnyway => Get(nameof(Projects_StartAnyway));
    public static string Projects_OpenEditor => Get(nameof(Projects_OpenEditor));
    public static string Projects_OpenEditor_In => Get(nameof(Projects_OpenEditor_In));
    public static string Projects_EditorFailed => Get(nameof(Projects_EditorFailed));
    public static string Tray_Project_Running => Get(nameof(Tray_Project_Running));
    public static string Tray_Ended_One => Get(nameof(Tray_Ended_One));
    public static string Tray_Ended_Several => Get(nameof(Tray_Ended_Several));
    public static string Tray_Ended_Text => Get(nameof(Tray_Ended_Text));
    public static string Settings_Tray_Heading => Get(nameof(Settings_Tray_Heading));
    public static string Settings_Tray_Keep => Get(nameof(Settings_Tray_Keep));
    public static string Settings_Tray_Hint => Get(nameof(Settings_Tray_Hint));
    public static string Settings_Startup_Heading => Get(nameof(Settings_Startup_Heading));
    public static string Settings_Startup_Switch => Get(nameof(Settings_Startup_Switch));
    public static string Settings_Startup_Hint => Get(nameof(Settings_Startup_Hint));
    public static string Settings_Editor_Heading => Get(nameof(Settings_Editor_Heading));
    public static string Settings_Editor_Hint => Get(nameof(Settings_Editor_Hint));
    public static string Services_Ended => Get(nameof(Services_Ended));
    public static string Services_Ended_Silent => Get(nameof(Services_Ended_Silent));
    public static string Problem_ServiceWindowsNotStarted => Get(nameof(Problem_ServiceWindowsNotStarted));
    public static string Problem_ServiceWindowsNotStopped => Get(nameof(Problem_ServiceWindowsNotStopped));
    public static string Problem_ServiceWindowsDeclined => Get(nameof(Problem_ServiceWindowsDeclined));
    public static string Problem_DatabaseFileOtherKind => Get(nameof(Problem_DatabaseFileOtherKind));
    public static string Problem_ProjectRuntimeModuleMissing => Get(nameof(Problem_ProjectRuntimeModuleMissing));
    public static string Problem_ProjectRuntimeTooOld => Get(nameof(Problem_ProjectRuntimeTooOld));
    public static string Problem_DatabaseRescueNoRoom => Get(nameof(Problem_DatabaseRescueNoRoom));
    public static string Problem_DatabaseRescueNothing => Get(nameof(Problem_DatabaseRescueNothing));
    public static string Problem_DatabaseRescueUndone => Get(nameof(Problem_DatabaseRescueUndone));
    public static string Problem_DatabaseRescueInUse => Get(nameof(Problem_DatabaseRescueInUse));
    public static string Problem_DatabaseServerUnreachable => Get(nameof(Problem_DatabaseServerUnreachable));
    public static string Problem_DatabaseServerHungUp => Get(nameof(Problem_DatabaseServerHungUp));
    public static string Problem_DatabaseFolderMissing => Get(nameof(Problem_DatabaseFolderMissing));
    public static string Problem_DatabaseProgramsNotInstalled => Get(nameof(Problem_DatabaseProgramsNotInstalled));
    public static string Problem_DatabaseMayNotCreate => Get(nameof(Problem_DatabaseMayNotCreate));
    public static string Problem_DatabaseConnectionsUnwritable => Get(nameof(Problem_DatabaseConnectionsUnwritable));
}
