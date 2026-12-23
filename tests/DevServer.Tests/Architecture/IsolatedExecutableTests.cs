using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Xml.Linq;
using Xunit;

namespace DevServer.Tests.Architecture;

/// <summary>
/// Enforces the isolation of the two executables nothing in the solution references —
/// <c>DevServer.Elevation</c> and <c>DevServer.ServiceHost</c>
/// (14-SOLUTION_ARCHITECTURE.md §21, CR-13 revision 2, CR-34).
/// </summary>
/// <remarks>
/// <para>
/// <b>Why this file exists at all.</b> Every other conformance check in this folder —
/// <see cref="ModuleEdgeTests"/>, <see cref="LayerRuleTests"/>,
/// <see cref="TypeReferenceScanner"/> — reaches an assembly through a type it can name,
/// and it can only name a type in an assembly this test project references. Both projects
/// checked here are deliberately referenced by nothing: they are reached by being launched
/// or registered, never by being linked. The consequence is that they were invisible to
/// the entire suite. Adding <c>src/DevServer.ServiceHost/</c> — a new executable in the
/// shipped deliverable — broke no test, and nothing had ever asserted that
/// <c>DevServer.Elevation</c> stayed dependency-free, from the day it was built.
/// </para>
/// <para>
/// So this file reads the two projects <b>from disk</b>: the project file as XML, and the
/// compiled assembly as metadata. It never loads either into this process and never binds
/// to a type in either. That is the only way to observe a project without referencing it,
/// and referencing it to make the test easier would delete the property being protected.
/// </para>
/// <para>
/// <b>The constraint is not a style preference in either project.</b> Everything in
/// <c>DevServer.Elevation</c> runs with administrative privilege; <c>DevServer.ServiceHost</c>
/// runs under whatever account the Service Control Manager starts it with. Both project
/// files state, in prose, that they reference nothing, that a helper is duplicated rather
/// than shared, and that there is no HTTP client and must never be one. This file is those
/// prose promises made executable, so that <em>adding</em> a reference fails the build
/// rather than waiting for someone to notice it in review.
/// </para>
/// </remarks>
public sealed class IsolatedExecutableTests
{
    /// <summary>
    /// A project that is part of the shipped deliverable and referenced by nothing, with
    /// the exact dependency set it is allowed to declare and the reason it is allowed
    /// nothing more.
    /// </summary>
    /// <param name="Name">Project directory and assembly name under <c>src/</c>.</param>
    /// <param name="Packages">
    /// The complete, documented <c>PackageReference</c> set. Empty means empty.
    /// </param>
    /// <param name="Privilege">Why this image's dependency surface is a security property.</param>
    private sealed record IsolatedProject(string Name, string[] Packages, string Privilege);

    private static readonly IsolatedProject[] Isolated =
    [
        new(
            "DevServer.Elevation",
            [],
            "every line in it runs with administrative privilege, so the surface that can " +
            "run elevated has to stay exactly the surface a reviewer can read in one " +
            "sitting (CR-13 revision 2). Its own project file says it references nothing " +
            "and that a helper is duplicated here rather than shared — the duplication is " +
            "the price, and it is cheaper than the reference"),

        new(
            "DevServer.ServiceHost",
            ["Microsoft.Extensions.Hosting.WindowsServices", "Microsoft.Extensions.Logging.EventLog"],
            "it runs under whatever account the Service Control Manager starts it with, and " +
            "its whole value is having no configuration surface and no dependency surface " +
            "beyond the base library plus the hosting package (CR-34). Its own project file " +
            "names and justifies each of the two packages it is allowed"),
    ];

    /// <summary>Projects that ARE referenced, and are therefore already covered by the type-graph checks.</summary>
    private static readonly string[] ReachableThroughTheTypeGraph =
    [
        "DevServer.App",
        "DevServer.Core",
        "DevServer.Infrastructure",

        // What AI tools start (CR-74): a second place that puts everything together, referenced by the tests.
        "DevServer.Mcp",
        "DevServer.Packages",
    ];

    /// <summary>
    /// Projects under <c>tests/</c>: they verify the product and are no part of it. They may
    /// reference whatever they need, because nothing shipped references them.
    /// </summary>
    private static readonly string[] NeverShipped =
    [
        // Installs and runs the real packages. Started by hand, not by `dotnet test`.
        "DevServer.EndToEnd",
        "DevServer.Tests",
    ];

