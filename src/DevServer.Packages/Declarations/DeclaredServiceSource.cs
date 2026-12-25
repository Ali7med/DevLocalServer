using System.Globalization;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Projects the controllable service an installed version exposes, out of its declaration.
/// </summary>
/// <remarks>
/// <para>
/// The Package Definition layer's half of CR-3. The Core asks "what would I register for
/// this installation"; this reads the declaration and answers in registration facts. Without
/// the projection, the installing workflow and the Service Manager would each have to read a
/// declaration — the one thing Rule 3 removes from every layer but this one.
/// </para>
/// <para>
/// <b>It answers everything except the name.</b> The name is derived by the application
/// (CR-34 consequence 2), which is what makes two declarations unable to collide and a
/// stranded entry attributable. A projection that answered with a name would be a
/// declaration deciding one by another route.
/// </para>
/// <para>
/// A projection over data it is handed: the installation record and the configuration values
/// arrive as arguments and nothing here performs IO (`14` §5.6).
/// </para>
/// </remarks>
public sealed class DeclaredServiceSource : IDeclaredServiceSource
{
    private readonly PackageCatalogProvider _provider;
    private readonly IAppPaths _paths;

    public DeclaredServiceSource(PackageCatalogProvider provider, IAppPaths paths)
    {
        _provider = provider;
        _paths = paths;
    }

    /// <inheritdoc />
    public DeclaredService? Service(
        InstallationRecord record,
        IReadOnlyDictionary<string, string> configurationValues)
    {
        ArgumentNullException.ThrowIfNull(record);
        ArgumentNullException.ThrowIfNull(configurationValues);

        // Windows starts it, and knows with what (CR-107). There is no port to wait for: it says itself when it runs.
        if (record.Outside is { } outside)
        {
            return new DeclaredService
            {
                DisplayName = outside.Service,
                StartType = ServiceStartType.Manual,
                Account = ServiceAccount.LocalSystem,
                Executable = string.Empty,
                Arguments = [],
                Environment = new Dictionary<string, string>(StringComparer.Ordinal),
                ReadinessTimeout = TimeSpan.Zero,
            };
        }

        // An installation whose declaration is no longer shipped exposes nothing this
        // application can describe. Null rather than an error, for the reason the endpoint
        // projection gives: the installation is the user's and still works; it is the catalog
        // that moved on. The service it registered is still deregisterable, because
        // deregistration is keyed on the derived name and needs no declaration at all.
        if (!_provider.IsLoaded)
        {
            return null;
        }

        var found = _provider.Current.Find(record.PackageId);

        if (!found.IsSuccess || found.Value is not { } declaration)
        {
            return null;
        }

        // Every declared operation, not only one. A service may be established by whichever
        // operation runs first — install declares it, repair re-declares it, and remove
        // declares nothing at all — and the same reasoning that made
        // <see cref="DeclaredServiceEndpointSource"/> read them all applies here: a source
        // that read `install` alone would answer nothing for an installation being repaired.
        var declared = declaration.Operations.Values
            .SelectMany(steps => steps)
            .OfType<DefineServiceStep>()
            .FirstOrDefault();

        if (declared is null)
        {
            return null;
        }

        var values = new Dictionary<string, string>(configurationValues, StringComparer.Ordinal)
        {
            [DeclaredStepPlanResolver.RootPlaceholder] = record.InstallRoot,
            [DeclaredValueSource.ProgramsPlaceholder] = _paths.SharedProgramsDirectory,
            [DeclaredValueSource.VersionPlaceholder] = record.Version,
            [DeclaredValueSource.LinePlaceholder] = DeclaredValueSource.LineOf(declaration, record.Version),
        };

        if (record.DataDirectory is { } dataDirectory)
        {
            values[DeclaredValueSource.DataDirectoryPlaceholder] = dataDirectory;
        }

        // One that was installed before there was a key runs without it until it is repaired, updated or
        // its settings are saved. Left out, it would be reported as having no service at all (CR-84).
        foreach (var secret in declaration.Secrets)
        {
            values.TryAdd(secret, string.Empty);
        }

        var resolved = StepResolver.Resolve(
            [declared],
            new StepResolutionContext
            {
                VersionedRoot = record.InstallRoot,
                ArtifactPath = null,
                Values = values,
                Component = record.PackageId.Value,
            });

        // A definition that will not resolve — a `{port}` nobody supplied — is reported as no
        // service rather than as a failure. Refusing here would refuse the operation asking,
        // and one of those operations is the removal of the damaged installation that caused
        // it.
        if (resolved.Value is not [{ } step])
        {
            return null;
        }

        return new DeclaredService
        {
            // The Package's own display name when the step states none. A declaration with
            // one service already carries the answer at identity level, and requiring it
            // twice would be two places for it to be wrong.
            DisplayName = declared.DisplayName.Length > 0 ? declared.DisplayName : declaration.Name,
            StartType = declared.StartType,
            Account = declared.Account,
            Executable = step.Parameters[StepResolver.Parameters.Executable],
            Arguments = step.Arguments,
            Environment = EnvironmentOf(step),
            WorkingDirectory = step.Parameters.GetValueOrDefault(StepResolver.Parameters.ServiceWorkingDirectory),
            ReadinessPort = ReadinessPortOf(step),
            ReadinessTimeout = declared.Readiness.Timeout,
        };
    }

    /// <summary>The resolved environment map (CR-42), read back out of the flat parameters.</summary>
    /// <remarks>
    /// Reassembled from the <c>environment.</c>-prefixed parameters the resolver emitted, the
    /// one place both this projection and the step executor read the same map — one reading in
    /// this layer rather than two that could disagree about the same declaration.
    /// </remarks>
    private static IReadOnlyDictionary<string, string> EnvironmentOf(ResolvedStep step)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);

        foreach (var (key, value) in step.Parameters)
        {
            if (key.StartsWith(StepResolver.Parameters.EnvironmentPrefix, StringComparison.Ordinal))
            {
                environment[key[StepResolver.Parameters.EnvironmentPrefix.Length..]] = value;
            }
        }

        return environment;
    }

    /// <summary>The resolved readiness port, when the declaration observes one.</summary>
    /// <remarks>
    /// Parsed under the invariant culture and bounded to what can actually be bound, exactly
    /// as <see cref="DeclaredServiceEndpointSource"/> does — one reading of a declared port in
    /// this layer rather than two that could disagree about the same declaration.
    /// </remarks>
    private static int? ReadinessPortOf(ResolvedStep step)
    {
        if (!step.Parameters.TryGetValue(StepResolver.Parameters.ReadinessPort, out var declared))
        {
            return null;
        }

        return int.TryParse(declared.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)
            && port is >= 1 and <= 65535
                ? port
                : null;
    }
}
