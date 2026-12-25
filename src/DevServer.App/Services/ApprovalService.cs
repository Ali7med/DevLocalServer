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
    private readonly IPackageIndexSource? _packages;

    /// <summary>What was approved in one question and has not been asked for yet.</summary>
    private readonly List<ApprovalRequest> _granted = [];

    /// <param name="packages">What people call a Package. Without it its identifier is shown.</param>
    public ApprovalService(IDialogService dialogs, Dispatcher dispatcher, ILogger<ApprovalService> log, IPackageIndexSource? packages = null)
    {
        _packages = packages;
        _dialogs = dialogs;
        _dispatcher = dispatcher;
        _log = log;
    }

    public async Task<ApprovalDecision> RequestAsync(
        ApprovalRequest request,
        CancellationToken cancellationToken = default) =>
        (await AskAsync(request, cancellationToken).ConfigureAwait(false)).Decision;

    public async Task<ApprovalAnswer> AskAsync(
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

            return Refused;
        }

        if (TakeGranted(request))
        {
            _log.LogInformation(
                "Approval for {Operation} on {Component} with {EffectCount} effects: {Decision}, in one question with others",
                request.OperationCode,
                request.Component,
                request.Effects.Count,
                ApprovalDecision.Approved);

            return new ApprovalAnswer(ApprovalDecision.Approved, TakesKept: false);
        }

        var name = await NameOfAsync(request.Component, cancellationToken).ConfigureAwait(false);

        var answer = await _dispatcher
            // Stopped while this waited for the window's thread: nobody closes a question that is asked after that.
            .InvokeAsync(() => cancellationToken.IsCancellationRequested ? Refused
                : request.Optional.Count > 0 ? Choose(request, Describe(request))
                : _dialogs.Ask(Question(request, name)) ? new ApprovalAnswer(ApprovalDecision.Approved, TakesKept: false) : Refused)
            .Task
            .ConfigureAwait(false);

        // Recorded either way. `13` §9.3 requires every repair's approval to be logged,
        // and a refusal is the more interesting entry of the two.
        _log.LogInformation(
            "Approval for {Operation} on {Component} with {EffectCount} effects: {Decision}",
            request.OperationCode,
            request.Component,
            request.Effects.Count,
            answer);

        return answer;
    }

    private static ApprovalAnswer Refused { get; } = new(ApprovalDecision.Declined, TakesKept: false);

    /// <inheritdoc />
    public async Task<IDisposable?> RequestTogetherAsync(ApprovalBundle bundle, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(bundle);

        // Asked and answered already, by whoever began this for a reason of its own.
        if (bundle is { PurposeCode: Installing } && AreGranted(bundle.Items))
        {
            return new Nothing();
        }

        var approved = !cancellationToken.IsCancellationRequested && await _dispatcher
            .InvokeAsync(() => !cancellationToken.IsCancellationRequested && _dialogs.Ask(Question(bundle)))
            .Task
            .ConfigureAwait(false);

        // Each by its name, whatever the answer: this question stands for all of theirs.
        _log.LogInformation(
            "Approval for {Purpose} of {Subject} covering {Count} operations ({Operations}): {Decision}",
            bundle.PurposeCode,
            bundle.Subject,
            bundle.Items.Count,
            string.Join(", ", bundle.Items.Select(item => $"{item.Request.OperationCode} {item.Name}")),
            approved ? ApprovalDecision.Approved : ApprovalDecision.Declined);

        if (!approved)
        {
            return null;
        }

        var requests = bundle.Items.Select(item => item.Request).ToArray();

        lock (_granted)
        {
            _granted.AddRange(requests);
        }

        return new Granted(this, requests);
    }

    private const string Installing = "Install";

    private bool AreGranted(IReadOnlyList<ApprovalItem> items)
    {
        lock (_granted)
        {
            return items.All(item => _granted.Any(granted => IsSame(granted, item.Request)));
        }
    }

    /// <summary>Whether exactly this was approved before. It is used up then.</summary>
    private bool TakeGranted(ApprovalRequest request)
    {
        lock (_granted)
        {
            return request.Optional.Count == 0 && _granted.FindIndex(granted => IsSame(granted, request)) is >= 0 and var at && TakeAt(at);
        }

        bool TakeAt(int at)
        {
            _granted.RemoveAt(at);
            return true;
        }
    }

    private static bool IsSame(ApprovalRequest one, ApprovalRequest other) =>
        one.OperationCode == other.OperationCode && one.Component == other.Component && one.Effects.SequenceEqual(other.Effects);

    /// <summary>Holds what was approved, and takes back what nobody asked for in the end.</summary>
    private sealed class Granted(ApprovalService owner, IReadOnlyList<ApprovalRequest> requests) : IDisposable
    {
        public void Dispose()
        {
            lock (owner._granted)
            {
                foreach (var request in requests)
                {
                    owner._granted.RemoveAll(granted => ReferenceEquals(granted, request));
                }
            }
        }
    }

    private sealed class Nothing : IDisposable
    {
        public void Dispose()
        {
        }
    }

    /// <summary>One question for all of it: what it is for, what is installed, how much that is, and the rest behind "Show details".</summary>
    private static DialogContent Question(ApprovalBundle bundle)
    {
        var names = string.Join(Environment.NewLine, bundle.Items.Select(item => $"• \u200E{item.Name}\u200E"));
        var size = InstallText.SizeOf(bundle.Items);
        var installs = names.Length == 0 ? string.Empty
            : names + (size.Length > 0 ? $"{Environment.NewLine}{Environment.NewLine}{size}" : string.Empty);
        var notes = string.Join(Environment.NewLine, bundle.Notes);

        var (title, message) = bundle.PurposeCode switch
        {
            Installing when bundle.Items is [var only] => (Strings.Format(nameof(Strings.Approval_Install_One), only.Name), size),
            Installing => (Strings.Approval_Install_Several, installs),
            _ => (
                Strings.Format("Approval_Title_" + bundle.PurposeCode, bundle.Subject),
                string.Join(
                    $"{Environment.NewLine}{Environment.NewLine}",
                    new[]
                    {
                        notes,
                        installs.Length > 0 ? $"{Strings.Approval_Installs}{Environment.NewLine}{installs}" : string.Empty,
                        Strings.Get("Approval_Message_" + bundle.PurposeCode),
                    }.Where(part => part.Length > 0))),
        };

        return new DialogContent(title, message, Strings.Get("Approval_Confirm_" + bundle.PurposeCode), Strings.Common_Cancel, IsDestructive: false)
        {
            Details = string.Join(
                $"{Environment.NewLine}{Environment.NewLine}",
                bundle.Items.Select(item => string.Join(Environment.NewLine, item.Request.Effects.Select(Line).Prepend(item.Name)))),
        };
    }

    /// <summary>
    /// One operation. What takes something away, stops something or breaks something else is said at once; how the rest is
    /// done is behind "Show details".
    /// </summary>
    private static DialogContent Question(ApprovalRequest request, string name)
    {
        var said = request.Effects.Where(IsWorthSaying).ToArray();
        var message = new StringBuilder(Strings.Get("Approval_Operation_" + request.OperationCode));
        AppendEffects(message.AppendLine(), "Approval_Effects_Heading", said);

        return new DialogContent(
            Strings.Format("Approval_Title_" + request.OperationCode, name),
            message.ToString().TrimEnd(),
            Strings.Get("Approval_Confirm_" + request.OperationCode),
            Strings.Common_Cancel,
            IsDestructive: request.OperationCode is "PackageRemove" or "ConfigurationReset")
        {
            Details = string.Join(Environment.NewLine, request.Effects.Except(said).Select(Line)),
        };
    }

    private static bool IsWorthSaying(ApprovalEffect effect) => effect.Kind
        is ApprovalEffectKind.Delete or ApprovalEffectKind.StopService or ApprovalEffectKind.BreakDependency
        or ApprovalEffectKind.DiscardConfiguration or ApprovalEffectKind.DeregisterService or ApprovalEffectKind.Recycle;

    private static string Line(ApprovalEffect effect) => Strings.Format("Approval_Effect_" + effect.Kind, effect.Target);

    private async Task<string> NameOfAsync(string component, CancellationToken cancellationToken) =>
        _packages is null ? component
            : (await _packages.ReadAsync(cancellationToken).ConfigureAwait(false)).Value?
                .FirstOrDefault(package => package.PackageId.Value == component)?.Name ?? component;

    /// <summary>One window for both questions, whose answers say what they do.</summary>
    private ApprovalAnswer Choose(ApprovalRequest request, string message)
    {
        var (answer, takesKept) = _dialogs.Choose(new DialogContent(
            Strings.Format("Approval_Title_" + request.OperationCode, request.Component),
            message,
            Strings.Get("Approval_Confirm_" + request.OperationCode),
            Strings.Common_Cancel,
            IsDestructive: false,
            FurtherLabel: Strings.Get("Approval_Further_" + request.OperationCode),
            OptionLabel: request is { OffersKept: true, Kept: { } kept } ? Strings.Get("Approval_TakeKept_" + kept.Kind) : null));

        return answer switch
        {
            DialogAnswer.Confirmed => new ApprovalAnswer(ApprovalDecision.Approved, takesKept),
            DialogAnswer.Further => new ApprovalAnswer(ApprovalDecision.ApprovedWithOptional, takesKept),
            _ => Refused,
        };
    }

    /// <summary>
    /// Renders a request with a choice as text: what the operation is, and every change it will make.
    /// </summary>
    /// <remarks>
    /// Every effect is listed rather than summarized. `07` restricts a repair to the
    /// components related to the reported issue, and a user cannot check that against
    /// "repair this package" — only against a list they can read.
    /// </remarks>
    private static string Describe(ApprovalRequest request)
    {
        var text = new StringBuilder();

        // The title names it and asks, and the buttons answer.
        text.AppendLine(Strings.Get("Approval_Operation_" + request.OperationCode));

        AppendEffects(text, "Approval_Effects_Heading", request.Effects);
        AppendEffects(text, "Approval_Optional_Heading", request.Optional);

        if (request.Kept is { } kept)
        {
            text.AppendLine();
            text.AppendLine(Line(kept));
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
            text.AppendLine(Line(effect));
        }
    }
}
