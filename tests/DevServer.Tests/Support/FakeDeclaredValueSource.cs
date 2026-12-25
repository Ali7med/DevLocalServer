using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Packages.Declarations;

namespace DevServer.Tests.Support;

/// <summary>Tells what a value is from its name, as the real one does for a declaration that does not say.</summary>
internal sealed class FakeDeclaredValueSource : IDeclaredValueSource
{
    /// <summary>What a declaration says about a value, whatever its name is.</summary>
    public Dictionary<string, DeclaredSetting> Said { get; } = [];

    public OperationResult<DeclaredValues> Required(PackageId packageId, PackageOperation operation) =>
        throw new NotSupportedException("The planner is asked for these.");

    public DeclaredSetting Setting(PackageId packageId, string name) =>
        Said.GetValueOrDefault(name) ?? new DeclaredSetting(ValueDeclaration.ByName(name));

    public IReadOnlyList<string> Secrets(PackageId packageId) => [];

    /// <summary>One value an operation needs, of the kind its name says.</summary>
    public static DeclaredValue Value(string name, string? suggestion = null, string? place = null) => new()
    {
        Name = name,
        DefaultValue = suggestion,
        Setting = new DeclaredSetting(ValueDeclaration.ByName(name), place),
    };
}
