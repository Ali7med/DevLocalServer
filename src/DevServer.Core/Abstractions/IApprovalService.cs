using DevServer.Core.Domain;

namespace DevServer.Core.Abstractions;

/// <summary>
/// Obtains the user's explicit approval before an operation modifies the environment.
/// </summary>
/// <remarks>
/// <para>
/// Declared here, in L3, and not with the presentation services — this is the
/// correction recorded in 14-SOLUTION_ARCHITECTURE.md §5.5, §6.12 and §8.2. The
/// consumer is an L4 workflow inside this project, L4 may not depend on L5, and
/// <c>DevServer.Core</c> may not reference <c>DevServer.App</c>. A contract placed in
/// the presentation layer would be unreachable by the only code that needs it, which
/// forces the ViewModel to ask <em>before</em> invoking the workflow — and then the
/// workflow cannot require approval at all, only trust that someone asked.
/// </para>
/// <para>
/// The consequence that matters is verification: with the contract here, a test drives
/// a destructive workflow with an approval that refuses and asserts that nothing was
/// modified. That is the one path 07-DIAGNOSTICS_AND_REPAIR.md most needs covered, and
/// it is exactly the path that becomes untestable when a dialog is called from inside a
/// ViewModel (§7.2 rule 5).
/// </para>
/// <para>
/// This contract carries no user-facing text. It describes <em>what will happen</em> in
/// stable codes and resolved values; the presentation layer decides the wording, which
/// is what keeps the domain free of language (§17.3 rule 5, CR-7).
/// </para>
/// </remarks>
public interface IApprovalService
{
    /// <summary>
    /// Asks whether the described changes may proceed.
    /// </summary>
    /// <remarks>
    /// A caller that does not await this, or proceeds on anything other than
    /// <see cref="ApprovalDecision.Approved"/>, has bypassed C23. Cancellation is a
    /// refusal, not an error: a cancelled request returns
    /// <see cref="ApprovalDecision.Declined"/> rather than throwing, because a workflow
    /// interpreting an exception as consent is the failure mode this contract exists to
    /// remove.
    /// </remarks>
    Task<ApprovalDecision> RequestAsync(ApprovalRequest request, CancellationToken cancellationToken = default);

    /// <summary>The same question, with the answer for <see cref="ApprovalRequest.Kept"/> as well.</summary>
    /// <remarks>Whoever cannot ask that has not been told to take it away, so it is kept.</remarks>
    async Task<ApprovalAnswer> AskAsync(ApprovalRequest request, CancellationToken cancellationToken = default) =>
        new(await RequestAsync(request, cancellationToken).ConfigureAwait(false), TakesKept: false);

    /// <summary>
    /// Asks once for several changes that belong together, such as everything a new Project needs.
    /// </summary>
    /// <remarks>
    /// <para>
    /// It replaces the questions and not the approval. Every operation still asks through <see cref="RequestAsync"/>
    /// before it changes anything, and is answered from what was approved here only when it asks for exactly that:
    /// the same operation, on the same component, with the same effects, and once. One that turns out to do anything
    /// else is asked about on its own.
    /// </para>
    /// <para>
    /// Refused unless it is implemented, so that whoever refuses everything refuses this too.
    /// </para>
    /// </remarks>
    /// <returns>What was approved, for as long as it is held. Null when the answer was no.</returns>
    Task<IDisposable?> RequestTogetherAsync(ApprovalBundle bundle, CancellationToken cancellationToken = default) =>
        Task.FromResult<IDisposable?>(null);
}

/// <summary>Several changes that are asked about in one question.</summary>
public sealed record ApprovalBundle
{
    /// <summary>A stable code for what they are for, never a sentence.</summary>
    public required string PurposeCode { get; init; }

    /// <summary>What they are done for, as a Project's name. Empty when they are for themselves.</summary>
    public string Subject { get; init; } = string.Empty;

    public required IReadOnlyList<ApprovalItem> Items { get; init; }

