namespace DevServer.Core.Domain;

/// <summary>
/// The four operations 03-PACKAGE_SYSTEM.md defines on a Package, as a caller names one.
/// </summary>
/// <remarks>
/// <para>
/// Named separately from the declared operation string the Package Definition layer
/// produces, for the reason <see cref="Abstractions.ProtectedOperation"/> gives for the
/// same split: that string is product content, read out of a declaration and written into
/// a plan, and this is the closed set a caller may ask a question about. A caller that
/// passed the string would be spelling declaration vocabulary in a layer that may not read
/// a declaration (Rule 3, `14` §5.6), and a misspelling would be an operation nobody
/// declares rather than a compile error.
/// </para>
/// <para>
/// All four, unlike <see cref="Abstractions.ProtectedOperation"/>, which omits install as
/// a statement about restore points. Nothing here is a policy: it is the vocabulary of the
/// question "what does this operation need", and every operation can be asked it.
/// </para>
/// </remarks>
public enum PackageOperation
{
    /// <summary>Puts a declared version on the machine for the first time.</summary>
    Install,

    /// <summary>Installs a newer declared version beside the one already installed.</summary>
    Update,

    /// <summary>Re-runs an installed version's declared work to correct a finding (`07`).</summary>
    Repair,

    /// <summary>Deletes one installed version's versioned root (CR-14).</summary>
    Remove,
}
