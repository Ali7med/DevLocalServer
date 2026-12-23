using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Tests.Support;

internal sealed class FakeDumps : IDumps
{
    private List<CaughtDump> _caught = [];

    public bool IsOn { get; set; }

    public DumpSources Sources { get; set; } = new(1, []);

    public OperationResult Answer { get; set; } = OperationResult.Success();

    public int Refreshed { get; private set; }

    public IReadOnlyList<CaughtDump> Caught => [.. _caught];

    public event EventHandler? Changed;

    public bool IsWatched => Changed is not null;

    public void Catch(params CaughtDump[] dumps)
    {
        _caught = [.. dumps.Reverse(), .. _caught];
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public Task RestoreAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public Task<OperationResult> TurnOnAsync(CancellationToken cancellationToken = default) => Turn(true);

    public Task<OperationResult> TurnOffAsync(CancellationToken cancellationToken = default) => Turn(false);

    public Task<DumpSources> RefreshAsync(CancellationToken cancellationToken = default)
    {
        Refreshed++;
        return Task.FromResult(Sources);
    }

    public void Clear()
    {
        _caught = [];
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public static CaughtDump Dump(string text = "1", string file = @"D:\work\shop\routes\web.php", int line = 12, bool ended = false, string label = "") =>
        new(new DateTimeOffset(2026, 12, 23, 9, 30, 0, TimeSpan.Zero), file, line, "GET http://shop.localhost/products", ended, [new CaughtValue(label, text)]);

    private Task<OperationResult> Turn(bool on)
    {
        IsOn = Answer.IsSuccess ? on : IsOn;
        return Task.FromResult(Answer);
    }
}
