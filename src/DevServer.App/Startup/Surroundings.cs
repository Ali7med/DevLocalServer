using DevServer.Core.Abstractions;
using DevServer.Infrastructure.Paths;
using Microsoft.Extensions.DependencyInjection;

namespace DevServer.App.Startup;

/// <summary>
/// What the application takes from the computer it runs on. A run of tests/DevServer.EndToEnd opens it beside the
/// installed one, over a folder of its own; nothing else ever gives another answer.
/// </summary>
internal sealed record Surroundings
{
    /// <summary>Identifier for the per-user single-instance objects (CR-18).</summary>
    public string RunsAs { get; init; } = "DevServer";

    public Func<IAppPaths> CreatePaths { get; init; } = () => new AppPaths();

    /// <summary>Called before everything else is registered, which only adds what is missing.</summary>
    public Action<IServiceCollection> Replace { get; init; } = _ => { };
}
