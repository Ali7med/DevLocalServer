using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Modules.ServiceManager;
using DevServer.Core.Modules.VersionManager;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>
/// Turns "this Package, at this version" into the subject the Service Manager accepts.
/// </summary>
/// <remarks>
/// <para>
/// The two facts a <see cref="ServiceSubject"/> needs come from two different places — the
/// installation record from the Version Manager, the resolved values from the package
/// configuration store — and a declared command line substitutes one into the other. Neither
/// the Project Manager nor the Environment Manager may reach either (`14` §6.11), which is
/// the whole reason CR-43's answer is a capability contract rather than two new edges.
/// </para>
/// <para>
/// <b>One resolution, used by both capabilities in this folder.</b>
/// <see cref="ProjectServiceResolver"/> needs it per supplied Package and
/// <see cref="SuppliedServiceControl"/> needs it per start and stop; a second copy would be a
/// second answer to "which installation is this", and the two would diverge the first time
/// one of them learned about a default version and the other did not.
/// </para>
/// <para>
/// <b>Who wants everything that is installed asks <see cref="IInstalledServices"/></b>, which
/// assembles its subjects here too.
/// </para>
/// </remarks>
internal static class ServiceSubjectFactory
{
    /// <summary>The value that says where a server is that somebody else installed.</summary>
    public const string ServerValue = "server";

    /// <summary>
    /// The subject for one installed version, or a reported reason there is not one.
    /// </summary>
    /// <remarks>
    /// <para>
    /// <b>The exact version, never the nearest.</b> A <c>SuppliedPackage</c> names one version
    /// because an Environment is an answer rather than a requirement (`05`): falling back to
    /// whatever else is installed would let two Projects sharing one Environment run against
    /// different versions, which is the outcome the single-version field exists to prevent.
    /// </para>
    /// <para>
    /// <b>An unreadable configuration yields an empty one rather than a failure.</b> The
    /// Service Manager then reports what it can — most likely that nothing is declared, because
    /// a <c>{port}</c> with no value will not resolve — and the caller gets an answer it can
    /// show. The store's own problems are not swallowed; they travel on the result.
    /// </para>
    /// </remarks>
    public static async Task<OperationResult<ServiceSubject>> ResolveAsync(
        PackageId packageId,
        string version,
        IVersionManager versions,
        IPackageConfigurationStore configuration,
        string component,
        CancellationToken cancellationToken)
    {
        var installed = await versions.InstalledAsync(packageId, cancellationToken).ConfigureAwait(false);

        var record = installed.FirstOrDefault(candidate =>
            string.Equals(candidate.Version, version, StringComparison.Ordinal));

        if (record is null)
        {
            return OperationResult<ServiceSubject>.Failure(Problem.Error(
                ProblemCodes.EnvironmentPackageNotInstalled,
                component: component,
                detail: $"{packageId.Value} {version}"));
        }

        if (record.Outside is not null)
        {
            return OperationResult<ServiceSubject>.Success(Of(record, configuration: null));
        }

        var values = await configuration
            .ReadAsync(packageId, record.Version, record.InstallRoot, cancellationToken)
            .ConfigureAwait(false);

        var subject = Of(record, values.Value);

        return values.Problems.Count > 0
            ? OperationResult<ServiceSubject>.SuccessWithProblems(subject, [.. values.Problems])
            : OperationResult<ServiceSubject>.Success(subject);
    }

    /// <summary>The subject for one installation and what was read of its settings.</summary>
    public static ServiceSubject Of(InstallationRecord record, PackageConfiguration? configuration) => new()
    {
        Installation = record,
        ConfigurationValues = configuration?.Values ?? (record.Outside is { } outside
            // Its settings are its own. What a Project has to be told is where it is.
            ? new Dictionary<string, string>(StringComparer.Ordinal) { [ServerValue] = outside.Address }
            : new Dictionary<string, string>(StringComparer.Ordinal)),
    };
}