    /// <summary>What is done as well that is no operation on a Package, already in words. Empty for nothing.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
}

/// <param name="TakesKept">Whether the user chose that what is kept otherwise goes too.</param>
public sealed record ApprovalAnswer(ApprovalDecision Decision, bool TakesKept);

/// <param name="Name">What to call it: the product and its version.</param>
/// <param name="DownloadBytes">What has to be fetched for it. Zero when it is here, and null when nobody says.</param>
public sealed record ApprovalItem(string Name, ApprovalRequest Request, long? DownloadBytes = null);

/// <summary>The user's answer.</summary>
public enum ApprovalDecision
{
    /// <summary>Not approved. The operation must not modify anything.</summary>
    Declined = 0,

    /// <summary>
    /// Approved. The operation may proceed, within the scope it described and without
    /// <see cref="ApprovalRequest.Optional"/>.
    /// </summary>
    Approved = 1,

    /// <summary>Approved together with everything in <see cref="ApprovalRequest.Optional"/>.</summary>
    ApprovedWithOptional = 2,
}

/// <summary>
/// What an operation intends to change, in terms the presentation layer can render and
/// a test can assert on.
/// </summary>
public sealed record ApprovalRequest
{
    /// <summary>A stable code for the kind of operation, never a sentence.</summary>
    public required string OperationCode { get; init; }

    /// <summary>The component the operation concerns, per 07-DIAGNOSTICS_AND_REPAIR.md.</summary>
    public required string Component { get; init; }

    /// <summary>
    /// Every change the operation intends to make, enumerated.
    /// </summary>
    /// <remarks>
    /// Enumerated rather than summarized because `07` restricts a repair to the
    /// components related to the reported issue: an approval that says "repair this"
    /// cannot be checked against that restriction, while a list of effects can — by the
    /// user reading it, and by a test.
    /// </remarks>
    public required IReadOnlyList<ApprovalEffect> Effects { get; init; }

    /// <summary>
    /// What is done as well when the user chooses that. It has an answer of its own, so one question
    /// covers both, and plain approval never includes it.
    /// </summary>
    public IReadOnlyList<ApprovalEffect> Optional { get; init; } = [];

    /// <summary>What stays although it belongs to what goes, so that nobody has to wonder. Null when there is nothing.</summary>
    public ApprovalEffect? Kept { get; init; }

    /// <summary>
    /// Whether the user can choose in the same question that <see cref="Kept"/> goes too. It goes with either way to say
    /// yes, and nothing but that choice includes it.
    /// </summary>
    public bool OffersKept { get; init; }
}

/// <summary>One intended change.</summary>
public sealed record ApprovalEffect
{
    public required ApprovalEffectKind Kind { get; init; }

    /// <summary>The target, resolved. A path, a service name, or a setting key.</summary>
    public required string Target { get; init; }

    /// <summary>The Package the effect belongs to, when it belongs to one.</summary>
    public PackageId? PackageId { get; init; }
}

/// <summary>
/// The kinds of change that require approval.
/// </summary>
/// <remarks>
/// Closed, and closed deliberately: an operation whose effect is not in this set cannot
/// describe itself to the user, and an operation that cannot describe itself must not
/// run. Adding a kind is a visible change, which is the point.
/// </remarks>
public enum ApprovalEffectKind
{
    /// <summary>A file or directory will be created.</summary>
    Create = 0,

    /// <summary>Existing content will be overwritten.</summary>
    Overwrite = 1,

    /// <summary>A file or directory will be deleted.</summary>
    Delete = 2,

    /// <summary>A running service will be stopped.</summary>
    StopService = 3,

    /// <summary>A service will be started.</summary>
    StartService = 4,

    /// <summary>A configuration value will be changed.</summary>
    ChangeConfiguration = 5,

