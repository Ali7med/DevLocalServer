using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Results;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Checks a declaration against the rules of 17-PACKAGE_DECLARATION.md §3.5.
/// </summary>
/// <remarks>
/// <para>
/// Validation happens once, when the catalog loads, and not at the point of use. A
/// declaration that would escape its root or demand elevation must be rejected before
/// the user has chosen to install it — discovering it mid-operation means reporting a
/// failure after the environment has already been touched.
/// </para>
/// <para>
/// Every rule here exists because breaking it has a consequence, not because it makes
/// the format tidy. The comments say which consequence.
/// </para>
/// </remarks>
public static partial class DeclarationValidator
{
    /// <summary>Substitutions the interpreter resolves. A declaration may use no others.</summary>
    /// <remarks>
    /// <para>
    /// <b>Closed, and closed the way the step kinds are.</b> `17` §3.5 rule 3 fixes the set
    /// because a declaration that could introduce its own names would be a language, and §1
    /// says a tool needing something the set does not hold requires <em>adding</em> it — a
    /// code change reviewed as an architecture change, never a field a declaration author
    /// reaches for. The names are pinned in the conformance suite, so a seventh arrives by
    /// someone editing a test that says why there are six.
    /// </para>
    /// <para>
    /// <b>The last two were added on 2026-08-01, for CR-35.</b> Binding one Package to
    /// another is a rendered configuration file, and the two facts such a file needs could
    /// not be said: <c>documentRoot</c>, the directory a server publishes, and
    /// <c>runtimeAddress</c>, where the runtime it hands dynamic requests to is listening.
    /// Both are facts about an installation rather than constants, so both are supplied
    /// values — which is the fail-closed direction: an operation nobody answered is refused
    /// before it is approved, instead of running against a literal somebody guessed.
    /// </para>
    /// <para>
    /// Neither name says which tool, and that is not politeness. This assembly is scanned
    /// for tool names and fails the build on one occurrence (`14` §5.6), so a shared
    /// vocabulary can only describe <em>roles</em> — what publishes files, what answers a
    /// dynamic request — and never the products that happen to fill them.
    /// </para>
    /// </remarks>
    private static readonly string[] KnownPlaceholders =
    [
        "{root}", "{dataDir}", "{version}", "{line}", "{port}", "{mailPort}", "{documentRoot}", "{runtimeAddress}",
        "{extensions}", "{programs}", "{filesPort}", "{key}",
    ];

