namespace DevServer.Core.Domain;

/// <summary>
/// What an installation actually did, on this machine, at the time it ran.
/// </summary>
/// <remarks>
/// <para>
/// This is the bounded exception to "reference, never copy"
/// (14-SOLUTION_ARCHITECTURE.md §10.4), and the reason for it is concrete. Declarations
/// are shipped product content: they are replaced with every application update and are
/// human-editable by design. If this record held only an identifier, then removing or
/// repairing a Package would read <em>today's</em> declaration to undo <em>yesterday's</em>
/// installation — so a layout that changed between versions means deleting paths that
/// were never created while leaving behind the ones that were.
/// </para>
/// <para>
/// That is not a hypothetical: it breaks Rule 16 (an update preserves what exists),
/// C26 (removing a Package does not affect unrelated Packages) and Rule 12 (the same
/// operation under the same conditions produces the same result). Removal and repair
/// act on this record, never on the current declaration.
/// </para>
/// <para>
/// Storage rule 4 is not weakened: the declaration remains the single authority for
/// <em>what a Package is</em>, and this is the single authority for <em>what happened
/// here</em>. Those are different data, and only one of them is configuration.
/// </para>
/// </remarks>
public sealed record InstallationRecord
{
    /// <summary>The Package this record belongs to.</summary>
    public required PackageId PackageId { get; init; }

    /// <summary>The version that was installed, as resolved at the time.</summary>
    public required string Version { get; init; }

    /// <summary>
    /// The versioned root the installation wrote into, fully resolved.
    /// </summary>
    /// <remarks>
    /// Stored resolved rather than as a template, because the template that produced it
    /// may not exist in the same form when removal runs.
    /// </remarks>
    public required string InstallRoot { get; init; }

    /// <summary>
    /// The data directory, when the Package declared one. Null when it did not.
    /// </summary>
    /// <remarks>
    /// Separate from <see cref="InstallRoot"/> so an update can replace the program
    /// files while leaving the user's data in place — which is what makes Rule 16
    /// achievable for a Package that stores state.
    /// </remarks>
    public string? DataDirectory { get; init; }

    /// <summary>
    /// The revision of the declaration in force when this ran.
    /// </summary>
    /// <remarks>
    /// Kept so a later operation can detect that the declaration has changed since
    /// installation, and report that rather than assume the two describe the same
    /// layout.
    /// </remarks>
    public required string DeclarationRevision { get; init; }

    /// <summary>When the installation completed, from the injected clock (Rule 12).</summary>
    public required DateTimeOffset InstalledAt { get; init; }

    /// <summary>
    /// Every path the installation created, resolved.
    /// </summary>
    /// <remarks>
    /// This is what removal deletes. Recording it is the difference between removing
    /// what was created and removing what a declaration currently claims would have
    /// been created.
    /// </remarks>
    public required IReadOnlyList<string> CreatedPaths { get; init; }

    /// <summary>
    /// Set when this application did not install it and never will: a server that has an installer of its own and runs
    /// as a service of Windows (CR-107). Such a record is made anew each time Windows is asked and is never stored, so
    /// nothing can repair, update or remove what it stands for.
    /// </summary>
    public OutsideServer? Outside { get; init; }
}

/// <summary>Where a server is that somebody else installed.</summary>
/// <param name="Service">The name Windows has for it.</param>
/// <param name="Address">What a program connects to.</param>
public sealed record OutsideServer(string Service, string Address);
