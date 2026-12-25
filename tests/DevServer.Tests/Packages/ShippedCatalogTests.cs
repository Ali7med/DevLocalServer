using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Packages.Steps;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>
/// Verifies the declarations that actually ship, not reduced samples of them.
/// </summary>
/// <remarks>
/// <para>
/// <c>DeclarationParserTests</c> proves the format expresses the three shapes. This
/// proves the files in <c>Content/Declarations</c> are valid against that format — a
/// different claim, and the one that decides whether the application has a catalog on
/// first run or an empty list and a warning.
/// </para>
/// <para>
/// A declaration is shipped product content, so an invalid one is a build-time defect
/// rather than a runtime condition. Catching it here means catching it before it is
/// packaged, instead of as a user-visible gap in the package list.
/// </para>
/// </remarks>
public sealed class ShippedCatalogTests
{
    [Fact]
    public void Every_shipped_declaration_is_valid()
    {
        var catalog = ShippedDeclarations.Catalog;

        // Named codes rather than a count, so a failure says which rule was broken.
        Assert.Empty(catalog.Problems.Select(p => $"{p.Component}: {p.Code} {p.Detail}"));
    }

    [Theory]
    [InlineData("mysql", "charset=utf8mb4\ncollation=utf8mb4_bin", "CREATE DATABASE `{database}` CHARACTER SET 'utf8mb4' COLLATE 'utf8mb4_bin'")]
    [InlineData("mariadb", "charset=latin1\ncollation=latin1_swedish_ci", "CREATE DATABASE `{database}` CHARACTER SET 'latin1' COLLATE 'latin1_swedish_ci'")]
    [InlineData("postgresql", "encoding=UTF8\ncollate=C\nctype=C\nicu=und", "LOCALE_PROVIDER icu ICU_LOCALE 'und' LC_COLLATE 'C'")]
    [InlineData("postgresql", "encoding=UTF8\ncollate=C\nctype=C\nbuiltin=C.UTF-8", "LOCALE_PROVIDER builtin BUILTIN_LOCALE 'C.UTF-8'")]
    [InlineData("postgresql", "encoding=WIN1256\ncollate=Arabic_Iraq.1256\nctype=Arabic_Iraq.1256\nprovider=libc", "ENCODING 'WIN1256' LOCALE_PROVIDER libc LC_COLLATE 'Arabic_Iraq.1256'")]
    public void A_database_server_makes_a_database_as_it_described_one(string package, string said, string statement)
    {
        Assert.True(PackageId.TryCreate(package, out var id));
        var databases = ShippedDeclarations.Catalog.Find(id.Value).Value!.Databases!;
        var options = DatabaseOptions.Read(said);

        var arguments = databases.CreateAs
            .Select(way => way.Arguments.Select(argument => DatabaseOptions.Fill(
                argument.Replace("{port}", "1", StringComparison.Ordinal).Replace("{host}", "here", StringComparison.Ordinal).Replace("{user}", "me", StringComparison.Ordinal), options)).ToList())
            .First(way => !way.Contains(null));

        Assert.Contains(statement, arguments[^1]);
        Assert.NotNull(databases.Describe);
    }

    [Theory]
    [InlineData("\"describe\"", "\"described\"")]
    [InlineData("\"createAs\"", "\"createdAs\"")]
    [InlineData("{collation}", "{order}")]
    public void A_server_that_describes_what_it_cannot_make_is_refused(string from, string to)
    {
        var documents = ShippedDeclarations.Documents.ToDictionary(StringComparer.Ordinal);
        documents["mysql.json"] = documents["mysql.json"].Replace(from, to, StringComparison.Ordinal);

        Assert.Contains(
            PackageCatalog.Load(documents).Problems,
            problem => problem is { Code: ProblemCodes.DeclarationDatabasesInvalid, Detail: "createAs" });
    }

    [Theory]
    [InlineData("\"backslash\"", "\"backslashes\"", "backslashes")]
    [InlineData("(?<cut>", "(", null)]
    [InlineData("\"\\\\bSONAME", "\"(\\\\bSONAME", null)]
    [InlineData("\"^FLUSH", "\"FLUSH", null)]
    [InlineData("\"^FLUSH", "\"^(FLUSH", null)]
    [InlineData("\"^FLUSH", "\"^(?=F)FLUSH", null)]
    [InlineData("\"^FLUSH", "\"^(F)\\\\1LUSH", null)]
    public void How_a_file_is_read_has_to_be_understood(string from, string to, string? detail)
    {
        var documents = ShippedDeclarations.Documents.ToDictionary(StringComparer.Ordinal);
        Assert.Contains(from, documents["mysql.json"], StringComparison.Ordinal);
        documents["mysql.json"] = documents["mysql.json"].Replace(from, to, StringComparison.Ordinal);

        var problem = Assert.Single(PackageCatalog.Load(documents).Problems, problem => problem.Code == ProblemCodes.DeclarationDatabasesInvalid);
        Assert.True(detail is null || problem.Detail == detail);
    }