    /// <summary>
    /// Validates a declaration, returning every problem found rather than the first.
    /// </summary>
    /// <remarks>
    /// All problems, because an author fixing a declaration should see the whole list —
    /// reporting one at a time turns a five-minute correction into five rounds.
    /// </remarks>
    public static OperationResult Validate(PackageDeclaration declaration)
    {
        ArgumentNullException.ThrowIfNull(declaration);

        var problems = new List<Problem>();
        var component = declaration.Id.Value;

        if (string.IsNullOrWhiteSpace(declaration.Name))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationNameMissing, component));
        }

        if (string.IsNullOrWhiteSpace(declaration.Revision))
        {
            // Without a revision the installation record cannot tell that the declaration
            // changed since the install, so removal cannot know it is reading a different
            // layout than the one it is undoing (§10.4).
            problems.Add(Problem.Error(ProblemCodes.DeclarationRevisionMissing, component));
        }

        if (declaration.Versions.Count == 0)
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationNoVersions, component));
        }

        foreach (var version in declaration.Versions)
        {
            ValidateVersion(version, component, problems);
        }

        if (!declaration.Operations.ContainsKey(OperationName.Install))
        {
            // A package that cannot be installed is not a package.
            problems.Add(Problem.Error(ProblemCodes.DeclarationNoInstallOperation, component));
        }

        foreach (var (name, steps) in declaration.Operations)
        {
            if (!OperationName.All.Contains(name, StringComparer.Ordinal))
            {
                problems.Add(Problem.Error(ProblemCodes.DeclarationUnknownOperation, component, name));
                continue;
            }

            if (steps.Count == 0)
            {
                // An empty operation would report success without doing anything, which
                // is worse than declaring the operation unsupported.
                problems.Add(Problem.Error(ProblemCodes.DeclarationEmptyOperation, component, name));
            }

            foreach (var step in steps)
            {
                ValidateStep(step, component, problems);
            }
        }

        ValidateDiscovery(declaration.Discovery, component, problems);
        ValidateDefaults(declaration, component, problems);
        ValidateValues(declaration, component, problems);
        ValidateSites(declaration.Sites, component, problems);
        ValidateUpdates(declaration.Updates, component, problems);
        ValidateTool(declaration.Tool, component, problems);
        ValidateModules(declaration, component, problems);
        ValidateDatabases(declaration.Databases, component, problems);

        if (declaration.Tunnel is { } tunnel)
        {
            RequireRelative(tunnel.Executable, component, problems);
            RequireContainedPath(tunnel.Executable, component, problems);

            // The name goes into a web server's settings, so a pattern has to say what one looks like.
            if (!tunnel.Arguments.Any(argument => argument.Contains(DeclaredTunnel.AddressPlaceholder, StringComparison.Ordinal)) ||
                !tunnel.Arguments.Any(argument => argument.Contains(DeclaredTunnel.ControlPlaceholder, StringComparison.Ordinal)) ||
                !tunnel.NamePath.StartsWith('/') || !tunnel.ReadyPath.StartsWith('/') || !Names(tunnel.NamePattern, "1"))
            {
                problems.Add(Problem.Error(ProblemCodes.DeclarationTunnelInvalid, component));
            }
        }

        foreach (var file in declaration.Dumps is { } dumps ? new[] { dumps.Script, dumps.Watch } : [])
        {
            if (!file.StartsWith(DeclaredSiteSource.RootPrefix, StringComparison.Ordinal))
            {
                problems.Add(Problem.Error(ProblemCodes.DeclarationDumpsInvalid, component, file));
                continue;
            }

            RequireContainedPath(file, component, problems);
            RequireRelative(file[DeclaredSiteSource.RootPrefix.Length..], component, problems);
        }

        foreach (var log in declaration.Logs)
        {
            var prefix = new[] { DeclaredSiteSource.RootPrefix, DeclaredLogSource.DataPrefix }
                .FirstOrDefault(known => log.File.StartsWith(known, StringComparison.Ordinal));

            if (prefix is null)
            {
                problems.Add(Problem.Error(ProblemCodes.DeclarationLogInvalid, component, log.File));
                continue;
            }

            RequireContainedPath(log.File, component, problems);
            RequireRelative(log.File[prefix.Length..], component, problems);
        }

        // On this computer's own address, so a path and nothing that could name another one.
        if (declaration.Page is { } page && (!page.StartsWith('/') || page.StartsWith("//", StringComparison.Ordinal)))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationToolInvalid, component, page));
        }

        return problems.Count == 0
            ? OperationResult.Success()
            : OperationResult.Failure([.. problems]);
    }

    /// <summary>
    /// A default may only suggest a value the caller is the one to decide.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Two ways a key is wrong and one consequence. A name outside `17` §3.5 rule 3's set
    /// is a suggestion for a substitution the interpreter never makes, so nothing would
    /// read it and the author would go on believing it was in effect. A name the
    /// <em>operation</em> supplies — the versioned root, the version, the hosted data
    /// directory — is worse: it is shipped content offering to overrule the operation about
    /// what it is doing, and the value it would win against is the version actually being
    /// installed.
    /// </para>
    /// <para>
    /// Refused at load rather than dropped at use, like every other rule here. A dropped
    /// default is invisible, and the author looks everywhere except at the file that states
    /// it.
    /// </para>
    /// </remarks>
    private static void ValidateDefaults(
        PackageDeclaration declaration,
        string component,
        List<Problem> problems)
    {
        foreach (var name in declaration.Defaults.Keys.Concat(declaration.Secrets))
        {
            var known = KnownPlaceholders.Contains($"{{{name}}}", StringComparer.Ordinal);
            var supplied = DeclaredValueSource.OperationSupplied.Contains(name, StringComparer.Ordinal);

            if (!known || supplied)
            {
                problems.Add(Problem.Error(ProblemCodes.DeclarationDefaultNotConfigurable, component, name));
            }
        }

        // One value cannot be both the same for everybody and another for each.
        foreach (var name in declaration.Secrets.Where(declaration.Defaults.ContainsKey))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationDefaultNotConfigurable, component, name));
        }
    }

    /// <summary>
    /// Checks what is said about each value: that it is a value somebody decides, that the kind is one there is,
    /// and that only a port has a place, because what is shown there is its address on this computer.
    /// </summary>
    private static void ValidateValues(PackageDeclaration declaration, string component, List<Problem> problems)
    {
        foreach (var (name, value) in declaration.Values)
        {
            var kind = ValueDeclaration.Describe(declaration, name).Kind;

            if (!KnownPlaceholders.Contains($"{{{name}}}", StringComparer.Ordinal) ||
                DeclaredValueSource.OperationSupplied.Contains(name, StringComparer.Ordinal) ||
                (value.Kind is { } word && !ValueDeclaration.Kinds.ContainsKey(word)) ||
                (value.Place is { } place && (kind != DeclaredValueKind.Port || place.Length == 0 || !place.All(char.IsAsciiLetter))) ||

                // The switches write into the value `modules` names, and no other has any.
                (kind == DeclaredValueKind.Modules) != (declaration.Modules?.Value == name))
            {
                problems.Add(Problem.Error(ProblemCodes.DeclarationValueInvalid, component, name));
            }
        }
    }

    /// <summary>
    /// Both files are this application's to write and read, so they stay inside the installation.
    /// </summary>
    private static void ValidateSites(SitesDeclaration? sites, string component, List<Problem> problems)
    {
        if (sites is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(sites.Template))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationSitesInvalid, component, "template"));
        }

        if (sites.FolderTemplate is null != sites.FoldersFile is null)
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationSitesInvalid, component, "folderTemplate"));
        }

        // Refusing strangers without HTTPS and answering them with it would look finished and not be.
        if (sites.SecureTemplate is not null && sites.UnknownTemplate is null != sites.SecureUnknownTemplate is null)
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationSitesInvalid, component, "unknownTemplate"));
        }

        foreach (var path in new[] { sites.File, sites.IncludedBy, sites.FoldersFile }.OfType<string>())
        {
            if (!path.StartsWith(DeclaredSiteSource.RootPrefix, StringComparison.Ordinal))
            {
                problems.Add(Problem.Error(ProblemCodes.DeclarationSitesInvalid, component, path));
            }
            else
            {
                RequireContainedPath(path, component, problems);
                RequireRelative(path[DeclaredSiteSource.RootPrefix.Length..], component, problems);
            }
        }

        foreach (var folder in sites.PublicFolders)
        {
            RequireContainedPath(folder, component, problems);
            RequireRelative(folder, component, problems);
        }
    }

    /// <summary>Its address is one plain label, and what it reads stays inside the installation.</summary>
    private static void ValidateTool(ToolDeclaration? tool, string component, List<Problem> problems)
    {
        if (tool is null)
        {
            return;
        }

        if (tool.Host.Length == 0 || !tool.Host.All(character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character)))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationToolInvalid, component, tool.Host));
        }

        if (tool.Connections.Count == 0 || tool.Connections.Any(connection => connection.User.Length == 0))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationToolInvalid, component, "connections"));
        }

        if (tool.Connections.Any(connection => connection.OpenDatabase?.Contains(DeclaredDatabaseServer.DatabasePlaceholder, StringComparison.Ordinal) == false))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationToolInvalid, component, "openDatabase"));
        }

        if (!tool.ConnectionsFile.StartsWith(DeclaredSiteSource.RootPrefix, StringComparison.Ordinal))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationToolInvalid, component, tool.ConnectionsFile));
            return;
        }

        RequireContainedPath(tool.ConnectionsFile, component, problems);
        RequireRelative(tool.ConnectionsFile[DeclaredSiteSource.RootPrefix.Length..], component, problems);
    }

    /// <summary>
    /// Every program is one of the installation's own, and one that works on a single database says
    /// where the name goes: without it, it would work on all of them.
    /// </summary>
    private static void ValidateDatabases(DatabasesDeclaration? databases, string component, List<Problem> problems)
    {
        if (databases is null)
        {
            return;
        }

        void Refuse(string detail) =>
            problems.Add(Problem.Error(ProblemCodes.DeclarationDatabasesInvalid, component, detail));

        // One that asks for nobody after an installation says how somebody signs in all the same.
        if (databases.User.Length == 0 && databases.Connect is null)
        {
            Refuse("user");
        }

        // Without the setting the password would be left out, and without the places every server would be this one.
        if (databases.Connect is { } connect &&
            (connect.Password.Length == 0 || connect.Port is < 1 or > 65535 ||
                databases.OfOne.Append(databases.List).Any(program => !NamesPlace(program, DeclaredDatabaseSource.HostPlaceholder) ||
                    !NamesPlace(program with { Arguments = databases.Connect.Changed(program.Arguments) }, DeclaredDatabaseSource.UserPlaceholder) || !NamesPlace(program, DeclaredDatabaseSource.PortPlaceholder))))
        {
            Refuse("connect");
        }

        static bool NamesPlace(DatabaseProgram program, string place) => program.Arguments.Any(argument => argument.Contains(place, StringComparison.Ordinal));

        foreach (var program in databases.OfOne.Concat(new[] { databases.List, databases.Ready }.OfType<DatabaseProgram>()))
        {
            if (program.Executable.Length == 0)
            {
                Refuse("executable");
                continue;
            }

            if (program.Executable.StartsWith(DeclaredDatabaseServer.ProgramsPlaceholder, StringComparison.Ordinal) && databases.Programs is null)
            {
                Refuse("programs");
            }

            if (!program.Executable.StartsWith(DeclaredDatabaseServer.OwnMark))
            {
                RequireContainedPath(program.Executable.Replace(DeclaredDatabaseServer.ProgramsPlaceholder, string.Empty, StringComparison.Ordinal), component, problems);
                RequireRelative(program.Executable, component, problems);
            }
        }

        if (databases.OfOne.Any(program => !program.Arguments.Any(argument =>
            argument.Contains(DeclaredDatabaseServer.DatabasePlaceholder, StringComparison.Ordinal))))
        {
            Refuse(DeclaredDatabaseServer.DatabasePlaceholder);
        }

        // One without the other would keep what nobody uses, or wait for what nobody writes.
        if (databases.Describe is null != (databases.CreateAs.Count == 0) ||
            databases.CreateAs.Any(way => !OptionsIn(way).Any() || OptionsIn(way).Any(name => !Writes(databases.Describe, name))))
        {
            Refuse("createAs");
        }

        if (databases.Import is { } import)
        {
            // A word nobody knows would let a file be read in another way than whoever wrote it meant.
            foreach (var word in import.Syntax.Where(word => DatabaseImportDeclaration.SyntaxOf(word) is null))
            {
                Refuse(word);
            }

            foreach (var pattern in import.Starts.Where(pattern => !IsReadable(pattern, isStart: true))
                .Concat(import.Refuse.Where(pattern => !IsReadable(pattern, isStart: false))))
            {
                Refuse(pattern);
            }

            // One that does not say what to cut would cut nothing, and one line too many would be read as the file.
            foreach (var pattern in import.Cut.Where(pattern => !pattern.Contains($"(?<{DeclaredDatabaseImport.CutGroup}>", StringComparison.Ordinal))
                .Concat(import.Before.Concat(import.After).Where(line => line.AsSpan().IndexOfAny('\r', '\n') >= 0)))
            {
                Refuse(pattern);
            }

            // One that does not say which database is named would refuse every file, or none.
            foreach (var pattern in import.Naming.Where(pattern => !pattern.Contains($"(?<{DeclaredDatabaseImport.DatabaseGroup}>", StringComparison.Ordinal)))
            {
                Refuse(pattern);
            }

            if (import.OtherFormats.Any(string.IsNullOrEmpty))
            {
                Refuse("otherFormats");
            }
        }

        // Most are tried on the start of a statement, and nowhere else in it.
        static bool IsReadable(string pattern, bool isStart)
        {
            try
            {
                // Without the option that makes it fast to use and slow to make: the whole catalog is read at every start.
                return (!isStart || pattern.StartsWith('^')) && !NeedsToLookAround().IsMatch(pattern) &&
                    new Regex(pattern, DeclaredDatabaseImport.PatternOptions & ~RegexOptions.NonBacktracking) is not null;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        static IEnumerable<string> OptionsIn(DatabaseProgram way) => way.Arguments
            .Select(argument => argument
                .Replace(DeclaredDatabaseSource.PortPlaceholder, string.Empty, StringComparison.Ordinal)
                .Replace(DeclaredDatabaseSource.HostPlaceholder, string.Empty, StringComparison.Ordinal)
                .Replace(DeclaredDatabaseSource.UserPlaceholder, string.Empty, StringComparison.Ordinal))
            .SelectMany(DatabaseOptions.NamesIn);

        static bool Writes(DatabaseProgram? describe, string name) =>
            describe?.Arguments.Any(argument => argument.Contains($"{name}=", StringComparison.Ordinal)) == true;
    }

    /// <summary>
    /// A feed that could offer a version nobody can verify, or fetch one from an address the
    /// declaration did not fix, is refused with the declaration that holds it.
    /// </summary>
    private static void ValidateModules(PackageDeclaration declaration, string component, List<Problem> problems)
    {
        // One module is one file, placed by the only step there is.
        if (declaration.PartOf is not null &&
            (declaration.Operations.Count != 1 ||
             declaration.Operations.GetValueOrDefault(OperationName.Install) is not [PlaceArtifactStep]))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationModulesInvalid, component, "partOf"));
        }

        if (declaration.Modules is not { } modules)
        {
            return;
        }

        RequireRelative(modules.Folder, component, problems);
        RequireContainedPath(modules.Folder, component, problems);

        void Refuse(string detail) =>
            problems.Add(Problem.Error(ProblemCodes.DeclarationModulesInvalid, component, detail));

        // Written into a settings file, so words and nothing that could start another line.
        foreach (var word in modules.Core.Concat(modules.Hidden).Append(modules.Setting)
            .Concat(modules.Core.Count > 0 ? [modules.CoreSetting] : []))
        {
            if (!ModuleList.IsName(word))
            {
                Refuse(word);
            }
        }

        if (modules.Suffix.Length == 0)
        {
            Refuse("suffix");
        }

        if (!KnownPlaceholders.Contains($"{{{modules.Value}}}", StringComparer.Ordinal))
        {
            Refuse(modules.Value);
        }

        if (!declaration.Operations.Values.SelectMany(steps => steps).OfType<RenderTemplateStep>()
            .Any(step => step.Values.GetValueOrDefault(modules.Lines) == $"{{{modules.Value}}}"))
        {
            Refuse(modules.Lines);
        }
    }

    private static void ValidateUpdates(UpdateFeed? feed, string component, List<Problem> problems)
    {
        if (feed is null)
        {
            return;
        }

        void Refuse(string detail) =>
            problems.Add(Problem.Error(ProblemCodes.DeclarationUpdatesInvalid, component, detail));

        if (feed.Lists.Count == 0)
        {
            Refuse("lists");
        }

        if (feed.Line < 1)
        {
            Refuse("line");
        }

        string?[] addresses =
            [.. feed.Lists, feed.Source, .. feed.Alternatives, .. feed.Parts.SelectMany(part => new[] { part.Source, part.Reference }), feed.ChecksumLocation, feed.SignatureLocation];

        foreach (var address in addresses.OfType<string>())
        {
            // The server is written out: no part of it may come from what a provider serves.
            if (!Uri.TryCreate(address, UriKind.Absolute, out var parsed) ||
                parsed.Scheme != Uri.UriSchemeHttps ||
                parsed.Authority.AsSpan().IndexOfAny('{', '}') >= 0)
            {
                Refuse(address);
            }
        }

        if (feed.VersionTemplate is null
            ? !Names(feed.Pattern, "version")
            : UpdateFeedReader.PartsOf(feed.VersionTemplate) is not { Count: > 0 } parts || !parts.All(part => Names(feed.Pattern, part)))
        {
            Refuse("pattern");
        }

        if (feed.ChecksumPattern is { } checksum && !NamesADigest(checksum))
        {
            Refuse("checksum");
        }

        // Each part has a digest of its own, read the same way as that of the whole.
        if (feed.Parts.Count > 0 && (feed.ChecksumPattern is null || feed.Parts.Any(part => !IsPartName(part.Name))))
        {
            Refuse("parts");
        }

        if (feed.SignatureLocation is not null &&
            (string.IsNullOrWhiteSpace(feed.SignatureKey) || string.IsNullOrWhiteSpace(feed.SignatureFingerprint)))
        {
            Refuse("signature");
        }

        if (feed.ChecksumLocation is null && feed.SignatureLocation is null && !NamesADigest(feed.Pattern))
        {
            Refuse("verification");
        }
    }

    /// <summary>It becomes part of a reference and of a folder in the cache.</summary>
    private static bool IsPartName(string name) =>
        name.Length > 0 && name.All(letter => char.IsAsciiLetterLower(letter) || char.IsAsciiDigit(letter) || letter == '-');

    private static bool NamesADigest(string pattern) => UpdateFeedReader.HashParts.Any(part => Names(pattern, part));

    private static bool Names(string pattern, string part)
    {
        try
        {
            return new Regex(pattern).GetGroupNames().Contains(part, StringComparer.Ordinal);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static void ValidateVersion(DeclaredVersion version, string component, List<Problem> problems)
    {
        if (string.IsNullOrWhiteSpace(version.Version))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationVersionMissing, component));
        }

        if (string.IsNullOrWhiteSpace(version.Source))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationSourceMissing, component, version.Version));
        }

        ValidateAlternatives(version, component, problems);

        if (version.Parts.Any(part => !IsPartName(part.Name) || string.IsNullOrWhiteSpace(part.Source)))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationSourceMissing, component, version.Version));
        }

        if (string.IsNullOrWhiteSpace(version.Reference) || version.Parts.Any(part => string.IsNullOrWhiteSpace(part.Reference)))
        {
            // No reference means no integrity check, and an artifact that is retrieved
            // but never verified is the remote-code-execution path C45 exists to close.
            problems.Add(Problem.Error(ProblemCodes.DeclarationIntegrityReferenceMissing, component, version.Version));
        }
    }

    /// <summary>An alternative is an absolute HTTPS address that is not already listed.</summary>
    private static void ValidateAlternatives(DeclaredVersion version, string component, List<Problem> problems)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal) { version.Source };

        foreach (var alternative in version.Alternatives)
        {
            var usable = Uri.TryCreate(alternative, UriKind.Absolute, out var uri) &&
                         uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);

            if (!usable || !seen.Add(alternative))
            {
                problems.Add(Problem.Error(
                    ProblemCodes.DeclarationAlternativeInvalid,
                    component,
                    $"{version.Version}: '{alternative}'"));
            }
        }
    }

    private static void ValidateStep(DeclaredStep step, string component, List<Problem> problems)
    {
        switch (step)
        {
            case EnsureDirectoryStep directory:
                RequireContainedPath(directory.Path, component, problems);
                break;

            case RenderTemplateStep template:
                RequireContainedPath(template.Target, component, problems);
                RequireRelative(template.Template, component, problems);
                RequireKnownPlaceholders(template.Values.Values, component, problems);
                break;

            case InvokeStep invoke:
                RequireContainedExecutable(invoke.Executable, component, problems);
                RequireKnownPlaceholders(invoke.Arguments, component, problems);
                RequirePositiveTimeout(invoke.Timeout, component, problems);

                if (invoke.Unless is { } unless)
                {
                    RequireKnownPlaceholders([unless], component, problems);
                }

                break;

            case DefineServiceStep service:
                RequireContainedExecutable(service.Executable, component, problems);
                RequireKnownPlaceholders(service.Arguments, component, problems);

                // The environment values a service is started with (CR-42) are held to the
                // same closed substitution set as its arguments. A stray {placeholder} in one
                // would otherwise reach the child's environment as literal braces — a
                // first-start failure pointing nowhere near the declaration that caused it,
                // which is exactly what the placeholder rule exists to prevent everywhere else.
                RequireKnownPlaceholders(service.Environment.Values, component, problems);

                if (service.WorkingDirectory.Length > 0)
                {
                    RequireContainedPath(service.WorkingDirectory, component, problems);
                    RequireKnownPlaceholders([service.WorkingDirectory], component, problems);

                    if (!service.WorkingDirectory.StartsWith("{root}", StringComparison.Ordinal) &&
                        !service.WorkingDirectory.StartsWith("{dataDir}", StringComparison.Ordinal))
                    {
                        problems.Add(Problem.Error(ProblemCodes.DeclarationPathEscapesRoot, component, service.WorkingDirectory));
                    }
                }

                RequirePositiveTimeout(service.Readiness.Timeout, component, problems);

                if (service.Readiness.Kind == ReadinessKind.Port &&
                    string.IsNullOrWhiteSpace(service.Readiness.Port))
                {
                    problems.Add(Problem.Error(ProblemCodes.DeclarationReadinessPortMissing, component));
                }

                break;

            case RunInstallerStep installer:
                RequireKnownPlaceholders(installer.Arguments, component, problems);

                if (!installer.TargetArgument.Contains("{root}", StringComparison.Ordinal))
                {
                    // An installer not directed at the versioned root installs wherever it
                    // pleases — which breaks version isolation and puts the result outside
                    // the boundary CR-13 confines this application to.
                    problems.Add(Problem.Error(ProblemCodes.DeclarationInstallerTargetMissing, component));
                }

                break;

            case PlaceArtifactStep place:
                // Relative and contained, checked on the text exactly as an executable is.
                // The artifact is a file this application downloaded, and a target that
                // could be rooted or climb out with ".." would let a declaration drop a
                // verified-but-arbitrary file anywhere the user can write — which is the
                // one thing a step that copies rather than executes could still be used
                // for. `{root}` is not accepted here either: the target is resolved
                // against the versioned root by the resolver, so a declaration that also
                // named it would be naming the root twice.
                RequireRelative(place.Target, component, problems);
                RequireContainedPath(place.Target, component, problems);

                if (place.Entry is { } entry)
                {
                    RequireRelative(entry, component, problems);
                }

                break;

            case ExtractArchiveStep archive:
                if (archive.Strip < 0)
                {
                    problems.Add(Problem.Error(ProblemCodes.DeclarationStripNegative, component));
                }

                foreach (var folder in archive.Skip)
                {
                    RequireContainedPath(folder, component, problems);
                    RequireRelative(folder, component, problems);
                }

                break;
        }
    }

    private static void ValidateDiscovery(DiscoveryDeclaration discovery, string component, List<Problem> problems)
    {
        foreach (var location in discovery.WellKnown)
        {
            RequireContainedPath(location.Relative, component, problems);
        }

        foreach (var entry in discovery.Registry)
        {
            RequireContainedPath(entry.Relative, component, problems);
        }

        if (discovery.VersionProbe is { } probe)
        {
            RequireContainedExecutable(probe.Executable, component, problems);
            RequirePositiveTimeout(probe.Timeout, component, problems);

            if (string.IsNullOrWhiteSpace(probe.Pattern))
            {
                problems.Add(Problem.Error(ProblemCodes.DeclarationProbePatternMissing, component));
            }
        }
    }

    /// <summary>
    /// An executable must live inside the package's own installed root.
    /// </summary>
    /// <remarks>
    /// This is the rule that keeps a declaration from becoming an arbitrary launcher. A
    /// declaration that could name any executable on the machine would be exactly the
    /// execution engine C47 forbids, wearing a JSON syntax.
    /// </remarks>
    private static void RequireContainedExecutable(string path, string component, List<Problem> problems)
    {
        RequireRelative(path, component, problems);
        RequireContainedPath(path, component, problems);
    }

    private static void RequireRelative(string path, string component, List<Problem> problems)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationPathMissing, component));
            return;
        }

        // Rooted in any form: a drive, a UNC share, or a leading separator. Path.Combine
        // silently discards its first argument when the second is rooted, so an absolute
        // path here would escape the root without tripping any later containment check.
        var rooted = path.Length > 1 && path[1] == ':'
            || path.StartsWith('/')
            || path.StartsWith('\\');

        if (rooted)
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationPathNotRelative, component, path));
        }
    }

    private static void RequireContainedPath(string path, string component, List<Problem> problems)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationPathMissing, component));
            return;
        }

        // Rejected on the text, before any resolution. The runtime containment check
        // still runs at the point of use (C37), but a declaration that needs it has
        // already told us something is wrong with it.
        var segments = path.Split('/', '\\');

        if (segments.Any(segment => segment == ".."))
        {
            problems.Add(Problem.Error(ProblemCodes.DeclarationPathEscapesRoot, component, path));
        }
    }

    /// <summary>
    /// A declaration may only use the substitutions the interpreter resolves.
    /// </summary>
    /// <remarks>
    /// An unknown placeholder is rejected rather than passed through literally. Passing
    /// it through would write <c>{dataDirectory}</c> into a configuration file and produce
    /// a tool that fails at first start with a message pointing nowhere near the
    /// declaration that caused it. A declaration that could introduce its own names would
    /// also be a language, and this format is deliberately not one.
    /// </remarks>
    private static void RequireKnownPlaceholders(
        IEnumerable<string> values,
        string component,
        List<Problem> problems)
    {
        foreach (var value in values)
        {
            if (value is null)
            {
                continue;
            }

            var index = 0;

            while ((index = value.IndexOf('{', index)) >= 0)
            {
                var close = value.IndexOf('}', index);

                if (close < 0)
                {
                    break;
                }

                var placeholder = value[index..(close + 1)];

                if (!KnownPlaceholders.Contains(placeholder, StringComparer.Ordinal))
                {
                    problems.Add(Problem.Error(ProblemCodes.DeclarationUnknownPlaceholder, component, placeholder));
                }

                index = close + 1;
            }
        }
    }

    private static void RequirePositiveTimeout(TimeSpan timeout, string component, List<Problem> problems)
    {
        if (timeout <= TimeSpan.Zero)
        {
            // A non-positive timeout is an operation with no bound, and §15.3 rule 4
            // requires every stage to be bounded.
            problems.Add(Problem.Error(ProblemCodes.DeclarationTimeoutNotPositive, component));
        }
    }

    /// <summary>What <see cref="RegexOptions.NonBacktracking"/> cannot do: look ahead or back, refer back, and group for good.</summary>
    [GeneratedRegex(@"^(?:[^\\]|\\.)*?(?:\(\?(?:[=!>(]|<[=!])|\\[1-9Gk])", RegexOptions.Singleline)]
    private static partial Regex NeedsToLookAround();
}