    public static TheoryData<string> IsolatedProjectNames()
    {
        var data = new TheoryData<string>();

        foreach (var project in Isolated)
        {
            data.Add(project.Name);
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(IsolatedProjectNames))]
    public void Isolated_executable_declares_no_project_reference(string name)
    {
        // The promise each project file makes in prose: "this project references nothing in
        // this solution and nothing in this solution references it". The second half is
        // already enforced — DevServer.App declares both with ReferenceOutputAssembly=false,
        // and Nothing_references_the_application_project covers the top of the graph. The
        // first half was enforced by nobody, because a project the suite cannot see cannot
        // be checked by the suite.
        var project = Find(name);
        var document = LoadProjectFile(project);

        var references = document.Descendants("ProjectReference")
            .Select(element => (string?)element.Attribute("Include") ?? "(no Include)")
            .ToArray();

        Assert.True(
            references.Length == 0,
            $"""
             {name} declares {references.Length} ProjectReference(s): {string.Join(", ", references)}.

             It is not allowed any, because {project.Privilege}.

             A reference here does not just add code — it adds everything that code
             references, transitively, to an image that is launched with privilege. The
             linked helper that looks free today is the shared type that drags a storage
             library into an elevated process tomorrow. If you need something this project
             already has a copy of, keep the copy: the duplication is deliberate and the
             project file says so.

             If the isolation is genuinely wrong, the decision belongs in
             14-SOLUTION_ARCHITECTURE.md §21 first — not in a .csproj.
             """);
    }

    [Theory]
    [MemberData(nameof(IsolatedProjectNames))]
    public void Isolated_executable_declares_exactly_its_documented_packages(string name)
    {
        // The thing to catch is a package APPEARING. A new PackageReference is one line in a
        // diff, it compiles, it ships, and nothing about it is visible from the application
        // that launches this image. So the assertion is set equality against the documented
        // minimum rather than a deny-list: an unforeseen package fails by default, which is
        // the only way a deny-list of things nobody has thought of yet can work.
        var project = Find(name);
        var document = LoadProjectFile(project);

        var declared = document.Descendants("PackageReference")
            .Select(element => (string?)element.Attribute("Include") ?? "(no Include)")
            .OrderBy(package => package, StringComparer.Ordinal)
            .ToArray();

        var expected = project.Packages.OrderBy(package => package, StringComparer.Ordinal).ToArray();

        var added = declared.Except(expected, StringComparer.OrdinalIgnoreCase).ToArray();
        var removed = expected.Except(declared, StringComparer.OrdinalIgnoreCase).ToArray();

        Assert.True(
            added.Length == 0 && removed.Length == 0,
            $"""
             {name}'s package set is not the documented minimum.
               added:    {Describe(added)}
               missing:  {Describe(removed)}
               declared: {Describe(declared)}
               allowed:  {Describe(expected)}

             The set is closed, because {project.Privilege}.

             Adding one is not forbidden — it is a decision that has to be written down
             before it is taken. Justify the package in the project file's own comment the
             way the existing ones are justified, then add it to this test. Being made to
             edit two places is the point: it is what stops a dependency entering a
             privileged image as a side effect of something else.
             """);
    }

    [Theory]
    [MemberData(nameof(IsolatedProjectNames))]
    public void Isolated_executable_compiles_without_any_networking_type(string name)
    {
        // Of the three checks in this file, this is the one worth having. Both projects say
        // it in their own words — "it never downloads and there must never be an HTTP client
        // here" — and both run with privilege. The ordering that makes elevation defensible
        // at all is that the UNELEVATED application downloads and verifies against a
        // published digest first (§12.6, C45) and hands the privileged side a local path. A
        // network client on the privileged side does not weaken that ordering, it removes
        // it: the process that was only ever supposed to receive a verified path can now
        // fetch its own.
        //
        // Read from the compiled assembly's metadata rather than from its source, because
        // source is where the promise already lives and it is prose. Every type an assembly
        // uses from outside itself appears in its TypeRef table, whether it is named in a
        // signature or only inside a method body — so this catches a client constructed in
        // one line of one method, which is the shape this failure would actually take.
        var project = Find(name);
        var assembly = CompiledAssemblyOf(project);
        var violations = NetworkingReferencesIn(assembly);

        Assert.True(
            violations.Count == 0,
            $"""
             {name} references {violations.Count} networking type or assembly:
               {string.Join($"{Environment.NewLine}  ", violations)}

             There must never be one, because {project.Privilege}.

             Retrieval belongs to the unelevated application, which verifies what it
             retrieved against a published digest and then hands this process a local path
             (§12.6, C45). That ordering is the whole argument for elevating anything. An
             image that can fetch its own input cannot make it.

             If a privileged operation genuinely needs remote data, the fetch goes on the
             unelevated side and the result is passed in as an argument — the same shape
             every existing verb already uses.
             """);
    }

