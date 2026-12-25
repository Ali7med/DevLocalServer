using DevServer.Core.Abstractions;

namespace DevServer.Packages.Declarations;

/// <summary>What a declaration says about one of its values (`17` §3.18), in its own words.</summary>
/// <param name="Kind">One of <see cref="Kinds"/>. Null when it says none.</param>
/// <param name="Place">The word for the address this port is shown under. Null for none.</param>
public sealed record ValueDeclaration(string? Kind, string? Place)
{
    /// <summary>The words a declaration has for a kind.</summary>
    internal static readonly IReadOnlyDictionary<string, DeclaredValueKind> Kinds =
        new Dictionary<string, DeclaredValueKind>(StringComparer.Ordinal)
        {
            ["text"] = DeclaredValueKind.Text,
            ["port"] = DeclaredValueKind.Port,
            ["folder"] = DeclaredValueKind.Folder,
            ["address"] = DeclaredValueKind.Address,
            ["modules"] = DeclaredValueKind.Modules,
        };

    /// <summary>What one value of a Package is. <paramref name="declaration"/> is null for one that is no longer in the catalog.</summary>
    internal static DeclaredSetting Describe(PackageDeclaration? declaration, string name)
    {
        var said = declaration?.Values.GetValueOrDefault(name);

        return new DeclaredSetting(
            said?.Kind is { } word && Kinds.TryGetValue(word, out var kind) ? kind : ByName(name),
            said?.Place);
    }

    /// <summary>What a value is by its name, for a declaration that does not say.</summary>
    public static DeclaredValueKind ByName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        return name switch
        {
            _ when name.EndsWith("port", StringComparison.OrdinalIgnoreCase) => DeclaredValueKind.Port,
            "documentRoot" => DeclaredValueKind.Folder,
            DeclaredRuntimeAddressSource.RuntimeAddressPlaceholder => DeclaredValueKind.Address,
            "extensions" => DeclaredValueKind.Modules,
            _ => DeclaredValueKind.Text,
        };
    }
}
