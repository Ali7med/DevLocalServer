namespace DevServer.Core.Domain;

/// <summary>
/// The built-in account a registered service runs as, as a declaration may state it.
/// </summary>
/// <remarks>
/// <para>
/// Three values, closed, and all three are Windows' own built-in service accounts. A named
/// user account is deliberately absent: registering a service under one requires that
/// user's password, and this application does not ask for, hold or pass a password
/// anywhere (`11`, Security).
/// </para>
/// <para>
/// <b>The default is <see cref="LocalSystem"/>, and it is the only one that works today
/// rather than the one that is safest.</b> A Package's data directory lives under the
/// user's own profile (CR-5, <c>IAppPaths.PackageDataDirectory</c>), which
/// <see cref="LocalService"/> and <see cref="NetworkService"/> cannot read — so a database
/// server registered under either would install cleanly and fail to start, with the reason
/// visible only in the tool's own log. That is recorded rather than smoothed over, and the
/// question it raises — a privileged account running an image out of a directory the user
/// can write to — is <b>CR-36</b>, raised with this work and not answered inside it.
/// </para>
/// </remarks>
public enum ServiceAccount
{
    /// <summary>The machine account. Reaches the user's profile; holds every privilege.</summary>
    LocalSystem = 0,

    /// <summary>The least privileged built-in service account, with no network identity.</summary>
    LocalService = 1,

    /// <summary>Like <see cref="LocalService"/>, presenting the machine account on the network.</summary>
    NetworkService = 2,
}