    /// <summary>Two installed versions can have the same databases, and then a database of one is a database of the other.</summary>
    [Theory]
    [InlineData("mysql", "8.4.11", "8.4.13", true)]
    [InlineData("postgresql", "18.6", "18.7", true)]
    [InlineData("postgresql", "17.12", "18.7", false)]
    public void Where_a_server_keeps_its_databases_is_known(string package, string one, string other, bool isSame)
    {
        Assert.True(PackageId.TryCreate(package, out var id));
        var provider = ShippedDeclarations.Provider();
        var source = new DeclaredDatabaseSource(provider, new DeclaredServiceEndpointSource(provider));

        Assert.StartsWith(@"D:\data", FolderOf(one), StringComparison.Ordinal);
        Assert.Equal(isSame, FolderOf(one) == FolderOf(other));

        string FolderOf(string version) => source.Server(
            FakeVersionManager.Record(id.Value, version) with { DataDirectory = @"D:\data" },
            new Dictionary<string, string> { ["port"] = "3308" })!.Folder!;
    }

    [Theory]
    [InlineData("mysql")]
    [InlineData("mariadb")]
    [InlineData("postgresql")]
    public void Every_database_server_says_how_a_file_is_read_and_what_is_in_a_database(string package)
    {
        Assert.True(PackageId.TryCreate(package, out var id));
        var databases = ShippedDeclarations.Catalog.Find(id.Value).Value!.Databases!;

        Assert.NotNull(databases.Content);
        Assert.NotEmpty(databases.Import!.LeaveOut);

        // Without these a file could run programs, or an error in it would pass for a success.
        Assert.Contains(package == "postgresql" ? "--set=ON_ERROR_STOP=1" : "--binary-mode", databases.Import.Program.Arguments);
        Assert.True(package == "postgresql" ? databases.Import.Before.Count > 0 : databases.Import.Program.Arguments.Contains("--local-infile=0"));

        // What a server gives out it has to take back, however large one value in it is.
        Assert.Equal(package != "postgresql", databases.Ready is { } ready && ready.Arguments[^1].Contains("max_allowed_packet", StringComparison.Ordinal));
        Assert.All(
            package == "postgresql" ? [] : new[] { databases.Save, databases.Load, databases.Import.Program },
            program => Assert.Contains("--max-allowed-packet=1G", program.Arguments));
    }

    [Fact]
    public void The_catalog_contains_every_demonstrated_shape()
    {
        // Three of these are the tools `17` §4 used to close CR-1: an archive, a server
        // that initializes its own data directory, and a vendor installer. The fourth
        // shape — a tool distributed as one already-runnable file — is what `placeArtifact`
        // was added for, and `composer` is what demonstrates it. If any disappears, the
        // shipped catalog no longer covers the shapes the format was proven against.
        //
        // `node` is not a shape: it is the second archive, and it is here because it is a
        // runtime a user of this application actually needs. Named anyway, because a
        // catalog entry silently disappearing is the failure this test exists to catch.
        var catalog = ShippedDeclarations.Catalog;

        var ids = catalog.Declarations.Select(d => d.Id.Value).ToArray();

        Assert.Equal(28, catalog.Count);
        Assert.Contains("php-pdo-sqlsrv", ids);
        Assert.Contains("rust", ids);
        Assert.Contains("w64devkit", ids);
        Assert.Contains("laravel-cli", ids);
        Assert.Contains("xdebug", ids);
        Assert.Contains("php", ids);
        Assert.Contains("mariadb", ids);
        Assert.Contains("git", ids);
        Assert.Contains("node", ids);
        Assert.Contains("composer", ids);

        // Not a sixth shape either — the second database server, added because a user of
        // this application asked for it. Named here for the same reason as `node`: a catalog
        // entry disappearing silently is what this test exists to catch.
        Assert.Contains("mysql", ids);

        // Nor are these a fifth shape. Both are §4.2's shape without the initializer — an
        // archive, a rendered configuration, a declared service — and adding a column to
        // `17` §4.6 for either would suggest the format had been stretched when it was not.
        //
        // What they DO prove is CR-35, and it is not a claim about the format: they are the
        // first two Packages whose rendered configuration binds them to a DIFFERENT Package.
        // The two need genuinely different configuration — one hands a request on over
        // FastCGI in its own syntax, the other in its own — and the entire difference between
        // them is two templates and the values their declarations substitute. Nothing in any
        // workflow knows a web server exists, which is the sentence CR-35 consequence 1 was
        // written to keep true.
        Assert.Contains("apache", ids);
        Assert.Contains("nginx", ids);

        // A database whose release lines cannot read each other's files, and the two pages that
        // manage databases in the browser (CR-56).
        Assert.Contains("postgresql", ids);
        Assert.Contains("phpmyadmin", ids);
        Assert.Contains("adminer", ids);

        // Catches the mail the sites send (CR-64).
        Assert.Contains("mailpit", ids);

        // What sites use beside a relational database, what one of them runs on, and how PHP
        // speaks to both (CR-71).
        Assert.Contains("mongodb", ids);
        Assert.Contains("mongodb-tools", ids);
        Assert.Contains("garnet", ids);
        Assert.Contains("dotnet", ids);
        Assert.Contains("phpredis", ids);
        Assert.Contains("php-mongodb", ids);

        // Search, file storage and the command line of WordPress (CR-81).
        Assert.Contains("meilisearch", ids);
        Assert.Contains("rustfs", ids);
        Assert.Contains("wp-cli", ids);

        // Gives a site a public address (CR-73).
        Assert.Contains("cloudflared", ids);
    }

