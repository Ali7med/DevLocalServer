namespace DevServer.Packages;

/// <summary>
/// Identifies this assembly.
/// </summary>
/// <remarks>
/// <para>
/// The Package Definition layer has no content until Phase 2
/// (09-IMPLEMENTATION_ROADMAP.md), and its declaration format is still open (CR-1). The
/// project exists now because Phase 1's objective is the solution structure, and because
/// the dependency direction it enforces has to be in place before anything is written
/// against it.
/// </para>
/// <para>
/// An assembly with no types cannot be referenced meaningfully, so this marker gives the
/// project an identity that the architecture verification can load. It is replaced by
/// real content in Phase 2.
/// </para>
/// </remarks>
public static class PackagesAssemblyMarker;
