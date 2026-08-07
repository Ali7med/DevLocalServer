using System.Reflection;
using DevServer.Core.Results;
using Xunit;

namespace DevServer.Tests.Architecture;

/// <summary>
/// Enforces the module boundaries of 02-SYSTEM_ARCHITECTURE.md, which the compiler cannot
/// see because the nine modules share one project (14-SOLUTION_ARCHITECTURE.md §4.6).
/// Constraints C6 and C7; the code-level mapping is §6.14.
/// </summary>
/// <remarks>
/// <para>
/// <b>Phase 1 state.</b> No module namespace exists yet — Phase 1 builds the foundation,
/// and the first module arrives in Phase 2. These checks therefore find nothing to reject
/// today. That is the correct result for the current code, not a disabled test: the
/// algorithm runs against whatever module namespaces exist, so the first module added in
/// Phase 2 is checked the moment it appears, without anyone remembering to enable
/// anything. <see cref="Module_namespaces_are_the_ones_the_specification_names"/> also
/// fails if a namespace is introduced under a name that is *nearly* a module name, which
/// is how this convention would otherwise drift.
/// </para>
/// </remarks>
public sealed class ModuleEdgeTests
{
    private static readonly Assembly Core = typeof(OperationResult).Assembly;

    private const string ModuleRoot = "DevServer.Core.Modules";

    /// <summary>
    /// The nine modules of 02-SYSTEM_ARCHITECTURE.md, named exactly as it names them, and
    /// the tenth that CR-2 adds.
    /// </summary>
    /// <remarks>
    /// The Environment Manager is not in `02`, which is locked at version 1.0 and lists
    /// nine. 14-SOLUTION_ARCHITECTURE.md §6.10 records the tenth rather than editing a
    /// locked document, and says in terms that until `02` has a revision <b>that section is
    /// the authority for this module's edges and the conformance suite checks against it</b>.
    /// Leaving it out here would not have been strictness: an unknown module namespace is
    /// invisible to the two edge checks below, so the module with the newest and least
    /// settled boundary would have been the only one nothing was verifying.
    /// </remarks>
    private static readonly string[] Modules =
    [
        "ProjectManager", "PackageManager", "ServiceManager", "VersionManager",
        "ConfigurationManager", "RepositoryManager", "HealthManager", "RepairManager",
        "LoggingManager", "EnvironmentManager",
    ];

    /// <summary>
    /// The only permitted module-to-module edges, reproduced from
    /// 14-SOLUTION_ARCHITECTURE.md §6.11. Logging Manager is absent by design: every
    /// module depends on the logging abstraction, and nothing depends on the module
    /// (§6.9), so an edge *into* Logging Manager would be the cycle that arrangement
    /// exists to prevent.
    /// </summary>
    private static readonly Dictionary<string, string[]> PermittedEdges = new()
    {
        // §6.1, §6.10 and §6.11: two edges declared, both licensed before this line existed
        // — the Package Manager for T-307's verification, and now the Environment Manager
        // for CR-24's assignment (ProjectEnvironmentAssigner). Still no Service Manager: that
        // is slice 3.8's Project half, and what it needs beyond these two edges is CR-43.
        ["ProjectManager"] = ["PackageManager", "ServiceManager", "EnvironmentManager"],
        ["PackageManager"] = ["RepositoryManager", "VersionManager", "ConfigurationManager"],
        ["ServiceManager"] = [],
        ["VersionManager"] = [],
        ["ConfigurationManager"] = [],
        ["RepositoryManager"] = [],
        ["HealthManager"] = ["ConfigurationManager", "ServiceManager", "PackageManager"],
        ["RepairManager"] = ["HealthManager", "PackageManager", "ServiceManager"],
        ["LoggingManager"] = [],

        // §6.10, and the one edge CR-2 grants: the Package Manager, for the only question
        // this module cannot answer itself — is that Package installed at a usable version.
        // No edge to the Service Manager, still deliberately: CR-3 is answered and the module
        // now exists, and the states that depend on services still arrive as an argument. An
        // answered clarification request is not a licence to draw an edge — an entry here
        // would let the first line that reached for it compile.
        ["EnvironmentManager"] = ["PackageManager"],
    };

