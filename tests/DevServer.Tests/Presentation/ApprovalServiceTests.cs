using System.Windows.Threading;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>What a question about a change says, and what each answer means.</summary>
public sealed class ApprovalServiceTests
{
    private const string Folder = @"D:\work\shop";

    /// <summary>As the removal of a Project asks it.</summary>
    private static readonly ApprovalRequest Removal = new()
    {
        OperationCode = "ProjectRemove",
        Component = "Ali's shop",
        Effects = [],
        Optional = [new ApprovalEffect { Kind = ApprovalEffectKind.Recycle, Target = Folder }],
    };

    [Theory]
    [InlineData(DialogAnswer.Declined, ApprovalDecision.Declined)]
    [InlineData(DialogAnswer.Confirmed, ApprovalDecision.Approved)]
    [InlineData(DialogAnswer.Further, ApprovalDecision.ApprovedWithOptional)]
    public void A_removal_is_one_question_with_an_answer_for_the_files(DialogAnswer answer, ApprovalDecision expected)
    {
        // A plain yes would come from Confirm, which must not be what is shown.
        var dialogs = new FakeDialogService { Choice = answer, ConfirmResult = true };

        Assert.Equal(expected, Ask(dialogs, Removal));

        var (title, message, confirm, further) = dialogs.ChosenFurther;
        Assert.Contains("Ali's shop", title, StringComparison.Ordinal);
        Assert.Contains(Folder, message, StringComparison.Ordinal);
        Assert.DoesNotContain("ProjectManager", title + message, StringComparison.Ordinal);
        Assert.NotEqual(confirm, further);

        // A text that is missing shows its key.
        Assert.All([title, message, confirm, further], text => Assert.DoesNotContain("Approval_", text, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(ApprovalEffectKind.KeepDatabase, true, true)]
    [InlineData(ApprovalEffectKind.KeepDatabase, true, false)]
    [InlineData(ApprovalEffectKind.KeepSharedDatabase, false, true)]
    public void What_is_kept_is_said_and_goes_only_when_that_is_chosen(ApprovalEffectKind kind, bool isOffered, bool isChosen)
    {
        var dialogs = new FakeDialogService { Choice = DialogAnswer.Confirmed, ChoosesOption = isChosen };
        ApprovalAnswer? answer = null;

        Ask(dialogs, Removal with { Kept = new ApprovalEffect { Kind = kind, Target = "shop (Acme 1)" }, OffersKept = isOffered }, given => answer = given);

        Assert.Equal(new ApprovalAnswer(ApprovalDecision.Approved, isOffered && isChosen), answer);
        Assert.Contains(Strings.Format("Approval_Effect_" + kind, "shop (Acme 1)"), dialogs.ChosenFurther.Message, StringComparison.Ordinal);
        Assert.Equal(isOffered ? Strings.Get("Approval_TakeKept_KeepDatabase") : string.Empty, dialogs.Option);
        Assert.DoesNotContain("Approval_", dialogs.Option, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Approval_Title_ProjectRemove")]
    [InlineData("Approval_Operation_ProjectRemove")]
    [InlineData("Approval_Confirm_ProjectRemove")]
    [InlineData("Approval_Further_ProjectRemove")]
    [InlineData("Approval_Optional_Heading")]
    [InlineData("Approval_TakeKept_KeepDatabase")]
    public void Every_part_of_it_is_there_in_both_languages(string key)
    {
        var manager = new System.Resources.ResourceManager("DevServer.App.Resources.Strings", typeof(Strings).Assembly);
        var english = manager.GetString(key, System.Globalization.CultureInfo.GetCultureInfo("en"));
        var arabic = manager.GetString(key, System.Globalization.CultureInfo.GetCultureInfo("ar"));

        Assert.False(string.IsNullOrEmpty(english));
        Assert.NotEqual(english, arabic);
    }

    [Theory]
    [InlineData(true, ApprovalDecision.Approved)]
    [InlineData(false, ApprovalDecision.Declined)]
    public void Any_other_change_is_asked_about_as_before(bool yes, ApprovalDecision expected)
    {
        var dialogs = new FakeDialogService { ConfirmResult = yes, Choice = DialogAnswer.Further };

        Assert.Equal(expected, Ask(dialogs, new ApprovalRequest
        {
            OperationCode = "PackageRemove",
            Component = "nginx",
            Effects = [new ApprovalEffect { Kind = ApprovalEffectKind.Delete, Target = Folder }],
        }));
    }

    /// <summary>Asks on a thread that has a dispatcher, as the application's own has.</summary>
    private static ApprovalDecision Ask(FakeDialogService dialogs, ApprovalRequest request, Action<ApprovalAnswer>? told = null)
    {
        var answer = ApprovalDecision.Declined;
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            var asked = new ApprovalService(dialogs, dispatcher, NullLogger<ApprovalService>.Instance).AskAsync(request);
            asked.ContinueWith(_ => dispatcher.InvokeShutdown(), TaskScheduler.Default);
            Dispatcher.Run();

            try
            {
                answer = asked.GetAwaiter().GetResult().Decision;
                told?.Invoke(asked.Result);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);

        return answer;
    }

    [Fact]
    public void Work_that_is_stopped_before_its_question_is_on_the_screen_asks_nothing() => WindowThread.Run(() =>
    {
        // DevServer closes the questions that are open and stops the work, both in one call on this thread. One asked
        // after that would keep it open.
        var dialogs = new FakeDialogService { ConfirmResult = true };
        var service = new ApprovalService(dialogs, Dispatcher.CurrentDispatcher, NullLogger<ApprovalService>.Instance);
        using var stop = new CancellationTokenSource();
        var request = new ApprovalRequest { OperationCode = "Install", Component = "acme", Effects = [] };

        var stopped = service.RequestAsync(request, stop.Token);
        stop.Cancel();
        WindowThread.Pump();

        // What it decides is told on another thread.
        Assert.Equal(ApprovalDecision.Declined, stopped.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());

        var asked = service.RequestAsync(request);
        WindowThread.Pump();
        Assert.Equal(ApprovalDecision.Approved, asked.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult());
    });
}