    [Fact]
    public void Every_shipped_declaration_can_be_installed_and_repaired()
    {
        // `03` lists repair as a Package operation. A shipped declaration without one
        // would make the repair slice undemonstrable for that package, which is the kind
        // of gap that surfaces in Phase 6 rather than now.
        var catalog = ShippedDeclarations.Catalog;

        foreach (var declaration in catalog.Declarations.Where(declaration => declaration.PartOf is null))
        {
            Assert.True(
                declaration.Operations.ContainsKey(OperationName.Install),
                $"{declaration.Id} declares no install operation");

            Assert.True(
                declaration.Operations.ContainsKey(OperationName.Repair),
                $"{declaration.Id} declares no repair operation");
        }
    }

    [Fact]
    public void Php_is_fetched_from_the_folder_its_vendor_does_not_empty()
    {
        // releases/ holds only the newest patch of each branch, so a pinned version answers
        // 404 there after the next release; releases/archives/ keeps every build.
        var php = ShippedDeclarations.Catalog.Declarations.Single(d => d.Id.Value == "php");

        Assert.All(php.Versions, version => Assert.StartsWith(
            "https://downloads.php.net/~windows/releases/archives/", version.Source, StringComparison.Ordinal));
    }

    [Fact]
    public void Every_program_says_where_a_copy_of_it_may_be()
    {
        // Without that the list says "Not installed" to somebody who has it (CR-86).
        var silent = ShippedDeclarations.Catalog.Declarations
            .Where(declaration => declaration.PartOf is null && declaration.Tool is null)
            .Where(declaration => declaration.Discovery is { SearchPath.Count: 0, WellKnown.Count: 0, Registry.Count: 0 })
            .Select(declaration => declaration.Id.Value);

        // A compiler of this name comes with much else, and would be taken for this one.
        Assert.Equal(["w64devkit"], silent);
    }

    [Fact]
    public void MySql_is_started_so_that_it_can_be_stopped_cleanly()
    {
        // Without both, mysqld installs no console handler: a stop kills it in the middle of
        // its work and every start is a crash recovery.
        var mysql = ShippedDeclarations.Catalog.Declarations.Single(d => d.Id.Value == "mysql");

        Assert.All(mysql.Operations.Values.SelectMany(steps => steps).OfType<DefineServiceStep>(), service =>
        {
            Assert.Contains("--no-monitor", service.Arguments);
            Assert.Contains("--console", service.Arguments);
        });
    }

    [Fact]
    public void Every_template_a_declaration_renders_is_shipped_beside_it()
    {
        // A declaration naming a template that was not packaged fails at install, on the
        // user's machine, after they chose to install it. It is a packaging defect and
        // belongs here.
        var catalog = ShippedDeclarations.Catalog;
        var templates = Path.Combine(AppContext.BaseDirectory, "Content", "Templates");

        var referenced = catalog.Declarations
            .SelectMany(d => d.Operations.Values)
            .SelectMany(steps => steps)
            .OfType<RenderTemplateStep>()
            .Select(step => step.Template)
            .Distinct(StringComparer.Ordinal);

        foreach (var template in referenced)
        {
            Assert.True(
                File.Exists(Path.Combine(templates, template)),
                $"Template {template} is referenced by a declaration but was not shipped");
        }
    }

