using DevServer.Core.Modules.RepairManager;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

/// <summary>The Repair Manager as a screen sees it: one command in, one outcome out.</summary>
/// <remarks>
/// <see cref="Commands"/> is the reason this double exists — the rule a screen test polices
/// is that a ViewModel never calls <see cref="RepairAsync"/> with a command it built by
/// hand from raw declaration knowledge; it composes one through
/// <c>IPackageOperationPlanner</c> first (Rule 3), and a test asserts what actually arrived
/// here rather than trusting the ViewModel resolved it correctly.
/// </remarks>
internal sealed class FakeRepairOperations : IRepairOperations
{
    private readonly List<RepairCommand> _commands = [];

    /// <summary>Every command this double was asked to repair, in order.</summary>
    public IReadOnlyList<RepairCommand> Commands => _commands;

    /// <summary>What every call answers. A plain success against the command's own finding by default.</summary>
    public RepairOutcome? Outcome { get; init; }

    public Task<RepairOutcome> RepairAsync(
        RepairCommand command,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        _commands.Add(command);

        return Task.FromResult(Outcome ?? new RepairOutcome
        {
            Finding = command.Finding,
            Result = OperationResult.Success(),
            Approved = true,
            Verified = true,
        });
    }
}