    [Fact]
    public void Every_project_in_the_solution_is_covered_by_a_conformance_check()
    {
        // This is the hole itself, closed. The conformance suite reaches assemblies through
        // referenced types, so a project nobody references is a project nobody checks — and
        // adding one is silent. This test makes the arrival of ANY new project under src/ a
        // failure, which forces the one question that was skipped last time: is it reachable
        // through the type graph, or does it need the from-disk treatment below?
        var root = SolutionRoot;

        var onDisk = Directory
            .GetDirectories(Path.Combine(root, "src"))
            .Select(Path.GetFileName)
            .OfType<string>()
            .OrderBy(directory => directory, StringComparer.Ordinal)
            .ToArray();

        var accounted = ReachableThroughTheTypeGraph
            .Concat(Isolated.Select(project => project.Name))
            .OrderBy(project => project, StringComparer.Ordinal)
            .ToArray();

        var unaccounted = onDisk.Except(accounted, StringComparer.OrdinalIgnoreCase).ToArray();
        var missing = accounted.Except(onDisk, StringComparer.OrdinalIgnoreCase).ToArray();

        Assert.True(
            unaccounted.Length == 0 && missing.Length == 0,
            $"""
             The projects under src/ are not the projects this suite knows about.
               unchecked:      {Describe(unaccounted)}
               expected, gone: {Describe(missing)}

             A new project is not covered by anything until it is classified here. If it is
             referenced by another project, the type-graph checks (ModuleEdgeTests,
             LayerRuleTests, ArchitectureTests) already see it — add it to
             ReachableThroughTheTypeGraph. If nothing references it, they cannot see it at
             all: add it to Isolated with its exact package set and the reason its dependency
             surface is closed, and the three checks above will start applying to it.

             The alternative — referencing it from the test project so the existing checks
             can find it — makes the tests pass by destroying the property that made the
             project worth checking.
             """);

        // A project that builds but is in no solution file is invisible a second way: it is
        // never restored, never built by CI, and its checks here would fail on a clean clone
        // for a reason that looks like a test bug.
        var solution = File.ReadAllText(Path.Combine(root, "DevServer.slnx"));

        var absent = onDisk
            .Where(project => !solution.Contains($"src/{project}/{project}.csproj", StringComparison.Ordinal))
            .ToArray();

        Assert.True(
            absent.Length == 0,
            $"DevServer.slnx does not list: {Describe(absent)}. A project outside the " +
            "solution file is built by nobody, so nothing in this file can observe it.");
    }

