using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Core.Capabilities;

/// <summary>
/// The programs this application starts, and with them the servers Windows runs (CR-107). Whoever starts, stops or looks
/// at a server asks the same way for both.
/// </summary>
public sealed class OutsideServiceRegistry(IServiceRegistry own, IOutsideServers outside, IWindowsServices windows) : IServiceRegistry
{
    /// <inheritdoc />
    public ServiceRegistryEntry Query(ServiceName name) =>
        outside.ServiceOf(name) is { } service ? windows.Query(service) : own.Query(name);

    /// <inheritdoc />
    public Task<OperationResult> RegisterAsync(ServiceRegistration registration, CancellationToken cancellationToken = default) =>
        own.RegisterAsync(registration, cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult> DeregisterAsync(ServiceName name, CancellationToken cancellationToken = default) =>
        own.DeregisterAsync(name, cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult> StartAsync(ServiceName name, CancellationToken cancellationToken = default) =>
        outside.ServiceOf(name) is not { } service ? own.StartAsync(name, cancellationToken)
            : windows.Query(service).State == ServiceRunState.Running ? Task.FromResult(OperationResult.Success())
            : windows.StartAsync(service, cancellationToken);

    /// <inheritdoc />
    public Task<OperationResult> StopAsync(ServiceName name, CancellationToken cancellationToken = default) =>
        outside.ServiceOf(name) is not { } service ? own.StopAsync(name, cancellationToken)
            : windows.Query(service).State == ServiceRunState.Stopped ? Task.FromResult(OperationResult.Success())
            : windows.StopAsync(service, cancellationToken);
}
