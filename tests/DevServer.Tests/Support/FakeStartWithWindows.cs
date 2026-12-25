using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>What Windows starts at sign-in, without Windows.</summary>
internal sealed class FakeStartWithWindows : IStartWithWindows
{
    public bool IsOn { get; private set; }

    /// <summary>Whether a change is not taken.</summary>
    public bool Refuses { get; init; }

    public OperationResult Set(bool isOn)
    {
        if (Refuses)
        {
            return OperationResult.Failure(Problem.Error(ProblemCodes.StartWithWindowsUnwritable));
        }

        IsOn = isOn;
        return OperationResult.Success();
    }
}
