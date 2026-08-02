namespace DevServer.Infrastructure.Packages.Steps;

/// <summary>
/// The one containment test every step performs before it writes anything.
/// </summary>
/// <remarks>
/// <para>
/// Gathered into one place because the failure it prevents is the same failure in six
/// different disguises: a name that came from outside the application — an archive entry,
/// a declared path, a template target — resolving somewhere the operation was never
/// authorized to touch (`14` §12.5, C37). Six private copies of this test would be six
/// chances to write it subtly differently, and the one written wrong would be the one
/// that ships.
/// </para>
/// <para>
/// <c>ResolvedStep</c> promises its paths are already absolute and already
/// contained. This checks anyway. The promise is made by a layer that can be changed
/// without changing this one, and a containment guarantee that depends on a caller
/// keeping a comment's word is not a guarantee — it is a convention that holds until
/// someone adds a second caller.
/// </para>
/// </remarks>
internal static class PathContainment
{
    /// <summary>
    /// Returns <paramref name="root"/> absolute and carrying exactly one trailing separator.
    /// </summary>
    /// <remarks>
    /// The trailing separator is the whole point. Without it, <c>php-8.3.14</c> reads as
    /// contained by <c>php-8.3</c> on a plain prefix test, and a step aimed at one
    /// installed version would be authorized to write into its neighbour — the isolation
    /// `03` requires, lost to a missing character.
    /// </remarks>
    /// <param name="root">The boundary directory.</param>
    /// <returns>The terminated, absolute form of <paramref name="root"/>.</returns>
    internal static string Terminate(string root) =>
        Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

    /// <summary>
    /// True when <paramref name="candidate"/> is the root itself or sits beneath it.
    /// </summary>
    /// <param name="candidate">An already absolute, already normalized path.</param>
    /// <param name="terminatedRoot">A root from <see cref="Terminate"/>.</param>
    /// <returns>Whether the candidate is inside the boundary.</returns>
    internal static bool IsWithin(string candidate, string terminatedRoot) =>
        string.Equals(
            candidate,
            terminatedRoot.TrimEnd(Path.DirectorySeparatorChar),
            StringComparison.OrdinalIgnoreCase) ||
        candidate.StartsWith(terminatedRoot, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Resolves <paramref name="path"/> against <paramref name="root"/> and reports whether
    /// the result stayed inside it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <see cref="Path.Combine(string, string)"/> silently discards its first argument when
    /// the second is rooted, so <c>Combine(root, "C:\\Windows\\System32")</c> yields
    /// <c>C:\\Windows\\System32</c> and no exception. That behaviour is why this method
    /// exists rather than a bare <c>Combine</c>: combining is not containment, and the
    /// only thing that turns one into the other is comparing the resolved result against
    /// the boundary afterwards.
    /// </para>
    /// <para>
    /// An unusable name — invalid characters, past the length limit — is a refusal rather
    /// than a throw, because the names reaching this method come from declarations and
    /// archives. A malformed one is external input behaving badly, which is an outcome the
    /// step reports, not a defect in this application (§17.2 class 1).
    /// </para>
    /// </remarks>
    /// <param name="root">The boundary the result must remain inside.</param>
    /// <param name="path">A relative or absolute path to resolve.</param>
    /// <param name="resolved">The absolute, contained result; empty when refused.</param>
    /// <returns>True when the resolved path is inside <paramref name="root"/>.</returns>
    internal static bool TryResolveWithin(string root, string path, out string resolved)
    {
        resolved = string.Empty;

        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string full;
        string terminated;

        try
        {
            terminated = Terminate(root);
            full = Path.GetFullPath(Path.Combine(root, path));
        }
        catch (Exception ex) when (ex is ArgumentException or PathTooLongException or NotSupportedException)
        {
            return false;
        }

        if (!IsWithin(full, terminated))
        {
            return false;
        }

        resolved = full;
        return true;
    }

    /// <summary>
    /// True when <paramref name="directory"/> and every ancestor up to the root are real
    /// directories rather than links pointing out of it.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Resolving the text of a path does not follow reparse points: <c>root\\bin</c> passes
    /// every string test in this class while being a junction to somewhere else entirely.
    /// An extraction that trusted the text would write the archive's payload through that
    /// junction, outside the boundary, with the containment check reporting success — the
    /// exact escape C37 forbids, achieved without a single <c>..</c>.
    /// </para>
    /// <para>
    /// Every level is walked, not just the leaf, because a junction planted three
    /// directories up redirects everything below it just as effectively.
    /// </para>
    /// </remarks>
    /// <param name="directory">An absolute directory already known to be textually inside.</param>
    /// <param name="terminatedRoot">A root from <see cref="Terminate"/>.</param>
    /// <returns>False when any level is a link leading outside the root.</returns>
    internal static bool StaysWithinAfterLinkResolution(string directory, string terminatedRoot)
    {
        var current = directory;

        while (!string.IsNullOrEmpty(current) && IsWithin(current, terminatedRoot))
        {
            try
            {
                var target = new DirectoryInfo(current).ResolveLinkTarget(returnFinalTarget: true);

                if (target is not null &&
                    !IsWithin(Path.GetFullPath(target.FullName), terminatedRoot))
                {
                    return false;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Undecidable is treated as unsafe. A directory this application cannot
                // inspect is one it cannot prove it owns, and writing into it anyway would
                // make the check decorative in precisely the case it was written for.
                return false;
            }

            var parent = Path.GetDirectoryName(current);

            if (parent is null || string.Equals(parent, current, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }

            current = parent;
        }

        return true;
    }
}