    [Fact]
    public void Every_project_under_tests_is_known_built_and_referenced_by_nothing_shipped()
    {
        var onDisk = ProjectNamesUnder("tests");

        Assert.Equal(NeverShipped.Order(StringComparer.Ordinal), onDisk);

        var solution = File.ReadAllText(Path.Combine(SolutionRoot, "DevServer.slnx"));

        Assert.All(onDisk, project =>
            Assert.Contains($"tests/{project}/{project}.csproj", solution, StringComparison.Ordinal));

        var shippedReferences = ProjectNamesUnder("src")
            .SelectMany(project => LoadProject("src", project).Descendants("ProjectReference"))
            .Select(element => Path.GetFileNameWithoutExtension((string?)element.Attribute("Include")));

        Assert.Empty(shippedReferences.Intersect(NeverShipped, StringComparer.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_end_to_end_program_is_not_run_by_dotnet_test()
    {
        // It downloads about 135 MB and opens ports. A test package would opt it in again.
        var project = LoadProject("tests", "DevServer.EndToEnd");

        Assert.Equal("false", project.Descendants("IsTestProject").Single().Value);
        Assert.DoesNotContain(
            project.Descendants("PackageReference"),
            element => (string?)element.Attribute("Include") == "Microsoft.NET.Test.Sdk");
    }

    private static string[] ProjectNamesUnder(string folder) =>
        [.. Directory.GetDirectories(Path.Combine(SolutionRoot, folder))
            .Select(Path.GetFileName)
            .OfType<string>()
            .Order(StringComparer.Ordinal)];

    private static XDocument LoadProject(string folder, string name) =>
        XDocument.Load(Path.Combine(SolutionRoot, folder, name, $"{name}.csproj"));

    private static IsolatedProject Find(string name) =>
        Isolated.Single(project => project.Name == name);

    private static XDocument LoadProjectFile(IsolatedProject project)
    {
        var path = Path.Combine(SolutionRoot, "src", project.Name, $"{project.Name}.csproj");

        Assert.True(File.Exists(path), $"Expected a project file at {path}.");

        return XDocument.Load(path);
    }

    /// <summary>
    /// The assembly this project last produced, located without referencing it.
    /// </summary>
    /// <remarks>
    /// Both projects are built whenever this test project is: <c>DevServer.App</c> declares
    /// each of them as a <c>ProjectReference</c> with <c>ReferenceOutputAssembly="false"</c>
    /// — build order without a compile-time edge — and this project references
    /// <c>DevServer.App</c>. So the output exists, in this configuration, by the time these
    /// tests run. If it is ever missing, that is a build-graph regression and is reported as
    /// a failure rather than skipped: a check that quietly does nothing is the state this
    /// whole file exists to end.
    /// </remarks>
    private static string CompiledAssemblyOf(IsolatedProject project)
    {
        // bin/<Configuration>/<TargetFramework>/. The configuration is read from this test
        // assembly's own path rather than hardcoded, so a Release run checks the Release
        // output and never an older Debug one sitting beside it.
        var configuration = new DirectoryInfo(AppContext.BaseDirectory).Parent?.Name ?? "Debug";
        var output = Path.Combine(SolutionRoot, "src", project.Name, "bin", configuration);

        Assert.True(
            Directory.Exists(output),
            $"{project.Name} has no {configuration} output at {output}. It is built through " +
            "DevServer.App's build-order-only ProjectReference; if that is gone, this " +
            "project is no longer built with the solution and nothing checks it.");

        var candidates = Directory.GetFiles(output, $"{project.Name}.dll", SearchOption.AllDirectories);

        Assert.True(
            candidates.Length > 0,
            $"No {project.Name}.dll under {output}.");

        return candidates[0];
    }

    /// <summary>
    /// Every networking assembly or type the given compiled assembly references.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The scope is the project's <b>own</b> assembly, deliberately, and the alternative was
    /// measured rather than assumed. Walking the whole shipped output folder would also
    /// judge the hosting package's transitive assemblies, one of which
    /// (<c>Microsoft.Extensions.Logging.Console</c>) carries a <c>System.Net</c> reference of
    /// its own today. Failing on that would be a test that reports someone else's code and
    /// cannot be acted on, and the pressure would be to loosen it. What both projects promise
    /// is about the code written in them, and that is exactly what this reads.
    /// </para>
    /// <para>
    /// Metadata is read through <see cref="PEReader"/> rather than by loading the assembly:
    /// loading it would need its dependencies resolvable in this process and would put a
    /// privileged image's code one reflection call away from executing inside the test run.
    /// </para>
    /// </remarks>
    private static IReadOnlyList<string> NetworkingReferencesIn(string assemblyPath)
    {
        var found = new SortedSet<string>(StringComparer.Ordinal);

        using var stream = File.OpenRead(assemblyPath);
        using var portableExecutable = new PEReader(stream);
        var metadata = portableExecutable.GetMetadataReader();

        foreach (var handle in metadata.AssemblyReferences)
        {
            var name = metadata.GetString(metadata.GetAssemblyReference(handle).Name);

            if (IsNetworking(name))
            {
                found.Add($"assembly reference -> {name}");
            }
        }

        foreach (var handle in metadata.TypeReferences)
        {
            var reference = metadata.GetTypeReference(handle);
            var space = NamespaceOf(metadata, reference);

            if (IsNetworking(space))
            {
                found.Add($"type reference -> {space}.{metadata.GetString(reference.Name)}");
            }
        }

        return [.. found];
    }

    /// <summary>
    /// The namespace of a referenced type, walking outward when the reference is to a
    /// nested type — a nested TypeRef carries no namespace of its own, only its enclosing
    /// reference, and reading it as empty would let a nested networking type through.
    /// </summary>
    private static string NamespaceOf(MetadataReader metadata, TypeReference reference)
    {
        for (var depth = 0; depth < 16; depth++)
        {
            var space = metadata.GetString(reference.Namespace);

            if (!string.IsNullOrEmpty(space) ||
                reference.ResolutionScope.Kind != HandleKind.TypeReference)
            {
                return space;
            }

            reference = metadata.GetTypeReference((TypeReferenceHandle)reference.ResolutionScope);
        }

        return string.Empty;
    }

    /// <summary>
    /// Whether an assembly or namespace name belongs to the networking surface. The whole of
    /// <c>System.Net</c> counts, not only <c>System.Net.Http</c>: a socket, a
    /// <c>WebRequest</c> and a DNS lookup are the same promise broken, and naming only HTTP
    /// would invite the version of this that uses <c>System.Net.Sockets</c> instead.
    /// </summary>
    private static bool IsNetworking(string name) =>
        name is "System.Net" ||
        name.StartsWith("System.Net.", StringComparison.Ordinal) ||
        name.StartsWith("Microsoft.Extensions.Http", StringComparison.Ordinal);

    private static string Describe(IReadOnlyCollection<string> names) =>
        names.Count == 0 ? "(none)" : string.Join(", ", names);

    private static readonly string SolutionRoot = FindSolutionRoot();

    private static string FindSolutionRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null && !File.Exists(Path.Combine(current.FullName, "DevServer.slnx")))
        {
            current = current.Parent;
        }

        Assert.True(
            current is not null,
            $"No DevServer.slnx above {AppContext.BaseDirectory}. These checks read the " +
            "projects from disk, which is the only way to observe a project nothing " +
            "references, so they need the source tree and not just the build output.");

        return current!.FullName;
    }
}
