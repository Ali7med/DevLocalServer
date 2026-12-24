using System.Text;
using System.Windows.Threading;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace DevServer.App.Services;

/// <summary>
/// The presentation realization of <see cref="IApprovalService"/>.
/// </summary>
/// <remarks>
/// <para>
/// The workflow declares what it intends to change in stable codes; the wording is
/// chosen here (14-SOLUTION_ARCHITECTURE.md §17.3 rule 5). That split is what lets the
/// same approval appear in Arabic or English without the workflow knowing either
/// language exists.
/// </para>
/// <para>
/// A workflow runs on a background thread, so the dispatcher hop is not optional: a
/// message box created off the user-interface thread would either throw or appear
/// unowned behind the shell.
/// </para>
/// </remarks>
internal sealed class ApprovalService : IApprovalService
{
    private readonly IDialogService _dialogs;
    private readonly Dispatcher _dispatcher;
    private readonly ILogger<ApprovalService> _log;

    public ApprovalService(IDialogService dialogs, Dispatcher dispatcher, ILogger<ApprovalService> log)
    {
        _dialogs = dialogs;
        _dispatcher = dispatcher;
        _log = log;
    }

    public async Task<ApprovalDecision> RequestAsync(
        ApprovalRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        // Cancellation is a refusal, not an error. A workflow that received an exception
        // here would have to decide what an exception means about consent, and the
        // tempting wrong answer is "carry on".
        if (cancellationToken.IsCancellationRequested)
        {
            _log.LogInformation(
                "Approval for {Operation} on {Component} was cancelled before it was shown",
                request.OperationCode,
                request.Component);

            return ApprovalDecision.Declined;
        }

        var message = Describe(request);

        var decision = await _dispatcher
            // Stopped while this waited for the window's thread: nobody closes a question that is asked after that.
            .InvokeAsync(() => cancellationToken.IsCancellationRequested ? ApprovalDecision.Declined
                : request.Optional.Count > 0 ? Choose(request, message)
                : _dialogs.Confirm(Strings.Get("Approval_Title"), message) ? ApprovalDecision.Approved : ApprovalDecision.Declined)
            .Task
            .ConfigureAwait(false);

        // Recorded either way. `13` §9.3 requires every repair's approval to be logged,
        // and a refusal is the more interesting entry of the two.
        _log.LogInformation(
            "Approval for {Operation} on {Component} with {EffectCount} effects: {Decision}",
            request.OperationCode,
            request.Component,
            request.Effects.Count,
            decision);

        return decision;
    }

    /// <summary>One window for both questions, whose answers say what they do.</summary>
    private ApprovalDecision Choose(ApprovalRequest request, string message) =>
        _dialogs.Choose(
            Strings.Format("Approval_Title_" + request.OperationCode, request.Component),
            message,
            Strings.Get("Approval_Confirm_" + request.OperationCode),
            Strings.Get("Approval_Further_" + request.OperationCode)) switch
        {
            DialogAnswer.Confirmed => ApprovalDecision.Approved,
            DialogAnswer.Further => ApprovalDecision.ApprovedWithOptional,
            _ => ApprovalDecision.Declined,
        };

    /// <summary>
    /// Renders the request as text: what the operation is, and every change it will make.
    /// </summary>
    /// <remarks>
    /// Every effect is listed rather than summarized. `07` restricts a repair to the
    /// components related to the reported issue, and a user cannot check that against
    /// "repair this package" — only against a list they can read.
    /// </remarks>
    private static string Describe(ApprovalRequest request)
    {
        var text = new StringBuilder();

        text.AppendLine(Strings.Get("Approval_Operation_" + request.OperationCode));

        // With a choice, the title names it and asks, and the buttons answer.
        if (request.Optional.Count == 0)
        {
            text.AppendLine();
            text.AppendLine(Strings.Format("Approval_Component", request.Component));
        }

        AppendEffects(text, "Approval_Effects_Heading", request.Effects);
        AppendEffects(text, "Approval_Optional_Heading", request.Optional);

        if (request.Optional.Count == 0)
        {
            text.AppendLine();
            text.Append(Strings.Get("Approval_Question"));
        }

        return text.ToString().TrimEnd();
    }

    private static void AppendEffects(StringBuilder text, string heading, IReadOnlyList<ApprovalEffect> effects)
    {
        if (effects.Count == 0)
        {
            return;
        }

        text.AppendLine();
        text.AppendLine(Strings.Get(heading));

        foreach (var effect in effects)
        {
            text.AppendLine(Strings.Format("Approval_Effect_" + effect.Kind, effect.Target));
        }
    }
}