    [Fact]
    public void A_web_server_with_https_refuses_unknown_names_there_too_or_not_at_all()
    {
        // Half of it would look finished: refused without HTTPS and answered with it.
        var documents = ShippedDeclarations.Documents.ToDictionary(entry => entry.Key, entry => entry.Value, StringComparer.Ordinal);
        documents["nginx.json"] = documents["nginx.json"].Replace("\"secureUnknownTemplate\"", "\"misspelled\"", StringComparison.Ordinal);

        var problem = Assert.Single(PackageCatalog.Load(documents).Problems);

        Assert.Equal((ProblemCodes.DeclarationSitesInvalid, "unknownTemplate"), (problem.Code, problem.Detail));
    }

    [Fact]
    public void Every_placeholder_in_a_shipped_template_is_one_its_declaration_supplies()
    {
        // The other half of the packaging claim above, and the half that actually bites. A
        // template naming a placeholder its step does not supply renders no file at all: the
        // renderer refuses rather than writing "{documentRoot}" into a server's configuration
        // and letting the operation report success. So the failure is real — but it happens
        // on the user's machine, during an install they chose, and it is a defect in shipped
        // content that nothing before this test could catch.
        //
        // It is not hypothetical. A configuration file is exactly the kind of text that
        // contains braces for its own reasons: a log format with a %{Referer}i field in it,
        // or a ${SRVROOT} expansion, reads as a placeholder to the renderer and stops the
        // install.
        //
        // Checked through the PRODUCTION renderer rather than by scanning for braces here. A
        // second reader would be a second idea of what a placeholder looks like, and the two
        // would disagree about exactly the template nobody thought to test.
        var catalog = ShippedDeclarations.Catalog;
        var templates = Path.Combine(AppContext.BaseDirectory, "Content", "Templates");

        var faults = new List<string>();

        var steps = catalog.Declarations
            .SelectMany(d => d.Operations.Values.SelectMany(operation => operation)
                .OfType<RenderTemplateStep>()
                .Select(step => (Package: d.Id.Value, Step: step)));

        foreach (var (package, step) in steps)
        {
            var text = File.ReadAllText(Path.Combine(templates, step.Template));

            // The keys the step supplies, given values that could not be mistaken for
            // anything real. What is asserted is which NAMES resolve, never what they
            // resolve to — the values arrive from configuration at install time.
            var supplied = step.Values.Keys.ToDictionary(
                name => name,
                _ => "x",
                StringComparer.Ordinal);

            if (!TemplateRenderer.TryRender(text, supplied, out _, out var unresolved))
            {
                faults.Add($"{package}: {step.Template} names {string.Join(", ", unresolved)}");
            }
        }

        Assert.Empty(faults);
    }

    [Fact]
    public void No_shipped_declaration_hardcodes_a_port()
    {
        // CR-13: the application runs as a standard user and cannot bind below 1024, so a
        // port has to be a value the user can change rather than one baked into shipped
        // content. A declaration writing a literal port into a configuration file would
        // also be unchangeable without editing product content, which `05` forbids.
        //
        // Asserted on the absence of literals rather than on the value of resolved ports:
        // resolution happens against configuration that does not exist yet, so a test
        // reading numbers out of these files would pass by finding none — proving nothing
        // while looking thorough.
        var catalog = ShippedDeclarations.Catalog;

        var literals = catalog.Declarations
            .SelectMany(d => d.Operations.Values.SelectMany(steps => steps))
            .SelectMany(DeclaredValues)
            .Where(value => int.TryParse(value, out _))
            .ToArray();

        Assert.Empty(literals);
    }

    [Fact]
    public void Every_declared_operation_name_is_one_the_workflow_can_dispatch()
    {
        // The four names in OperationName are the entire vocabulary the workflow knows.
        // A shipped declaration carrying a fifth — "uninstall", say — would look complete
        // to whoever wrote it while being an operation no code path can ever reach, so
        // the package would simply have no removal and nothing would say so.
        //
        // Read from the loaded catalog, which is sound only because
        // Every_shipped_declaration_is_valid already proves nothing was excluded: the
        // loader drops an invalid declaration rather than failing, so a test that only
        // inspected what loaded could otherwise pass by inspecting less.
        var catalog = ShippedDeclarations.Catalog;

        var illegal = catalog.Declarations
            .SelectMany(d => d.Operations.Keys
                .Where(name => !OperationName.All.Contains(name, StringComparer.Ordinal))
                .Select(name => $"{d.Id.Value}: {name}"))
            .ToArray();

        Assert.Empty(illegal);
    }

