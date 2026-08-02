using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.Core.Domain;

namespace DevServer.App.ViewModels;

/// <summary>
/// One installed version, offered as the one the user's shell should run.
/// </summary>
/// <remarks>
/// <para>
/// A type of its own rather than a bare string, for the reason
/// <see cref="PackageChoice"/> is: the user acts on these, so each one has to say whether
/// it is the current answer and has to carry enough for the action to be performed without
/// the screen working out which row it came from.
/// </para>
/// <para>
/// <b>It carries the identity and never shows it.</b> <see cref="PackageId"/> is what a
/// declaration is keyed by and `17` §3.1 says it is never displayed; what the user reads is
/// the version, which is a machine-readable value rendered left-to-right whichever way the
/// shell is mirrored (`14` §7.2 rule 12).
/// </para>
/// </remarks>
public sealed partial class HomeVersionChoice : ObservableObject
{
    /// <summary>The Package this version belongs to. Carried, never shown.</summary>
    public required PackageId PackageId { get; init; }

    /// <summary>The installed version, exactly as it is recorded.</summary>
    public required string Version { get; init; }

    /// <summary>
    /// Whether this is the version the user's shell currently resolves.
    /// </summary>
    /// <remarks>
    /// Observable because it moves: making another version the default changes the answer
    /// for every choice in the group, and re-reading the search path afterwards is what
    /// sets it — never the click itself, because what the screen shows is what the path
    /// says rather than what this application last asked for.
    /// </remarks>
    [ObservableProperty]
    private bool isResolved;
}
