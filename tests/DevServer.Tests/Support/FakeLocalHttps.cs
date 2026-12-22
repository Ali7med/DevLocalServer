using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

internal sealed class FakeLocalHttps : ILocalHttps
{
    public bool IsOn { get; set; }

    /// <summary>What Windows' question is answered with.</summary>
    public bool Accepts { get; set; } = true;

    public bool Renews { get; set; } = true;

    public IReadOnlyCollection<string> Certified { get; private set; } = [];

    public Task<OperationResult> TurnOnAsync(CancellationToken cancellationToken = default) => Answer(true);

    public Task<OperationResult> TurnOffAsync(bool mayAsk = true, CancellationToken cancellationToken = default) => Answer(false);

    public Task<OperationResult<bool>> CertifyAsync(
        string certificateFile, string keyFile, IReadOnlyCollection<string> hosts, CancellationToken cancellationToken = default)
    {
        Certified = hosts;
        return Task.FromResult(OperationResult<bool>.Success(Renews));
    }

    private Task<OperationResult> Answer(bool on)
    {
        IsOn = Accepts ? on : IsOn;
        return Task.FromResult(Accepts ? OperationResult.Success() : OperationResult.Cancelled());
    }
}