    [Fact]
    public void Every_step_in_every_shipped_operation_uses_one_of_the_declared_kinds()
    {
        // The closed set is the answer to CR-1, and it is only closed while the count is
        // fixed. A kind added for one awkward tool is the change `17` §1 requires to be
        // visible and reviewed, and this assertion is the mechanism: the number cannot
        // move without someone editing it here and saying why.
        //
        // It moved from six to seven for `placeArtifact`, and that is the review. The
        // shape it covers is a tool distributed as one already-runnable file — no
        // container to expand and nothing to execute — which none of the original six
        // could express: extractArchive needs an archive, and runInstaller *runs* what it
        // was handed, which is exactly what must not happen to a file that is the tool.
        var catalog = ShippedDeclarations.Catalog;

        Assert.Equal(7, Enum.GetValues<StepKind>().Length);

        var unknown = catalog.Declarations
            .SelectMany(d => d.Operations.Values.SelectMany(steps => steps))
            .Where(step => !Enum.IsDefined(step.Kind))
            .ToArray();

        Assert.Empty(unknown);
    }

    [Fact]
    public void An_operation_a_package_does_not_support_is_absent_rather_than_empty()
    {
        // An empty step list runs nothing and reports success, which the user reads as
        // "it was repaired". Absence is reported as an unsupported operation instead —
        // the difference between the application saying it did nothing and the
        // application saying it did something it did not do.
        var catalog = ShippedDeclarations.Catalog;

        var empty = catalog.Declarations
            .SelectMany(d => d.Operations.Where(o => o.Value.Count == 0)
                .Select(o => $"{d.Id.Value}: {o.Key}"))
            .ToArray();

        Assert.Empty(empty);
    }

    [Fact]
    public void No_removal_names_a_location_outside_the_package_root()
    {
        // CR-14 states removal as a boundary: exactly one versioned root goes, and
        // everything outside it is retained. A removal step naming an absolute path, or
        // climbing out with "..", deletes or overwrites something the user never agreed
        // to lose — and unlike an install, there is nothing to undo it with, because a
        // removal's restore point captures the record and the rendered configuration and
        // deliberately not the payload.
        var catalog = ShippedDeclarations.Catalog;

        var escaping = catalog.Declarations
            .SelectMany(RemovalSteps)
            .SelectMany(step => DeclaredTargets(step.Step)
                .Where(Escapes)
                .Select(target => $"{step.Package}: {target}"))
            .ToArray();

        Assert.Empty(escaping);
    }

    [Fact]
    public void No_removal_names_the_data_directory()
    {
        // The data directory is the one thing on the machine that cannot be downloaded
        // again: it is the user's databases, hosted by the package rather than owned by
        // it. `{dataDir}` resolves outside the versioned root by design, so a removal
        // step that mentions it at all is a removal that reaches past its boundary —
        // whether it means to delete it, rewrite it, or merely pass it to something that
        // will. Asserted on the mention, not on the intent, because the intent is not
        // visible in a declaration.
        var catalog = ShippedDeclarations.Catalog;

        var mentions = catalog.Declarations
            .SelectMany(RemovalSteps)
            .SelectMany(step => DeclaredTargets(step.Step)
                .Concat(DeclaredValues(step.Step))
                .Select(value => $"{step.Package}: {value}"))
            .Where(entry => entry.Contains("{dataDir}", StringComparison.Ordinal))
            .ToArray();

        Assert.Empty(mentions);
    }

    [Fact]
    public void A_removal_only_runs_something_the_package_itself_provides()
    {
        // Deletion of the versioned root is derived from the installation record (§10.4),
        // never declared. What is left for a declaration to say is the one thing the
        // record cannot: that this package ships its own uninstaller and it must be run
        // first. Any other kind in a removal writes files during a removal — extracting
        // an archive or rendering a template while tearing the package down recreates
        // exactly what is about to be deleted, and leaves it behind if the removal then
        // stops partway.
        var catalog = ShippedDeclarations.Catalog;

        var writing = catalog.Declarations
            .SelectMany(RemovalSteps)
            .Where(step => step.Step is not InvokeStep)
            .Select(step => $"{step.Package}: {step.Step.Kind}")
            .ToArray();

        Assert.Empty(writing);
    }

    [Fact]
    public void Only_a_package_that_installs_itself_declares_a_removal()
    {
        // The two directions are separate failures, which is why this is an equality and
        // not two containment checks.
        //
        // A package expanded from an archive declaring a removal has declared work the
        // record-driven deletion already does, so it would be done twice — and the second
        // time against paths that no longer exist.
        //
        // A vendor-installed package declaring none leaves the vendor's own uninstall
        // entry registered on the machine after the root is gone: an entry pointing at
        // nothing, which the user cannot remove through this application or through
        // Windows.
        //
        // Keyed on the step kind rather than on the package identifier, so it stays a
        // statement about shapes — Rule 3 — rather than a list of three tools that has to
        // be edited every time the catalog grows.
        //
        // An archive that unpacks itself is a program too, and is told where by 7-Zip's own
        // `-o`. It registers nothing with Windows, so deleting its files is the whole of it.
        var catalog = ShippedDeclarations.Catalog;

        foreach (var declaration in catalog.Declarations)
        {
            var installsItself = declaration.Operations[OperationName.Install]
                .OfType<RunInstallerStep>()
                .Any(step => step.TargetArgument != "-o{root}");

            Assert.Equal(
                installsItself,
                declaration.Operations.ContainsKey(OperationName.Remove));
        }
    }

