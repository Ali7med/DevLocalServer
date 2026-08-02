using System;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace DevServer.Elevation;

/// <summary>
/// Tightens and loosens the interactive user's write access to an installed root.
/// </summary>
/// <remarks>
/// <para>
/// <b>CR-36.</b> A controllable service is registered under <c>LocalSystem</c> (the only
/// built-in account that can reach a data directory under the user's own profile), and its
/// image sits in an installed root under <c>%LOCALAPPDATA%</c> that the same user can write.
/// Put together, that is a local elevation of privilege: a user who replaces the declared
/// executable has arranged for their replacement to run with full machine privilege at the
/// next start, or at the next boot for an <c>automatic</c> service. The registration is where
/// this becomes true, so the registration is where it is closed — the elevated
/// <c>service-register</c> verb removes the interactive user's ability to write the root, and
/// <c>service-deregister</c> puts it back.
/// </para>
/// <para>
/// <b>Why a Deny ACE and not a rewrite of the DACL.</b> The user's write usually arrives by
/// inheritance from their profile, which cannot be removed at this node without reworking the
/// inheritance of a tree this helper does not own. An explicit Deny is the surgical answer:
/// Deny wins over Allow, so one ACE denies the user exactly the rights an image swap needs —
/// creating, overwriting or deleting files — while touching nothing else. It is inherited to
/// every file and subdirectory, because the executable the service runs is a file inside the
/// root, not the root itself.
/// </para>
/// <para>
/// <b>What is deliberately not denied: changing permissions and taking ownership.</b> The
/// interactive user is normally the owner of a root under their own profile, and an owner
/// implicitly retains the right to read and rewrite the security descriptor. Denying write and
/// delete leaves that intact, which is what lets <see cref="Loosen"/> — run elevated at
/// deregistration — take the Deny back off again. Denying <c>ChangePermissions</c> would lock
/// the ACE in place against the very verb meant to remove it.
/// </para>
/// <para>
/// <b>Read and execute are untouched on purpose.</b> The service account runs the binary, and
/// the unelevated application reads the root to capture a restore point before a modifying
/// operation (CR-23) — both are reads, and neither is what an image swap needs. Only the write
/// side is closed.
/// </para>
/// <para>
/// <b>The interaction this creates, built and not assumed (CR-36).</b> Once the root is
/// tightened, an <em>unelevated</em> removal of the Package cannot delete its own files. The
/// removal workflow deregisters — elevated — before it deletes — unelevated — so
/// <see cref="Loosen"/> restores write before the deletion runs, and the remove path stays
/// whole. <c>service-deregister</c> is handed the root for exactly this reason.
/// </para>
/// <para>
/// <b>System.Security.AccessControl, not a package.</b> The types are the base library's own,
/// the same ones <see cref="ServiceControlManager"/> already reaches for the service's own
/// descriptor — no dependency enters this image, which the isolation conformance test requires
/// and which is the whole point of a privileged helper that references nothing.
/// </para>
/// </remarks>
internal static class InstallRootAccess
{
    /// <summary>
    /// The rights an image swap needs, and therefore the rights the interactive user is denied.
    /// </summary>
    /// <remarks>
    /// <see cref="FileSystemRights.Write"/> is create-file, create-directory, write-data and
    /// write-attributes; with <see cref="FileSystemRights.Delete"/> and
    /// <see cref="FileSystemRights.DeleteSubdirectoriesAndFiles"/> it covers replacing the
    /// declared executable in every form — overwriting it, deleting it and putting another in
    /// its place. Read and execute are absent by design, so the service still runs and a
    /// restore point can still be captured.
    /// </remarks>
    private const FileSystemRights DeniedRights =
        FileSystemRights.Write | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles;

    /// <summary>
    /// Denies the interactive user write, delete and create on the installed root and
    /// everything under it.
    /// </summary>
    /// <param name="root">The installed root the service's image sits in.</param>
    /// <param name="userSid">The interactive user's security identifier, as a string.</param>
    /// <returns>
    /// <see langword="true"/> when the root is tightened. <see langword="false"/> means it is
    /// not, and the caller treats that as best-effort: the service is registered and working,
    /// and what remains open is a hardening rather than a function.
    /// </returns>
    internal static bool Tighten(string root, string userSid)
    {
        if (!TryIdentity(userSid, out var identity) || !Directory.Exists(root))
        {
            return false;
        }

        try
        {
            var directory = new DirectoryInfo(root);
            var security = directory.GetAccessControl(AccessControlSections.Access);

            security.AddAccessRule(new FileSystemAccessRule(
                identity,
                DeniedRights,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit,
                PropagationFlags.None,
                AccessControlType.Deny));

            directory.SetAccessControl(security);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SystemException)
        {
            return false;
        }
    }

    /// <summary>
    /// Removes every explicit Deny this helper could have placed on the installed root, so an
    /// unelevated removal can delete it again.
    /// </summary>
    /// <param name="root">The installed root to restore write access to.</param>
    /// <returns>
    /// <see langword="true"/> when the root is writable again or was never tightened.
    /// <see langword="false"/> when a Deny could not be removed — which the caller reports,
    /// because a removal is about to fail to delete files for a reason it would otherwise not
    /// be able to name.
    /// </returns>
    /// <remarks>
    /// Removes explicit (non-inherited) Deny rules rather than matching a stored identifier.
    /// This helper is the only thing that ever writes an explicit Deny to a per-Package
    /// installed root, so removing them all restores the root without deregistration having to
    /// carry the exact account the registration tightened it for — which it may no longer know
    /// if a different user is removing the Package. Absent is success: a root that was never
    /// tightened has no explicit Deny to remove.
    /// </remarks>
    internal static bool Loosen(string root)
    {
        if (!Directory.Exists(root))
        {
            // Nothing to loosen, and nothing to fail. A removal whose files are already gone —
            // or were never tightened — is not a removal this should refuse.
            return true;
        }

        try
        {
            var directory = new DirectoryInfo(root);
            var security = directory.GetAccessControl(AccessControlSections.Access);

            var changed = false;

            foreach (FileSystemAccessRule rule in
                security.GetAccessRules(includeExplicit: true, includeInherited: false, typeof(SecurityIdentifier)))
            {
                if (rule.AccessControlType == AccessControlType.Deny)
                {
                    security.RemoveAccessRuleSpecific(rule);
                    changed = true;
                }
            }

            if (changed)
            {
                directory.SetAccessControl(security);
            }

            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or SystemException)
        {
            return false;
        }
    }

    /// <summary>Parses a security identifier, or reports that it could not be used.</summary>
    private static bool TryIdentity(string sid, out SecurityIdentifier identity)
    {
        try
        {
            identity = new SecurityIdentifier(sid);
            return true;
        }
        catch (ArgumentException)
        {
            identity = null!;
            return false;
        }
    }
}
