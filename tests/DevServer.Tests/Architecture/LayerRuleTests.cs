using System.Reflection;
using DevServer.App.ViewModels;
using Xunit;

namespace DevServer.Tests.Architecture;

/// <summary>
/// Enforces the layer rules that the compiler cannot see because L5 and L6 share one
/// project (14-SOLUTION_ARCHITECTURE.md §4.6, §6.14 rule 3b, constraint C9).
/// </summary>
public sealed class LayerRuleTests
{
    private static readonly Assembly App = typeof(ShellViewModel).Assembly;

    private const string ViewModelNamespace = "DevServer.App.ViewModels";
    private const string ServiceNamespace = "DevServer.App.Services";

    /// <summary>
    /// Assemblies that exist only to draw things. A reference to any of them from L5 is
    /// the boundary violation this file exists to catch.
    /// </summary>
    private static readonly string[] UserInterfaceAssemblies =
    [
        "PresentationFramework",
        "PresentationCore",
        "WindowsBase",
        "System.Windows.Forms",
        "System.Xaml",
    ];

    [Fact]
    public void View_models_never_touch_a_user_interface_type()
    {
        // 14-SOLUTION_ARCHITECTURE.md §7.2 rule 2 and §6.14 rule 3b. The failure this
        // catches is specific and it is the one that actually happens: a ViewModel calls
        // MessageBox.Show to confirm a destructive action, and the destructive path
        // becomes the only path that cannot be tested (§7.2 rule 5). That call appears in
        // no signature, so the scan reads method bodies.
        var violations = new List<string>();

        foreach (var type in App.GetTypes().Where(t => t.Namespace == ViewModelNamespace))
        {
            foreach (var referenced in TypeReferenceScanner.ReferencedTypes(type))
            {
                if (IsUserInterfaceType(referenced))
                {
                    violations.Add($"{type.Name} -> {referenced.FullName}");
                }
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void Presentation_contracts_expose_no_user_interface_type()
    {
        // The L5 half of §6.12: a ViewModel expresses interaction intent through a
        // contract. A contract whose own signature carries a Window, a Brush or a
        // MessageBoxResult hands the UI type straight back to the caller and defeats the
        // separation it was introduced to create.
        var violations = new List<string>();

        var contracts = App.GetTypes()
            .Where(t => t is { IsInterface: true } && t.Namespace == ServiceNamespace);

        foreach (var contract in contracts)
        {
            foreach (var method in contract.GetMethods())
            {
                var signature = method.GetParameters()
                    .Select(p => p.ParameterType)
                    .Append(method.ReturnType);

                violations.AddRange(
                    from type in signature
                    where IsUserInterfaceType(Unwrap(type))
                    select $"{contract.Name}.{method.Name} -> {Unwrap(type).FullName}");
            }
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void View_models_do_not_depend_on_infrastructure()
    {
        // §5.3: a ViewModel calls module contracts. It never opens a connection, reads a
        // file or reaches the catalog directly. The project graph cannot catch this,
        // because DevServer.App legitimately references Infrastructure — the composition
        // root has to.
        var violations = new List<string>();

        foreach (var type in App.GetTypes().Where(t => t.Namespace == ViewModelNamespace))
        {
            var offending = TypeReferenceScanner.ReferencedTypes(type)
                .Where(t => t.Assembly.GetName().Name == "DevServer.Infrastructure")
                .Select(t => $"{type.Name} -> {t.FullName}");

            violations.AddRange(offending);
        }

        Assert.Empty(violations);
    }

    private static bool IsUserInterfaceType(Type type)
    {
        var assembly = type.Assembly.GetName().Name;

        return assembly is not null &&
               UserInterfaceAssemblies.Contains(assembly, StringComparer.OrdinalIgnoreCase);
    }

    private static Type Unwrap(Type type)
    {
        // A Task<T> return says as much about the boundary as a bare T does.
        while (type.IsGenericType && type.GetGenericArguments().Length == 1)
        {
            type = type.GetGenericArguments()[0];
        }

        return type;
    }
}
