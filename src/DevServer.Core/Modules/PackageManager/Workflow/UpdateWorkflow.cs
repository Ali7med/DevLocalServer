using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Core.Modules.PackageManager.Workflow;

/// <summary>
/// Updates a Package: install the new version alongside the old, carrying forward the
/// configuration the new version still declares.
/// </summary>
/// <remarks>
/// <para>
/// <b>An update installs; it does not replace.</b> All three shapes `17` §4.4 defines
/// install into a <em>new</em> versioned root — including the vendor installer, which is
/// directed at the new root — so the previous version stays exactly where it was, with its
/// own configuration, still resolvable by naming its version. That is why this workflow
/// runs through <see cref="InstallationWorkflow"/> rather than beside it: an update is an
/// installation of a new version, and two code paths that must stay identical are two code
/// paths that will not.
/// </para>
/// <para>
/// It also explains why an update captures no restore point (CR-23 as corrected). Nothing
/// prior is modified, so there is nothing to put back — and what protects the user is
/// stronger than a copy of the old state: <b>it is the old state, still installed.</b>
/// </para>
/// <para>
/// The previous version is not removed, and this workflow does not offer to. Removal is a
/// separate operation with its own approval; bundling a deletion into an update would
/// delete something the user approved an <em>installation</em> for.
/// </para>
/// </remarks>
internal sealed class UpdateWorkflow
{
    /// <summary>
    /// The declared operation name. A literal for the same reason as elsewhere in this
    /// module: operation names are declared data owned by the Package Definition layer
    /// (Rule 3).
    /// </summary>
    private const string OperationName = "update";

    private readonly InstallationWorkflow _installation;
    private readonly IPackageConfigurationStore _configuration;
    private readonly ILogger _log;

    public UpdateWorkflow(
        InstallationWorkflow installation,
        IPackageConfigurationStore configuration,
        ILogger log)
    {
        _installation = installation;
        _configuration = configuration;
        _log = log;
    }

    public async Task<UpdateReport> RunAsync(
        UpdateRequest request,
        IProgress<RetrievalProgress>? progress = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var current = request.Current;

        var carry = await PlanCarryForwardAsync(request, cancellationToken).ConfigureAwait(false);

        var install = await _installation.RunAsync(
            request.Target with
            {
                ConfigurationDefaults = carry.Values,
                PreviousRoot = request.Current.InstallRoot,
            },
            OperationName,
            Effects(request, carry),
            progress,
            cancellationToken).ConfigureAwait(false);

        if (install.Result.IsSuccess)
        {
            _log.LogInformation(
                "Updated {Package} from {From} to {To}; {Carried} value(s) carried, {Dropped} dropped",
                current.PackageId.Value,
                current.Version,
                request.Target.Version,
                carry.Carried.Count,
                carry.Dropped.Count);
        }

        return new UpdateReport
        {
            PackageId = current.PackageId,
            FromVersion = current.Version,
            ToVersion = request.Target.Version,
            Result = install.Result,
            InstalledRoot = install.InstalledRoot,
            Record = install.Record,
            FromCache = install.FromCache,
            CarriedForward = carry.Carried,
            Dropped = carry.Dropped,
            PreviousConfigurationUnreadable = carry.PreviousUnreadable,
        };
    }

    /// <summary>
    /// Works out which values survive the version change, and which cannot.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Three cases, and the middle one is the whole question (CR-25). A key both versions
    /// declare keeps <em>the user's</em> value — they set it deliberately. A key only the
    /// new version declares takes the new default; there is nothing to carry. A key only
    /// the old version declared is <b>dropped and named</b>.
    /// </para>
    /// <para>
    /// Dropped rather than carried, because <c>renderTemplate</c> substitutes only what a
    /// declaration declares: a carried-over orphan would sit in the configuration file
    /// substituting into nothing, so the setting would <em>appear</em> preserved and would
    /// not be in force. A value that is visibly gone gets re-entered; a value that is
    /// silently inert gets debugged, at length, against a tool behaving exactly as
    /// configured.
    /// </para>
    /// </remarks>
    private async Task<CarryForward> PlanCarryForwardAsync(
        UpdateRequest request,
        CancellationToken cancellationToken)
    {
        var defaults = request.Target.ConfigurationDefaults;

        var existing = await _configuration.ReadAsync(
            request.Current.PackageId,
            request.Current.Version,
            request.Current.InstallRoot,
            cancellationToken).ConfigureAwait(false);

        if (!existing.IsSuccess || existing.Value is null)
        {
            // The previous configuration is unreadable — a damaged installation, which is
            // `07`'s business. The update still runs: refusing would trap the user, since
            // updating may well be the thing that fixes it. What is lost is only the carry,
            // and that is reported rather than passed off as "nothing to carry".
            _log.LogWarning(
                "Previous configuration for {Package} {Version} could not be read; nothing carried forward",
                request.Current.PackageId.Value,
                request.Current.Version);

            return new CarryForward
            {
                Values = defaults,
                Carried = [],
                Dropped = [],
                PreviousUnreadable = true,
            };
        }

        var previous = existing.Value.Values;
        var merged = new Dictionary<string, string>(defaults, StringComparer.Ordinal);
        var carried = new List<string>();

        foreach (var (key, value) in previous)
        {
            if (!defaults.ContainsKey(key))
            {
                continue;
            }

            merged[key] = value;
            carried.Add(key);
        }

        var dropped = previous.Keys
            .Where(key => !defaults.ContainsKey(key))
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();

        carried.Sort(StringComparer.Ordinal);

        return new CarryForward
        {
            Values = merged,
            Carried = carried,
            Dropped = dropped,
        };
    }

    /// <summary>
    /// The approval effects no declared step describes.
    /// </summary>
    /// <remarks>
    /// Both lists are named, and named <em>before</em> anything is written. A configuration
    /// decision the user is not shown is a configuration decision they debug later without
    /// knowing it was made.
    /// </remarks>
    private static IReadOnlyList<ApprovalEffect> Effects(UpdateRequest request, CarryForward carry)
    {
        var effects = new List<ApprovalEffect>(carry.Carried.Count + carry.Dropped.Count);

        effects.AddRange(carry.Carried.Select(key => new ApprovalEffect
        {
            Kind = ApprovalEffectKind.ChangeConfiguration,
            Target = key,
            PackageId = request.Current.PackageId,
        }));

        effects.AddRange(carry.Dropped.Select(key => new ApprovalEffect
        {
            Kind = ApprovalEffectKind.DiscardConfiguration,
            Target = key,
            PackageId = request.Current.PackageId,
        }));

        return effects;
    }

    private sealed record CarryForward
    {
        public required IReadOnlyDictionary<string, string> Values { get; init; }

        public required IReadOnlyList<string> Carried { get; init; }

        public required IReadOnlyList<string> Dropped { get; init; }

        public bool PreviousUnreadable { get; init; }
    }
}
