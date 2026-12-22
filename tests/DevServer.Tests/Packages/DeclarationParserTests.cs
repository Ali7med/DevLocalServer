using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Packages.Declarations;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>
/// Verifies the declaration format of 17-PACKAGE_DECLARATION.md, and in particular the
/// rules that exist to stop a declaration becoming an execution engine.
/// </summary>
public sealed class DeclarationParserTests
{
    /// <summary>
    /// The three shapes of `17` §4, reduced to what the format has to express. These are
    /// the demonstration that closed CR-1: an archive, a tool that initializes itself
    /// before it will run, and a vendor installer.
    /// </summary>
    private const string ArchiveShape = """
        {
          "id": "runtime-sample",
          "name": "Runtime Sample",
          "type": "Runtime",
          "revision": "1",
          "versions": [{ "version": "8.3.14", "source": "runtime.zip", "reference": "runtime/8.3.14" }],
          "discovery": {
            "path": ["runtime.exe"],
            "versionProbe": { "executable": "runtime.exe", "argument": "-v", "pattern": "v(\\d+)" }
          },
          "operations": {
            "install": [
              { "kind": "extractArchive", "strip": 0 },
              { "kind": "renderTemplate", "template": "settings.ini", "target": "{root}/settings.ini",
                "values": { "extensionDir": "{root}/ext" } }
            ]
          }
        }
        """;

    private const string SelfInitializingShape = """
        {
          "id": "store-sample",
          "name": "Store Sample",
          "type": "DatabaseServer",
          "revision": "1",
          "versions": [{ "version": "11.4.4", "source": "store.zip", "reference": "store/11.4.4" }],
          "discovery": { "path": ["stored.exe"] },
          "operations": {
            "install": [
              { "kind": "extractArchive", "strip": 1 },
              { "kind": "ensureDirectory", "path": "{dataDir}" },
              { "kind": "renderTemplate", "template": "server.ini", "target": "{root}/server.ini",
                "values": { "dataDir": "{dataDir}", "port": "{port}" } },
              { "kind": "invoke", "executable": "bin/init.exe",
                "arguments": ["--datadir={dataDir}", "--port={port}"], "timeout": "00:05:00" },
              { "kind": "defineService", "executable": "bin/stored.exe",
                "arguments": ["--defaults-file={root}/server.ini"],
                "readiness": { "kind": "port", "port": "{port}", "timeout": "00:00:30" } }
            ]
          }
        }
        """;

    private const string InstallerShape = """
        {
          "id": "tool-sample",
          "name": "Tool Sample",
          "type": "DevelopmentTool",
          "revision": "1",
          "versions": [{ "version": "2.47.1", "source": "tool.exe", "reference": "tool/2.47.1" }],
          "discovery": {
            "registry": [{ "key": "Software/Sample", "value": "InstallPath", "relative": "cmd/tool.exe" }]
          },
          "operations": {
            "install": [
              { "kind": "runInstaller", "arguments": ["/VERYSILENT", "/CURRENTUSER"],
                "targetArgument": "/DIR={root}" }
            ]
          }
        }
        """;

    [Theory]
    [InlineData(ArchiveShape)]
    [InlineData(SelfInitializingShape)]
    [InlineData(InstallerShape)]
    public void The_three_shapes_all_parse(string content)
    {
        // This is CR-1's demonstration in executable form. If a future change to the
        // format breaks one of the three shapes, the claim in `14` §2.2 has been
        // narrowed and this test is where that surfaces.
        var result = DeclarationParser.Parse(content, "test");

        Assert.True(result.IsSuccess, string.Join("; ", result.Problems.Select(p => p.Code)));
    }

    [Fact]
    public void A_self_initializing_tool_keeps_its_steps_in_order()
    {
        // Order is the whole point for this shape: the data directory must exist before
        // the configuration names it, and both must exist before the tool initializes
        // itself. A format that lost ordering would produce a server that will not start.
        var result = DeclarationParser.Parse(SelfInitializingShape, "test");
        var steps = result.Value!.Operations["install"];

        Assert.Collection(
            steps,
            s => Assert.Equal(StepKind.ExtractArchive, s.Kind),
            s => Assert.Equal(StepKind.EnsureDirectory, s.Kind),
            s => Assert.Equal(StepKind.RenderTemplate, s.Kind),
            s => Assert.Equal(StepKind.Invoke, s.Kind),
            s => Assert.Equal(StepKind.DefineService, s.Kind));
    }

