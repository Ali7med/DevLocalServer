using System.Globalization;
using DevServer.App.Resources;
using DevServer.App.ViewModels;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Core.Modules.RepositoryManager;

namespace DevServer.App.Presentation;

/// <summary>
/// Turns the stable vocabulary the Package, Version and Repository Managers report into
/// text a user can read.
/// </summary>
/// <remarks>
/// <para>
/// The same boundary <see cref="ProblemText"/> occupies, for the values that are not
/// problems. 14-SOLUTION_ARCHITECTURE.md §17.3 rule 5 keeps user-facing wording out of the
/// layers below: a <see cref="PackageState"/>, a <see cref="PackageType"/>, a
/// <see cref="VersionAvailability"/> and an <see cref="UpdateAvailabilityReason"/> are all
/// codes, and the wording for each is chosen here so the same reported value reads in
/// Arabic or in English without either layer knowing about the other.
/// </para>
/// <para>
/// Every lookup goes through the enum member name rather than through a
/// <c>switch</c>. A switch has a default arm, and the honest content of that arm is text
/// for a value this file has not been taught — which is a gap to be filled, not something
/// to invent wording for. Keying on the name means a member added to one of those enums
/// surfaces as its own missing key instead of quietly borrowing a neighbour's sentence.
/// </para>
/// <para>
/// Nothing here formats a version, a path or an identifier. Those are machine-readable
/// values that stay culture-invariant and left-to-right (§7.2 rule 12), so they are passed
/// through to the view unchanged and rendered with the style that pins their direction.
/// </para>
/// </remarks>
internal static class PackageText
{
    /// <summary>The lifecycle state of a Package, as 03-PACKAGE_SYSTEM.md enumerates it.</summary>
    /// <remarks>
    /// The observable half of `13` slice 2.12: a Package reports its current state, and
    /// this is where that report becomes a sentence rather than a number.
    /// </remarks>
    public static string State(PackageState state) => Resolve("Packages_State_", state);

    /// <summary>What kind of thing a Package is — a role, never a product.</summary>
    public static string Type(PackageType type) => Resolve("Packages_Type_", type);

    /// <summary>
    /// Whether the Package is on this machine, and whether there is something to do
    /// about it.
    /// </summary>
    /// <remarks>
    /// The one value in this file that is not a module's vocabulary:
    /// <see cref="PackageInstallState"/> is derived at the presentation boundary from two
    /// answers the modules gave separately. It is resolved here anyway, through the same
    /// key convention and the same fallback, so that a member added to it and forgotten
    /// surfaces as a missing key exactly like a member added to <see cref="PackageState"/>
    /// would — rather than reaching a user as an English enum name in an Arabic shell.
    /// </remarks>
    public static string InstallState(PackageInstallState state) =>
        Resolve("Packages_Install_State_", state);

    /// <summary>Whether one declared version can be obtained, and when not, why.</summary>
    /// <remarks>
    /// The reason is carried through rather than reduced to "unavailable", because the
    /// user's next action differs completely: a missing published digest is something only
    /// an application update can fix, while a disabled repository is one setting away
    /// (see <see cref="VersionAvailability"/>).
    /// </remarks>
    public static string Availability(VersionAvailability availability) =>
        Resolve("Packages_Availability_", availability);

    /// <summary>
    /// Why an update is, or is not, available.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The distinction this method exists for is
    /// <see cref="UpdateAvailabilityReason.NewerVersionNotObtainable"/> against
    /// <see cref="UpdateAvailabilityReason.AlreadyNewest"/>. One says the user is up to
    /// date; the other says a newer version exists that this application refuses to install
    /// because nothing published a digest for it, and only the second is true of every
    /// shipped Package today. Collapsing them into "no update" would tell every user of
    /// this build something false — which is precisely what
    /// <see cref="UpdateAvailability"/> carries a reason to prevent.
    /// </para>
    /// <para>
    /// No text here names a version. The version an update would take is a machine-readable
    /// value shown beside this sentence, so every reason reads the same whether or not one
    /// was selected and there is no arm that could render a placeholder at the user.
    /// </para>
    /// </remarks>
    public static string UpdateReason(UpdateAvailabilityReason reason) =>
        Resolve("Packages_Update_", reason);

