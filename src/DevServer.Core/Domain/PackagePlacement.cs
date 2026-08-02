namespace DevServer.Core.Domain;

/// <summary>
/// Where a Package's installations go, and how many of them may exist at once.
/// </summary>
/// <remarks>
/// <para>
/// CR-30. Declared by the Package (`17` §3.1) and never derived: reading it off
/// <see cref="PackageType"/> — a command line tool is shared, a database server is not —
/// would put a per-tool rule inside generic code, which is the Rule 3 erosion the
/// conformance suite scans this solution for.
/// </para>
/// <para>
/// Domain vocabulary, so it lives outside every module namespace (`14` §6.14 rule 3a):
/// the Package Manager decides the destination with it, the Version Manager derives the
/// root from it, and neither of those is a dependency on the other.
/// </para>
/// </remarks>
public enum PackagePlacement
{
    /// <summary>
    /// Installed into this application's own versioned root; many versions, isolated.
    /// </summary>
    /// <remarks>
    /// First, and therefore the value a declaration that says nothing gets. The default has
    /// to be the conservative one: a Package silently treated as <see cref="Shared"/> would
    /// be put on the user's <c>PATH</c> and would replace its own previous version, and
    /// neither is recoverable by editing a declaration afterwards.
    /// </remarks>
    Managed = 0,

    /// <summary>
    /// Installed into one user-scope program directory; exactly one version, on the user's
    /// <c>PATH</c>.
    /// </summary>
    /// <remarks>
    /// For the tools a developer invokes from any shell. Being singular is the requirement
    /// rather than a limitation — two versions resolving on one <c>PATH</c> is the defect
    /// this exists to prevent, so `03`'s isolation rule is inapplicable here rather than
    /// weakened, and continues to be enforced for every <see cref="Managed"/> Package.
    /// </remarks>
    Shared = 1,
}