    [Fact]
    public void Nothing_but_install_re_runs_an_initializer_over_the_data_directory()
    {
        // A server that initializes its own data directory will do so exactly once
        // safely. Run again over a directory that already holds tables, the initializer
        // either refuses — turning a repair into a reported failure the user cannot act
        // on — or succeeds and overwrites the system tables, which is data loss caused by
        // the operation the user chose in order to fix things.
        //
        // Update is included in the prohibition and not only repair: an update installs a
        // new versioned root beside the old one, but `{dataDir}` is shared across both,
        // so an initializer in an update points at data that already exists just as
        // surely as one in a repair.
        var catalog = ShippedDeclarations.Catalog;

        var reinitializing = catalog.Declarations
            .SelectMany(d => d.Operations
                .Where(o => o.Key != OperationName.Install)
                .SelectMany(o => o.Value.OfType<InvokeStep>()
                    .Where(step => step.Arguments.Any(a => a.Contains("{dataDir}", StringComparison.Ordinal)))
                    .Select(step => $"{d.Id.Value}: {o.Key} invokes {step.Executable}")))
            .ToArray();

        Assert.Empty(reinitializing);
    }

    [Fact]
    public void Every_value_a_shipped_declaration_suggests_is_one_it_actually_substitutes()
    {
        // CR-29b. A suggestion for a value no step reads is one an author believes is in
        // effect and nothing consumes — the declaration looks configured and the field
        // never appears. The validator already refuses a name outside the substitution set;
        // this is the stricter claim about the shipped files, that every suggestion belongs
        // to work the Package actually declares.
        var catalog = ShippedDeclarations.Catalog;

        var provider = new PackageCatalogProvider();
        provider.Set(catalog);

        // Asked through the published projection rather than by re-reading the steps here.
        // A test that worked out the substitutions itself would agree with itself and go on
        // passing while the contract a screen actually reads reported something else.
        var source = new DeclaredValueSource(provider);
        var unused = new List<string>();

        foreach (var declaration in catalog.Declarations)
        {
            var substituted = Enum.GetValues<PackageOperation>()
                .Select(operation => source.Required(declaration.Id, operation))
                .Where(reported => reported.IsSuccess)
                .SelectMany(reported => reported.Value!.Values)
                .Select(value => value.Name)
                .ToHashSet(StringComparer.Ordinal);

            unused.AddRange(declaration.Defaults.Keys
                .Where(name => !substituted.Contains(name))
                .Select(name => $"{declaration.Id.Value}: {name}"));
        }

        Assert.Empty(unused);
    }

    [Fact]
    public void Every_shipped_declaration_says_what_kind_of_setting_each_of_its_values_is()
    {
        // And says what the screens knew by name before (`17` §3.18): an installation made earlier must not
        // find its port turned into a text.
        var catalog = ShippedDeclarations.Catalog;
        var provider = new PackageCatalogProvider();
        provider.Set(catalog);
        var source = new DeclaredValueSource(provider);

        foreach (var declaration in catalog.Declarations)
        {
            var values = Enum.GetValues<PackageOperation>()
                .SelectMany(operation => source.Required(declaration.Id, operation).Value?.Values ?? [])
                .DistinctBy(value => value.Name)
                .ToArray();

            Assert.Equal(
                values.Select(value => value.Name).Order(StringComparer.Ordinal),
                declaration.Values.Where(value => value.Value.Kind is not null).Select(value => value.Key).Order(StringComparer.Ordinal));
            Assert.All(values, value => Assert.Equal(ValueDeclaration.ByName(value.Name), value.Setting.Kind));
        }
    }

    [Fact]
    public void Only_a_web_server_suggests_a_port_below_1024_and_only_the_browser_s_own()
    {
        // Until 2026-12-23 this forbade every such port, because CR-13 runs this application as
        // a standard user. Windows has no privileged ports: the end-to-end run serves on 80 and
        // 443 without elevation (CR-55). The rest of that range still belongs to other services,
        // and an address needs no number only on 80.
        //
        // Asserted on the suggestions rather than on the steps: `No_shipped_declaration_
        // hardcodes_a_port` above already forbids a literal inside a step, and this is the
        // one place a number is now allowed to appear at all.
        var catalog = ShippedDeclarations.Catalog;

        var privileged = catalog.Declarations
            .Where(declaration => declaration.Defaults.TryGetValue("port", out var port) &&
                !(port == "80" && declaration.Type == PackageType.WebServer))
            .Select(declaration => (declaration.Id.Value, Port: declaration.Defaults["port"]))
            .Where(entry => !int.TryParse(entry.Port, out var port) || port is < 1024 or > 65535)
            .Select(entry => $"{entry.Value}: {entry.Port}")
            .ToArray();

        Assert.Empty(privileged);
    }