    [Fact]
    public void Modules_use_only_the_edges_the_specification_permits()
    {
        // C6. Every cross-namespace reference between two module namespaces is an edge,
        // and the edge set of the running code must equal the diagram — no additions, and
        // no reversals. The failure this prevents is the small one: a Repair Manager that
        // reaches the Repository Manager directly to fetch a missing package. It compiles,
        // the tests pass, the review misses it, and the cycle surfaces months later.
        var violations = new List<string>();

        foreach (var (type, owner) in ModuleTypes())
        {
            var permitted = PermittedEdges[owner];

            var offending = TypeReferenceScanner.ReferencedTypes(type)
                .Select(referenced => (referenced, target: OwningModule(referenced)))
                .Where(x => x.target is not null && x.target != owner)
                .Where(x => !permitted.Contains(x.target!))
                .Select(x => $"{owner} -> {x.target}  ({type.Name} uses {x.referenced.Name})");

            violations.AddRange(offending);
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void Modules_are_reached_only_through_their_published_contract()
    {
        // C7 and §6.14 rule 5a. "Published" is defined by position — a contract sits
        // directly in the module namespace, its workflow and internals sit beneath it.
        // Position alone would be satisfiable by refactoring: a developer needing an
        // internal type could promote it one level and the violation would vanish. So the
        // check is on the reference, not on the layout — reaching a nested type of another
        // module is a violation regardless of where the referencing code sits.
        var violations = new List<string>();

        foreach (var (type, owner) in ModuleTypes())
        {
            var offending =
                from referenced in TypeReferenceScanner.ReferencedTypes(type)
                let target = OwningModule(referenced)
                where target is not null && target != owner
                where referenced.Namespace != $"{ModuleRoot}.{target}"
                select $"{type.FullName} reaches into {referenced.FullName}, which is not {target}'s published contract";

            violations.AddRange(offending);
        }

        Assert.Empty(violations);
    }

    [Fact]
    public void Module_namespaces_are_the_ones_the_specification_names()
    {
        // C8 and §6.14 rule 1. The nine modules are neither added to, removed from, merged
        // nor re-wired. A tenth namespace under the module root is a module invented in
        // code — the architecture change Rule 15 requires to be documented first.
        var declared = Core.GetTypes()
            .Select(t => t.Namespace)
            .Where(ns => ns is not null && ns.StartsWith($"{ModuleRoot}.", StringComparison.Ordinal))
            .Select(ns => ns![(ModuleRoot.Length + 1)..].Split('.')[0])
            .Distinct();

        var unknown = declared.Where(name => !Modules.Contains(name)).ToArray();

        Assert.Empty(unknown);
    }

    [Fact]
    public void Domain_vocabulary_stays_out_of_the_module_namespaces()
    {
        // §6.14 rule 3a. Package, Project, Environment and the states are L3 concepts
        // shared by every module. Placing one inside a module namespace would make every
        // other module's use of it register as an edge — the Service Manager contract
        // speaks of a service "exposed by a Package" (§6.13) and would raise a violation
        // for code this architecture requires.
        var vocabulary = new[]
        {
            "Package", "Project", "Environment", "DiagnosticResult", "Severity",
            "OperationResult", "Problem",
        };

        var misplaced = Core.GetTypes()
            .Where(t => t.Namespace?.StartsWith($"{ModuleRoot}.", StringComparison.Ordinal) == true)
            .Where(t => vocabulary.Contains(t.Name, StringComparer.Ordinal))
            .Select(t => t.FullName!)
            .ToArray();

        Assert.Empty(misplaced);
    }

    /// <summary>Every type that belongs to one of the nine modules, paired with its module.</summary>
    private static IEnumerable<(Type Type, string Owner)> ModuleTypes()
    {
        foreach (var type in Core.GetTypes())
        {
            if (OwningModule(type) is { } owner)
            {
                yield return (type, owner);
            }
        }
    }

    /// <summary>The module a type belongs to, or null when it belongs to none.</summary>
    private static string? OwningModule(Type type)
    {
        var ns = type.Namespace;

        if (ns is null || !ns.StartsWith($"{ModuleRoot}.", StringComparison.Ordinal))
        {
            return null;
        }

        var name = ns[(ModuleRoot.Length + 1)..].Split('.')[0];

        return Modules.Contains(name) ? name : null;
    }
}
