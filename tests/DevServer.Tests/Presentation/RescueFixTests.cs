using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>The button beside a database server whose files are damaged (CR-108).</summary>
public sealed class RescueFixTests
{
    private static readonly ProblemFix.Rescue Damaged = new(FakeOutsideServers.Server("store", "1.0").Subject, "Store 1.0");

    private readonly FakeDialogService _dialogs = new() { ConfirmResult = true };
    private readonly Rescuer _rescuer = new();

    private Fixes Fixes() => new(null!, null!, new FakeNavigationService(), _dialogs, NullLogger<Fixes>.Instance, _rescuer);

    [Fact]
    public async Task It_is_asked_for_first_and_a_no_changes_nothing()
    {
        _dialogs.ConfirmResult = false;

        Assert.Equal(string.Empty, await Fixes().ApplyAsync(App.Services.Fixes.Describe(Damaged)));

        Assert.Equal(0, _rescuer.Ran);
        Assert.Contains("Store 1.0", Assert.Single(_dialogs.Asked).Title, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_is_back_and_what_is_not_is_told_by_name()
    {
        _rescuer.Answer = OperationResult<DatabasesRescued>.Success(
            new DatabasesRescued(["shop", "blog"], [new RescuedPart("crm", ["orders"])], ["old"], @"D:\data\store damaged") { WithoutExtras = true });

        Assert.Null(await Fixes().ApplyAsync(App.Services.Fixes.Describe(Damaged)));

        var told = App.Services.Fixes.Describe(_rescuer.Answer.Value!);
        Assert.All(new[] { "shop, blog", "crm", "orders", "old", @"D:\data\store damaged", Strings.Rescue_Done_Extras }, text => Assert.Contains(text, told, StringComparison.Ordinal));
    }

    [Fact]
    public async Task When_nothing_can_be_read_the_reason_is_said()
    {
        _rescuer.Answer = OperationResult<DatabasesRescued>.Failure(Problem.Error(ProblemCodes.DatabaseRescueNothing));

        Assert.Equal(Strings.Get("Problem_DatabaseRescueNothing"), await Fixes().ApplyAsync(App.Services.Fixes.Describe(Damaged)));
    }

    private sealed class Rescuer : IDatabaseRescue
    {
        public OperationResult<DatabasesRescued> Answer { get; set; } = OperationResult<DatabasesRescued>.Success(new DatabasesRescued([], [], [], string.Empty));

        public int Ran { get; private set; }

        public Task<bool> IsDamagedAsync(ServiceSubject service, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<OperationResult<DatabasesRescued>> RescueAsync(
            ServiceSubject service, IProgress<DatabaseRescueStage>? progress = null, CancellationToken cancellationToken = default)
        {
            Ran++;
            return Task.FromResult(Answer);
        }

        public Task UndoUnfinishedAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
    }
}
