using CommunityToolkit.Mvvm.ComponentModel;

namespace DevServer.App.ViewModels;

/// <summary>
/// One setting a Package's operations substitute, as the user fills it in.
/// </summary>
/// <remarks>
/// <para>
/// <b>CR-29(b).</b> A Package may declare a value nothing on this machine can choose for
/// the developer — a port, and whatever `17` §3.5 rule 3's set grows to hold. Until this
/// existed, the screen had nowhere to state one, so an operation that needed it was
/// approved and then refused half-way through. Each of these is one field, offered before
/// any approval is asked for.
/// </para>
/// <para>
/// Observable, unlike <see cref="PackageVersionItem"/>: the user types into it, so it
/// changes in place rather than being replaced by a reload. That is also what lets the
/// screen re-decide whether the operations may run on every keystroke rather than at the
/// moment the button is pressed.
/// </para>
/// <para>
/// <b>Nothing here names a tool, and nothing here decides what a value means.</b>
/// <see cref="Name"/> is the stable name the declaration substitutes under, carried
/// through untouched; <see cref="Label"/> is what the presentation boundary chose to call
/// it, resolved once when the row is built (`14` §17.3 rule 5).
/// </para>
/// </remarks>
public sealed partial class PackageValue : ObservableObject
{
    /// <summary>
    /// The name the declaration substitutes under, and the key the plan request carries.
    /// </summary>
    /// <remarks>
    /// Carried, never shown. It is a machine-readable code, so putting it in front of the
    /// user would be showing them the inside of a shipped file in the middle of a form.
    /// </remarks>
    public required string Name { get; init; }

    /// <summary>What to call this value, already localized.</summary>
    public required string Label { get; init; }

    /// <summary>
    /// Whether the declaration suggested a value for this one.
    /// </summary>
    /// <remarks>
    /// Kept beside <see cref="Text"/> rather than inferred from it, because the two answer
    /// different questions once the user has typed: a value with a suggestion behind it can
    /// be emptied and refilled, and a value with none is one the operation cannot run
    /// without. The screen blocks on the second and not on the first having been edited.
    /// </remarks>
    public required bool HasDefault { get; init; }

    /// <summary>What was filled in before the user changed anything, or null.</summary>
    public string? Suggestion { get; init; }

    /// <summary>
    /// What the operation will use. Starts at whatever the declaration suggested.
    /// </summary>
    /// <remarks>
    /// A string, deliberately, and not parsed here. What a value means belongs to the
    /// declaration that substitutes it — a screen that validated this as a port number
    /// would be a screen that knows what a port is, which is the knowledge Rule 3 keeps out
    /// of everything above the Package Definition layer. What the screen does check is that
    /// there <em>is</em> a value, which is a question about the form rather than about the
    /// tool.
    /// </remarks>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSupplied))]
    private string text = string.Empty;

    /// <summary>Whether this value has been decided, by the declaration or by the user.</summary>
    /// <remarks>
    /// Blank counts as undecided even where a default exists: a field the user cleared is
    /// not a choice, and substituting an empty port into a configuration file produces a
    /// file the tool rejects at first start with a message pointing nowhere near this
    /// application.
    /// </remarks>
    public bool IsSupplied => !string.IsNullOrWhiteSpace(Text);
}