    [Fact]
    public void An_unknown_step_kind_is_rejected_rather_than_skipped()
    {
        // The set is closed (`14` §5.6). A declaration reaching for behavior the
        // interpreter does not offer must fail loudly — skipping it would install a
        // package while quietly omitting a step it said was required.
        var content = ArchiveShape.Replace(
            "\"kind\": \"extractArchive\"",
            "\"kind\": \"runScript\"",
            StringComparison.Ordinal);

        var result = DeclarationParser.Parse(content, "test");

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == "DeclarationUnknownStepKind");
    }

    [Fact]
    public void An_absolute_executable_is_rejected()
    {
        // The rule that stops a declaration becoming an arbitrary launcher: an executable
        // lives inside the package's own root. Without it, a declaration could name any
        // program on the machine — the execution engine C47 forbids, in JSON syntax.
        var content = SelfInitializingShape.Replace(
            "\"executable\": \"bin/init.exe\"",
            "\"executable\": \"C:/Windows/System32/cmd.exe\"",
            StringComparison.Ordinal);

        var result = DeclarationParser.Parse(content, "test");

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == "DeclarationPathNotRelative");
    }

    [Fact]
    public void A_path_that_escapes_the_root_is_rejected()
    {
        var content = SelfInitializingShape.Replace(
            "\"executable\": \"bin/init.exe\"",
            "\"executable\": \"../../../Windows/System32/cmd.exe\"",
            StringComparison.Ordinal);

        var result = DeclarationParser.Parse(content, "test");

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == "DeclarationPathEscapesRoot");
    }

    [Fact]
    public void An_unknown_placeholder_is_rejected()
    {
        // Passing it through literally would write "{dataDirectory}" into a configuration
        // file and produce a first-start failure pointing nowhere near the cause. A
        // declaration that could invent substitution names would also be a language.
        var content = SelfInitializingShape.Replace(
            "--datadir={dataDir}",
            "--datadir={dataDirectory}",
            StringComparison.Ordinal);

        var result = DeclarationParser.Parse(content, "test");

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == "DeclarationUnknownPlaceholder");
    }

    [Fact]
    public void A_version_without_an_integrity_reference_is_rejected()
    {
        // An artifact retrieved and never verified is the remote-code-execution path
        // C45 exists to close.
        var content = ArchiveShape.Replace(
            "\"reference\": \"runtime/8.3.14\"",
            "\"reference\": \"\"",
            StringComparison.Ordinal);

        var result = DeclarationParser.Parse(content, "test");

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == "DeclarationIntegrityReferenceMissing");
    }

    [Fact]
    public void An_installer_not_directed_at_the_versioned_root_is_rejected()
    {
        // An installer left to choose its own location breaks version isolation and puts
        // the result outside the boundary CR-13 confines the application to.
        var content = InstallerShape.Replace(
            "\"targetArgument\": \"/DIR={root}\"",
            "\"targetArgument\": \"/DIR=C:/Program Files/Sample\"",
            StringComparison.Ordinal);

        var result = DeclarationParser.Parse(content, "test");

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == "DeclarationInstallerTargetMissing");
    }

    [Fact]
    public void A_declaration_without_an_install_operation_is_rejected()
    {
        var content = ArchiveShape.Replace("\"install\"", "\"repair\"", StringComparison.Ordinal);

        var result = DeclarationParser.Parse(content, "test");

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == "DeclarationNoInstallOperation");
    }

    [Fact]
    public void Malformed_content_is_a_reported_outcome_not_an_exception()
    {
        // A declaration is a file a human edits. Malformed input is an expected outcome
        // (§17.2 class 1), and it travels as a result.
        var result = DeclarationParser.Parse("{ not json", "test");

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == "DeclarationMalformed");
    }

    [Fact]
    public void An_identifier_that_could_traverse_a_path_is_rejected()
    {
        var content = ArchiveShape.Replace("\"runtime-sample\"", "\"../escape\"", StringComparison.Ordinal);

        var result = DeclarationParser.Parse(content, "test");

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == "DeclarationIdInvalid");
    }

    [Fact]
    public void Dependencies_and_conflicts_are_read_with_their_ranges()
    {
        var content = ArchiveShape.Replace(
            "\"discovery\":",
            """
            "dependsOn": [{ "id": "runtime-base", "minimum": "8.0.0", "maximum": "8.9.9" }],
            "incompatibleWith": [{ "id": "other-runtime", "reason": "PortClash" }],
            "discovery":
            """,
            StringComparison.Ordinal);

        var result = DeclarationParser.Parse(content, "test");
        var declaration = result.Value!;

        Assert.True(result.IsSuccess, string.Join("; ", result.Problems.Select(p => p.Code)));
        Assert.Equal("runtime-base", declaration.DependsOn[0].PackageId.Value);
        Assert.Equal("8.0.0", declaration.DependsOn[0].Minimum);
        Assert.Equal("8.9.9", declaration.DependsOn[0].Maximum);
        Assert.Equal("PortClash", declaration.IncompatibleWith[0].ReasonCode);
    }

    [Fact]
    public void A_dependency_with_an_unreadable_identifier_is_reported_not_dropped()
    {
        // The dangerous version of this defect is silence: a typo in a dependency
        // identifier would otherwise remove a requirement, and the install would proceed
        // without checking something the declaration said was needed.
        var content = ArchiveShape.Replace(
            "\"discovery\":",
            """
            "dependsOn": [{ "id": "Not A Valid Id" }],
            "discovery":
            """,
            StringComparison.Ordinal);

        var result = DeclarationParser.Parse(content, "test");

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == "DeclarationDependencyIdInvalid");
    }

    [Fact]
    public void A_declaration_without_dependencies_is_still_valid()
    {
        // The common case, and it stays uncluttered: none of the three shipped
        // declarations depends on another.
        var result = DeclarationParser.Parse(ArchiveShape, "test");

        Assert.True(result.IsSuccess);
        Assert.Empty(result.Value!.DependsOn);
    }

    [Fact]
    public void Alternative_addresses_are_read_in_order_and_are_optional()
    {
        var declared = Alternatives("""["https://a.example/runtime.zip", "https://b.example/runtime.zip"]""");

        Assert.True(declared.IsSuccess);
        Assert.Equal(
            ["https://a.example/runtime.zip", "https://b.example/runtime.zip"],
            declared.Value!.Versions[0].Alternatives);

        Assert.Empty(DeclarationParser.Parse(ArchiveShape, "test").Value!.Versions[0].Alternatives);
    }

    [Theory]
    [InlineData("""["http://a.example/runtime.zip"]""")]
    [InlineData("""["runtime-copy.zip"]""")]
    [InlineData("""[""]""")]
    [InlineData("""[7]""")]
    [InlineData("""[null]""")]
    [InlineData(""" "https://a.example/runtime.zip" """)]
    [InlineData("""["https://a.example/runtime.zip", "https://a.example/runtime.zip"]""")]
    public void An_unusable_alternative_address_is_rejected(string alternatives)
    {
        var result = Alternatives(alternatives);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.DeclarationAlternativeInvalid);
    }

    /// <summary>Parses the archive shape with the given <c>alternatives</c> value.</summary>
    private static OperationResult<PackageDeclaration> Alternatives(string json) =>
        DeclarationParser.Parse(
            ArchiveShape.Replace(
                "\"source\": \"runtime.zip\",",
                $"\"source\": \"runtime.zip\", \"alternatives\": {json},",
                StringComparison.Ordinal),
            "test");

    [Fact]
    public void Parsing_reads_identity_and_discovery_faithfully()
    {
        var result = DeclarationParser.Parse(InstallerShape, "test");
        var declaration = result.Value!;

        Assert.Equal("tool-sample", declaration.Id.Value);
        Assert.Equal(PackageType.DevelopmentTool, declaration.Type);
        Assert.Equal("1", declaration.Revision);
        Assert.Single(declaration.Discovery.Registry);
        Assert.Equal("InstallPath", declaration.Discovery.Registry[0].Value);
    }
}
