using System.Text;
using System.Windows.Threading;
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

        var title = Strings.Get("Approval_Title");
        var message = Describe(request);

        var approved = await _dispatcher
            .InvokeAsync(() => _dialogs.Confirm(title, message))
            .Task
            .ConfigureAwait(false);

        var decision = approved ? ApprovalDecision.Approved : ApprovalDecision.Declined;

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
        text.AppendLine();
        text.AppendLine(Strings.Format("Approval_Component", request.Component));

        if (request.Effects.Count > 0)
        {
            text.AppendLine();
            text.AppendLine(Strings.Get("Approval_Effects_Heading"));

            foreach (var effect in request.Effects)
            {
                text.AppendLine(Strings.Format(
                    "Approval_Effect_" + effect.Kind,
                    effect.Target));
            }
        }

        text.AppendLine();
        text.Append(Strings.Get("Approval_Question"));

        return text.ToString();
    }
}
