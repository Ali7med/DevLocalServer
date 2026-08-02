namespace DevServer.Core.Domain;

/// <summary>
/// What a registered service is doing, as the Service Control Manager reports it.
/// </summary>
/// <remarks>
/// <para>
/// <see cref="NotRegistered"/> and <see cref="Unknown"/> are the two members that carry
/// their weight, and they are separate for the reason `05`'s Environment states are: they
/// are fixed differently. A service that is not registered is installed by registering it;
/// a service whose state could not be read is a machine this application could not
/// question, and telling the user to install something in that case would be advice drawn
/// from an absence of information.
/// </para>
/// <para>
/// The transitional members are reported rather than collapsed into the state either side
/// of them. A server that takes thirty seconds to open its files is
/// <see cref="Starting"/> for all of them, and a screen that showed <see cref="Stopped"/>
/// throughout would have the user press start a second time against a service that is
/// already starting.
/// </para>
/// </remarks>
public enum ServiceRunState
{
    /// <summary>The state could not be read.</summary>
    Unknown = 0,

    /// <summary>No service by that name exists on this machine.</summary>
    NotRegistered = 1,

    /// <summary>Registered and not running.</summary>
    Stopped = 2,

    /// <summary>A start has been asked for and has not completed.</summary>
    Starting = 3,

    /// <summary>Running.</summary>
    Running = 4,

    /// <summary>A stop has been asked for and has not completed.</summary>
    Stopping = 5,
}
