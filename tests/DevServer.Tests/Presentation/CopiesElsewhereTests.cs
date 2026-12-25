using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.PackageManager;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>What the user installed themselves: looked for once, and again when it is asked for.</summary>
public sealed class CopiesElsewhereTests
{
    private static readonly PackageId Node = Id("node");

    private int _looked;

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    private static DiscoveryOutcome Found(PackageId package, string? version) => new()
    {
        PackageId = package,
        Found = version is null
            ? []
            : [new DiscoveredInstallation { Root = @"C:\tools", ExecutablePath = @"C:\tools\tool.exe", Source = "path", Version = version }],
    };

    private CopiesElsewhere Copies(Func<DiscoveryRequest, CancellationToken, Task<DiscoveryOutcome>> look) => new(
        new FakePackageOperationPlanner(),
        new FakePackageOperations
        {
            Discovering = (request, token) =>
            {
                Interlocked.Increment(ref _looked);
                return look(request, token);
            },
        },
        NullLogger<CopiesElsewhere>.Instance);

    [Theory]
    [InlineData("26.1")]
    [InlineData(null)]     // that there is none is an answer too
    public async Task An_answer_is_remembered_until_it_is_let_go_or_asked_for_again(string? version)
    {
        using var copies = Copies((request, _) => Task.FromResult(Found(request.PackageId, version)));

        Assert.Equal(version, (await copies.FindAsync(Node, default))?.Version);
        Assert.Equal(version, (await copies.FindAsync(Node, default))?.Version);
        Assert.Equal(1, _looked);

        await copies.FindAgainAsync(Node, default);
        Assert.Equal(2, _looked);

        copies.Forget();
        await copies.FindAsync(Node, default);
        Assert.Equal(3, _looked);
    }

    [Fact]
    public async Task What_the_user_looks_for_is_remembered_for_both_pages()
    {
        var version = "1";
        using var copies = Copies((request, _) => Task.FromResult(Found(request.PackageId, version)));
        await copies.FindAsync(Node, default);

        version = "2";
        await copies.DiscoverAsync(new DiscoveryRequest { PackageId = Node, Plan = new DiscoveryPlan() }, default);

        Assert.Equal("2", (await copies.FindAsync(Node, default))?.Version);
        Assert.Equal(2, _looked);
    }

    [Fact]
    public async Task One_that_was_stopped_or_failed_is_looked_for_again()
    {
        using var left = new CancellationTokenSource();
        var answers = new Queue<Func<CancellationToken, Task<DiscoveryOutcome>>>(
        [
            // Half of an answer, as one gives that is stopped.
            _ => { left.Cancel(); return Task.FromResult(Found(Node, null)); },
            _ => throw new InvalidOperationException("no"),
            _ => Task.FromResult(Found(Node, "3")),
        ]);
        using var copies = Copies((_, token) => answers.Dequeue()(token));

        Assert.Null(await copies.FindAsync(Node, left.Token));
        Assert.Null(await copies.FindAsync(Node, default));
        Assert.Equal("3", (await copies.FindAsync(Node, default))?.Version);
    }

    [Fact]
    public async Task An_answer_from_before_everything_was_let_go_is_not_kept()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var began = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var copies = Copies(async (request, _) =>
        {
            began.TrySetResult();
            await gate.Task;
            return Found(request.PackageId, "1");
        });

        var before = copies.FindAsync(Node, default);
        await began.Task.WaitAsync(TimeSpan.FromSeconds(10));
        copies.Forget();
        gate.SetResult();
        await before;

        await copies.FindAsync(Node, default);
        Assert.Equal(2, _looked);
    }

    [Fact]
    public async Task No_more_than_four_are_looked_for_at_once()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var full = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var (now, most) = (0, 0);
        var count = new Lock();
        using var copies = Copies(async (request, _) =>
        {
            lock (count)
            {
                most = Math.Max(most, ++now);

                if (now == CopiesElsewhere.AtOnce)
                {
                    full.TrySetResult();
                }
            }

            await gate.Task;

            lock (count)
            {
                now--;
            }

            return Found(request.PackageId, "1");
        });

        var all = Enumerable.Range(0, 12).Select(number => copies.FindAsync(Id($"tool{number}"), default)).ToArray();
        await full.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Time for a fifth, if there could be one.
        await Task.Delay(100);
        gate.SetResult();
        await Task.WhenAll(all);

        Assert.Equal((12, 4), (_looked, most));
    }
}