    /// <summary>
    /// The catalog's description of a Package, or nothing when there is no text for it.
    /// </summary>
    /// <remarks>
    /// The catalog carries a stable code rather than a sentence (see
    /// <see cref="PackageSummary.DescriptionCode"/>), so the description is resolved here
    /// like any other code. Empty rather than the raw code when the lookup misses: a
    /// resource key in front of a user is worse than a Package with no description, and the
    /// gap is visible to whoever adds the next declaration.
    /// </remarks>
    public static string Description(string? descriptionCode)
    {
        if (string.IsNullOrWhiteSpace(descriptionCode))
        {
            return string.Empty;
        }

        var text = Strings.Get(descriptionCode);

        return string.Equals(text, descriptionCode, StringComparison.Ordinal)
            ? string.Empty
            : text;
    }

    /// <summary>What to call one of the values a Package's operations substitute.</summary>
    /// <remarks>
    /// <para>
    /// CR-29(b). <see cref="DeclaredValue.Name"/> is the name a declaration substitutes
    /// under — a stable code, like every other value the layers below report — so the
    /// wording is chosen here and the same field is labelled in Arabic or in English
    /// without either layer knowing about the other (`14` §17.3 rule 5).
    /// </para>
    /// <para>
    /// <b>The raw name when there is no text, not the unknown-condition sentence.</b> This
    /// is the one place in this file where the set of values is open rather than an
    /// enumeration: a declaration may substitute any name `17` §3.5 rule 3 comes to allow,
    /// and shipped content can gain one without this file being edited. A field labelled
    /// "an unrecognized condition was reported" would be unusable; a field labelled with
    /// the declaration's own word is at least the word the developer will read in the file
    /// it ends up in. The gap is still visible — an unlabelled field reads as untranslated,
    /// which is what it is.
    /// </para>
    /// </remarks>
    public static string Value(string name) => ValueText(name, string.Empty) ?? name;

    /// <summary>What the value is for, in a sentence. Empty for one nobody has described.</summary>
    public static string ValueHint(string name) => ValueText(name, "_Hint") ?? string.Empty;

    /// <summary>The setting that names the port mail is sent to.</summary>
    internal const string MailPort = "mailPort";

    /// <summary>The setting that names the port files are sent to.</summary>
    internal const string FilesPort = "filesPort";

    /// <summary>What can be checked about it, and which buttons belong beside it.</summary>
    public static PackageValueKind ValueKind(string name) => name switch
    {
        "port" or MailPort or FilesPort => PackageValueKind.Port,
        "documentRoot" => PackageValueKind.Folder,
        "runtimeAddress" => PackageValueKind.Address,
        "extensions" => PackageValueKind.Modules,
        _ => PackageValueKind.Text,
    };

    /// <summary>What a module is for, or empty.</summary>
    public static string ModuleHint(string name) => ValueText(name, "_Hint", "Packages_Module_") ?? string.Empty;

    /// <summary>The setting that keeps others out of a server that has one key for all of it.</summary>
    internal const string Key = "key";

    /// <summary>How a program connects to this server, with the port and the key in it. Empty for one nobody has described.</summary>
    public static string AddressHint(string package, string port, string key = "") =>
        ValueText(package, "_Hint", "Packages_Place_Address_") is { Length: > 0 } text
            ? string.Format(CultureInfo.InvariantCulture, text, port, key)
            : string.Empty;

    private static string? ValueText(string name, string suffix, string prefix = "Packages_Value_")
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return string.Empty;
        }

        // PascalCase, matching the convention ProblemText already uses to turn a stable
        // code into a resource key — one rule for every code-to-key mapping in this layer.
        var key = prefix + char.ToUpper(name[0], CultureInfo.InvariantCulture) + name[1..] + suffix;
        var text = Strings.Get(key);

        return string.Equals(text, key, StringComparison.Ordinal) ? null : text;
    }

    /// <summary>
    /// Resolves the text for one enum member, falling back to the generic description of an
    /// unrecognized condition.
    /// </summary>
    /// <remarks>
    /// The same fallback <see cref="ProblemText"/> uses, and for the same reason: a value
    /// this file has no text for is a defect to be found, and showing the key would put
    /// <c>Packages_State_Repairing</c> in front of the user while looking like a finished
    /// screen.
    /// </remarks>
    private static string Resolve<TValue>(string prefix, TValue value)
        where TValue : struct, Enum
    {
        var key = prefix + value;
        var text = Strings.Get(key);

        return string.Equals(text, key, StringComparison.Ordinal)
            ? Strings.Get("Problem_Unknown")
            : text;
    }
}
