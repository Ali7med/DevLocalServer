namespace DevServer.Core.Domain;

/// <summary>
/// When Windows starts a registered service, as a declaration may state it.
/// </summary>
/// <remarks>
/// <para>
/// The set is the operating system's rather than this application's, narrowed to the three
/// values a user-mode service can hold. Windows also defines boot-time and system-time
/// start, and both are for kernel drivers loaded before the Service Control Manager exists;
/// offering either would let a declaration ask for something that cannot be honored and
/// would be refused by the platform after the user had approved it.
/// </para>
/// <para>
/// <b><see cref="Manual"/> is the default a silent declaration gets</b>, and that is CR-16
/// rather than a preference: nothing starts because a Project was opened, selected or
/// registered, so a Package that says nothing about when it should start gets the value
/// under which nothing happens until somebody asks. <see cref="Automatic"/> is expressible
/// because CR-3 says a service <em>may</em> start at boot if the user wants it to — the
/// declaration proposes it and the start type on the machine remains the user's, which is
/// why CR-4 revision 2 leaves it alone at exit.
/// </para>
/// </remarks>
public enum ServiceStartType
{
    /// <summary>Started only when something asks. The default.</summary>
    Manual = 0,

    /// <summary>Started by Windows at boot.</summary>
    Automatic = 1,

    /// <summary>Registered and refused a start, until the user changes it.</summary>
    /// <remarks>
    /// Expressible because it is a state the machine can be in and this application must be
    /// able to describe rather than misreport: a user who disabled a service in the Services
    /// applet has said something, and a screen that showed it as merely stopped would invite
    /// them to press a start that Windows will refuse.
    /// </remarks>
    Disabled = 2,
}