    /// <summary>
    /// Another installed Package will be left requiring something that is gone.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A kind of its own rather than a warning alongside the approval, because a second
    /// channel is a channel someone forgets to read. It is named, never used to block
    /// (CR-14 rule 5): it is the user's machine, and what they may not have is a removal
    /// that happens without saying what it breaks.
    /// </para>
    /// <para>
    /// Numbered explicitly, like every other member. The presentation layer resolves the
    /// wording by appending <c>Kind.ToString()</c> to a resource key, and a member added
    /// without a number takes the value of the one before it — two names for one value,
    /// after which <c>ToString</c> returns whichever the runtime finds first and the
    /// removal approval silently describes itself as a configuration change.
    /// </para>
    /// </remarks>
    BreakDependency = 6,

    /// <summary>
    /// A configuration value the user had set will not survive this operation.
    /// </summary>
    /// <remarks>
    /// Raised by an update whose new version no longer declares a value the old one did
    /// (CR-25). Named rather than dropped quietly, and named <em>before</em> anything is
    /// written: a value that is visibly gone gets re-entered, while a value that
    /// disappeared silently gets debugged, at length, against a tool that is behaving
    /// exactly as configured.
    /// </remarks>
    DiscardConfiguration = 7,

    /// <summary>
    /// An artifact will be fetched from a repository before anything is changed.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Added with CR-28, which made a repair retrieve. Before it, a retrieval could only
    /// describe itself as <see cref="Create"/> — true, because a download writes a file, and
    /// useless, because the line read <c>Create: mariadb-11.4.4-winx64.zip</c> and said
    /// nothing about a network. The approval exists so the user can check what will happen
    /// against a list they can read (`07`), and a list that hides the one effect leaving the
    /// machine is a list that has been read and has not informed.
    /// </para>
    /// <para>
    /// It is also the effect §12.5 rule 4 makes it hardest to describe honestly. Approval
    /// precedes retrieval, so at the moment the user is asked there is no artifact, no
    /// resolved path and no measured size — the target here is the <em>declared</em>
    /// location, and it is all this application can truthfully name at that point.
    /// </para>
    /// <para>
    /// The kind is deliberately not graded as modifying the environment. A retrieval writes
    /// into this application's own download directory (CR-6) and touches nothing the user
    /// installed, so treating it as a modification would make every operation that fetches
    /// anything look destructive — and the one thing a user must be able to trust about this
    /// list is that its entries are proportionate.
    /// </para>
    /// </remarks>
    Retrieve = 8,

    /// <summary>
    /// A Windows service will be registered, with an administrator's consent.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Added with CR-3, which made a controllable service a registered Windows service rather
    /// than a child process this application owns. The distinction the user needs is that
    /// this one <b>outlives the application</b>: it may start at boot, and closing the window
    /// does not undo it (CR-4 revision 2). An installation that quietly added a machine-wide
    /// entry under that description would be an installation the user consented to under a
    /// different one.
    /// </para>
    /// <para>
    /// The consent prompt Windows raises is a <em>second</em> approval and not a substitute
    /// for this one (CR-13 revision 2 consequence 2). This list is where the user learns
    /// what the prompt is going to be for; the prompt itself names an executable and says
    /// nothing about a Package.
    /// </para>
    /// </remarks>
    RegisterService = 9,

    /// <summary>A Windows service entry will be taken off the machine.</summary>
    /// <remarks>
    /// Named separately from <see cref="Delete"/>, which is about files. CR-3(a) requires a
    /// removal to deregister — otherwise a broken entry survives its files and Windows
    /// retries it at every boot — and an approval that described it as deleting a directory
    /// would not have told the user that something machine-wide is being undone.
    /// </remarks>
    DeregisterService = 10,

    /// <summary>A folder will be moved to the Recycle Bin, where the user can bring it back from.</summary>
    Recycle = 11,

    /// <summary>A database stays on its server.</summary>
    KeepDatabase = 12,

    /// <summary>A database stays on its server, and has to: something else uses it too.</summary>
    KeepSharedDatabase = 13,
}