    [Fact]
    public void Only_web_servers_suggest_the_same_port()
    {
        // Two servers suggesting one port is a collision every user meets who installs
        // both and accepts what they are offered. Installing the second one now moves it to a
        // free port, so web servers may both ask for 80, where an address needs no number.
        // For anything else a different number is still the better suggestion.
        var catalog = ShippedDeclarations.Catalog;

        var suggested = catalog.Declarations
            .Where(declaration => declaration.Defaults.ContainsKey("port") && declaration.Type != PackageType.WebServer)
            .Select(declaration => declaration.Defaults["port"])
            .ToArray();

        Assert.Equal(suggested.Length, suggested.Distinct(StringComparer.Ordinal).Count());
    }

    // ---- CR-40: the runtime a server hands dynamic requests to is a service somebody starts ----

    [Fact]
    public void Anything_a_server_hands_dynamic_requests_to_declares_a_service_of_its_own()
    {
        // CR-40, answered. A declaration that substitutes {runtimeAddress} is one that
        // forwards work to a process it does not contain, and `17` §3.5 rule 1 confines
        // defineService to the declaring Package's own root — so if the Package it requires
        // declares no service, nothing in this catalog starts the listener and the first
        // dynamic page fails with the tool's own error.
        //
        // Keyed on what the declaration substitutes rather than on a runtimeAddress default,
        // because CR-39 removed those defaults — the address is now offered from the installed
        // runtime, not shipped in the server. The invariant is unchanged and its subject is the
        // same servers; only the fact identifying them moved from a default to a substitution.
        var catalog = ShippedDeclarations.Catalog;

        var forwarders = catalog.Declarations.Where(SubstitutesRuntimeAddress).ToArray();

        var unserved = forwarders
            .Where(declaration => !declaration.DependsOn.Any(dependency =>
                DeclaresAService(catalog, dependency.PackageId)))
            .Select(declaration => declaration.Id.Value)
            .ToArray();

        Assert.NotEmpty(forwarders);
        Assert.Empty(unserved);
    }

    [Fact]
    public void A_server_is_offered_its_runtimes_declared_address_out_of_the_box()
    {
        // CR-40 consequence 2, now closed by CR-39. The agreement between a server and the
        // runtime it forwards to is no longer two static suggestions lined up by hand — the web
        // servers ship no runtimeAddress suggestion at all. It is derived: the projection a
        // screen reads offers 127.0.0.1:{the runtime's own declared service port}, so a fresh
        // install of a runtime and a server works with no typing and the two cannot disagree.
        // Decidable here, over shipped content, rather than on the user's machine.
        var catalog = ShippedDeclarations.Catalog;

        var provider = new PackageCatalogProvider();
        provider.Set(catalog);

        var endpoints = new DeclaredServiceEndpointSource(provider);
        var addresses = new DeclaredRuntimeAddressSource(provider, endpoints);

        var forwarders = catalog.Declarations.Where(SubstitutesRuntimeAddress).ToArray();

        Assert.NotEmpty(forwarders);

        foreach (var forwarder in forwarders)
        {
            // Its declared runtimes, installed — the state a machine is in when a developer
            // has the server's dependency on disk.
            var installed = forwarder.DependsOn.Select(dependency => dependency.PackageId).ToArray();

            var offered = addresses.Offered(forwarder.Id, installed);

            Assert.True(
                offered.TryGetValue("runtimeAddress", out var address),
                $"{forwarder.Id.Value}: nothing offered for runtimeAddress");

            // Loopback and the runtime's own declared service port, so the two agree by
            // construction rather than by a suggestion someone remembered to keep in step.
            var runtime = forwarder.DependsOn
                .Select(dependency => catalog.Find(dependency.PackageId))
                .Where(found => found.IsSuccess && found.Value is not null)
                .Select(found => found.Value!)
                .First(required => DeclaresAService(catalog, required.Id));

            var port = endpoints.Endpoints(runtime.Id, runtime.Defaults).Single().Port;

            Assert.Equal($"127.0.0.1:{port}", address);
        }
    }

