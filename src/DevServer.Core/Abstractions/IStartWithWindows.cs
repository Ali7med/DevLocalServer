using DevServer.Core.Results;

namespace DevServer.Core.Abstractions;

/// <summary>Whether Windows opens this application when the user signs in (CR-105).</summary>
/// <remarks>
/// Windows holds the answer and nothing here keeps a second one: the user can turn it off in Task Manager too, and a
/// setting of our own would go on saying that it is on.
/// </remarks>
public interface IStartWithWindows
{
    /// <summary>Whether it happens at the next sign-in, for this copy of the application.</summary>
    bool IsOn { get; }

    /// <summary>Turns it on or off for this user. Needs no administrator rights.</summary>
    OperationResult Set(bool isOn);
}