    /// <summary>Whether a declaration substitutes <c>{runtimeAddress}</c> — a server forwarding to a runtime.</summary>
    /// <remarks>
    /// Read from what the steps substitute rather than from a default, because CR-39 removed the
    /// runtimeAddress defaults: the address is offered from the installed dependency, and what
    /// still marks a server as forwarding is that it renders the placeholder into its config.
    /// </remarks>
    private static bool SubstitutesRuntimeAddress(PackageDeclaration declaration) =>
        declaration.Operations.Values
            .SelectMany(steps => steps)
            .OfType<RenderTemplateStep>()
            .Any(step => step.Values.Values.Any(value =>
                value.Contains("{runtimeAddress}", StringComparison.Ordinal)));

    [Fact]
    public void Every_declared_service_resolves_against_the_suggestions_it_ships_with()
    {
        // A defineService step is only worth anything if it produces a command line. This
        // takes each one through the projection the Service Manager and the installing
        // workflow both read, with nothing supplied but the declaration's own suggestions —
        // which is the state a machine is in when a developer accepts every default.
        //
        // Null is the projection's answer for a definition that will not resolve, and it is
        // reported as "this Package declares no service" rather than as a failure. So a
        // declaration whose service substitutes a value it never suggests would install,
        // register nothing, and appear on no screen — with nothing anywhere saying why.
        var catalog = ShippedDeclarations.Catalog;

        var provider = new PackageCatalogProvider();
        provider.Set(catalog);

        var source = new DeclaredServiceSource(provider, TestAppPaths.At(@"C:\DevServer"));
        var unresolved = new List<string>();

        foreach (var declaration in catalog.Declarations.Where(d => DeclaresAService(catalog, d.Id)))
        {
            var version = declaration.Versions[0].Version;
            var root = Path.Combine(Path.GetTempPath(), declaration.Id.Value, version);

            var service = source.Service(
                new InstallationRecord
                {
                    PackageId = declaration.Id,
                    Version = version,
                    InstallRoot = root,
                    DataDirectory = Path.Combine(root, "data"),
                    DeclarationRevision = declaration.Revision,
                    InstalledAt = DateTimeOffset.UnixEpoch,
                    CreatedPaths = [],
                },
                declaration.Defaults);

            if (service is null)
            {
                unresolved.Add(declaration.Id.Value);
                continue;
            }

            // Inside its own root, which is `17` §3.5 rule 1 confirmed against the resolved
            // path rather than only at validation.
            Assert.StartsWith(root, service.Executable, StringComparison.OrdinalIgnoreCase);

            // And the readiness the declaration names actually became a port. A service
            // whose port did not resolve waits for nothing and reports Running the instant
            // the Service Control Manager accepts it.
            Assert.NotNull(service.ReadinessPort);
        }

        Assert.Empty(unresolved);
    }

    /// <summary>Whether a Package in this catalog declares a controllable service.</summary>
    private static bool DeclaresAService(PackageCatalog catalog, PackageId packageId)
    {
        var found = catalog.Find(packageId);

        return found.IsSuccess
            && found.Value is { } declaration
            && declaration.Operations.Values.SelectMany(steps => steps).OfType<DefineServiceStep>().Any();
    }

    /// <summary>Every step of a declared removal, tagged with the package that declared it.</summary>
    private static IEnumerable<(string Package, DeclaredStep Step)> RemovalSteps(PackageDeclaration declaration)
    {
        if (!declaration.Operations.TryGetValue(OperationName.Remove, out var steps))
        {
            return [];
        }

        return steps.Select(step => (Package: declaration.Id.Value, Step: step));
    }

    /// <summary>Whether a declared location leaves the root it is resolved against.</summary>
    private static bool Escapes(string target) =>
        (target.Length > 1 && target[1] == ':')
        || target.StartsWith('/')
        || target.StartsWith('\\')
        || target.Split('/', '\\').Contains("..");

    /// <summary>The values a step declares that name a location on disk.</summary>
    private static IEnumerable<string> DeclaredTargets(DeclaredStep step) => step switch
    {
        EnsureDirectoryStep directory => [directory.Path],
        RenderTemplateStep template => [template.Target],
        InvokeStep invoke => [invoke.Executable],
        DefineServiceStep service => [service.Executable],
        RunInstallerStep installer => [installer.TargetArgument],
        PlaceArtifactStep place => [place.Target],
        _ => [],
    };

    /// <summary>Every value a step declares that could hold a port.</summary>
    private static IEnumerable<string> DeclaredValues(DeclaredStep step) => step switch
    {
        RenderTemplateStep template => template.Values.Values,
        InvokeStep invoke => invoke.Arguments,
        DefineServiceStep service =>
            service.Arguments.Concat(service.Readiness.Port is { } port ? [port] : []),
        RunInstallerStep installer => installer.Arguments,
        _ => [],
    };
}
