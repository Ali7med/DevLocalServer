using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;

namespace DevServer.Packages.Declarations;

/// <summary>
/// Turns declaration text into a validated <see cref="PackageDeclaration"/>.
/// </summary>
/// <remarks>
/// <para>
/// Takes <em>content</em>, never a path. This layer performs no IO
/// (14-SOLUTION_ARCHITECTURE.md §5.6): reading the file is Infrastructure's job, and
/// interpreting what it says is this one's. The split is also what lets the whole
/// format be tested without a file system.
/// </para>
/// <para>
/// Parsing is written by hand against <see cref="JsonDocument"/> rather than bound by
/// the serializer. The reason is the step list: it is polymorphic on a discriminator,
/// and a declaration is external input that decides which executables run. Reading it
/// explicitly means an unknown kind is a reported problem rather than a silently
/// defaulted object.
/// </para>
/// </remarks>
public static class DeclarationParser
{
    private static readonly JsonDocumentOptions Options = new()
    {
        CommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>
    /// Parses and validates one declaration.
    /// </summary>
    /// <param name="content">The declaration document.</param>
    /// <param name="origin">Where it came from, for the problem report only.</param>
    public static OperationResult<PackageDeclaration> Parse(string content, string origin)
    {
        if (string.IsNullOrWhiteSpace(content))
        {
            return OperationResult<PackageDeclaration>.Failure(
                Problem.Error(ProblemCodes.DeclarationEmpty, origin));
        }

        JsonDocument document;

        try
        {
            document = JsonDocument.Parse(content, Options);
        }
        catch (JsonException ex)
        {
            // Malformed input is an expected outcome for a file a human edits, not a
            // defect. It travels as a result (§17.2, class 1).
            return OperationResult<PackageDeclaration>.Failure(
                Problem.Error(ProblemCodes.DeclarationMalformed, origin, ex.Message));
        }

        using (document)
        {
            return Read(document.RootElement, origin);
        }
    }

    private static OperationResult<PackageDeclaration> Read(JsonElement root, string origin)
    {
        if (!PackageId.TryCreate(GetString(root, "id"), out var id))
        {
            return OperationResult<PackageDeclaration>.Failure(
                Problem.Error(ProblemCodes.DeclarationIdInvalid, origin));
        }

        if (!Enum.TryParse<PackageType>(GetString(root, "type"), ignoreCase: false, out var type))
        {
            // Case-sensitive and unmapped: the set is the one 03-PACKAGE_SYSTEM.md
            // defines, and a near-miss should be corrected rather than guessed at.
            return OperationResult<PackageDeclaration>.Failure(
                Problem.Error(ProblemCodes.DeclarationTypeInvalid, id.Value.Value, GetString(root, "type")));
        }

        // Absent is Managed; present must name one of the two exactly. A misspelling is
        // rejected rather than defaulted, because defaulting it would silently give a tool
        // the developer meant to put on their PATH the treatment of a server component, and
        // the declaration would look correct while doing the other thing.
        var declaredPlacement = GetString(root, "placement");
        var placement = PackagePlacement.Managed;

        if (declaredPlacement is not null &&
            !Enum.TryParse(declaredPlacement, ignoreCase: false, out placement))
        {
            return OperationResult<PackageDeclaration>.Failure(
                Problem.Error(ProblemCodes.DeclarationPlacementInvalid, id.Value.Value, declaredPlacement));
        }

        PackageId? partOf = null;

        if (GetString(root, "partOf") is { } owner && !PackageId.TryCreate(owner, out partOf))
        {
            return OperationResult<PackageDeclaration>.Failure(
                Problem.Error(ProblemCodes.DeclarationDependencyIdInvalid, id.Value.Value, owner));
        }

        var steps = ReadOperations(root, id.Value.Value, out var stepProblems);

        if (stepProblems.Count > 0)
        {
            return OperationResult<PackageDeclaration>.Failure([.. stepProblems]);
        }

        var declaration = new PackageDeclaration
        {
            Id = id.Value,
            Name = GetString(root, "name") ?? string.Empty,
            Type = type,
            Placement = placement,
            OnPath = root.TryGetProperty("onPath", out var onPath) && onPath.ValueKind == JsonValueKind.True,
            VersionFiles = ReadStrings(root, "versionFiles"),
            Secrets = ReadStrings(root, "secrets"),
            Values = ReadValueDeclarations(root),
            OnlyWhereUsed = root.TryGetProperty("onlyWhereUsed", out var onlyWhereUsed) && onlyWhereUsed.ValueKind == JsonValueKind.True,
            DescriptionCode = GetString(root, "descriptionCode"),
            Revision = GetString(root, "revision") ?? string.Empty,
            Versions = ReadVersions(root),
            DependsOn = ReadDependencies(root),
            IncompatibleWith = ReadConflicts(root),
            Discovery = ReadDiscovery(root),
            Operations = steps,
            Defaults = ReadDefaults(root),
            Sites = ReadSites(root),
            Updates = ReadUpdates(root),
            Tool = ReadTool(root),
            Page = GetString(root, "page"),
            Modules = ReadModules(root),
            Databases = ReadDatabases(root),
            Logs = [.. ReadArray(root, "logs", element =>
                Enum.TryParse<LogKind>(GetString(element, "kind"), ignoreCase: true, out var kind)
                    ? new LogDeclaration(kind, GetString(element, "file") ?? string.Empty)
                    : new LogDeclaration(LogKind.Errors, string.Empty)).OfType<LogDeclaration>()],
            Dumps = root.TryGetProperty("dumps", out var dumps) && dumps.ValueKind == JsonValueKind.Object
                ? new DumpsDeclaration(GetString(dumps, "script") ?? string.Empty, GetString(dumps, "watch") ?? string.Empty)
                : null,
            Tunnel = root.TryGetProperty("tunnel", out var tunnel) && tunnel.ValueKind == JsonValueKind.Object
                ? new TunnelDeclaration(
                    GetString(tunnel, "executable") ?? string.Empty,
                    ReadStrings(tunnel, "arguments"),
                    GetString(tunnel, "namePath") ?? string.Empty,
                    GetString(tunnel, "namePattern") ?? string.Empty,
                    GetString(tunnel, "readyPath") ?? string.Empty)
                : null,
            PartOf = partOf,
            IsPersonal = root.TryGetProperty("personal", out var personal) && personal.ValueKind == JsonValueKind.True,
        };

        // An identifier that could not be read was dropped by ReadDependencies. Comparing
        // the counts turns that into a reported error: a typo in a dependency identifier
        // must not silently become a requirement nobody checks.
        var dropped = new List<Problem>();

        if (declaration.DependsOn.Count != CountOf(root, "dependsOn"))
        {
            dropped.Add(Problem.Error(ProblemCodes.DeclarationDependencyIdInvalid, id.Value.Value));
        }

        if (declaration.IncompatibleWith.Count != CountOf(root, "incompatibleWith"))
        {
            dropped.Add(Problem.Error(ProblemCodes.DeclarationConflictIdInvalid, id.Value.Value));
        }

        var validation = DeclarationValidator.Validate(declaration);

        if (declaration.Tool is { } tool &&
            root.GetProperty("tool").TryGetProperty("connections", out var connections) &&
            tool.Connections.Count != CountOf(connections, "to"))
        {
            dropped.Add(Problem.Error(ProblemCodes.DeclarationToolInvalid, id.Value.Value, "to"));
        }

        return validation.IsSuccess && dropped.Count == 0
            ? OperationResult<PackageDeclaration>.Success(declaration)
            : OperationResult<PackageDeclaration>.Failure([.. validation.Problems, .. dropped]);
    }

    private static IReadOnlyList<DeclaredVersion> ReadVersions(JsonElement root)
    {
        if (!root.TryGetProperty("versions", out var versions) ||
            versions.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return [.. versions.EnumerateArray().Select(element => new DeclaredVersion
        {
            Version = GetString(element, "version") ?? string.Empty,
            Source = GetString(element, "source") ?? string.Empty,
            Alternatives = ReadAlternatives(element),
            Reference = GetString(element, "reference") ?? string.Empty,
            Parts = ReadParts(element, "parts"),
            Ended = element.TryGetProperty("ended", out var ended) && ended.ValueKind == JsonValueKind.True,
        })];
    }

    /// <summary>Reads the parts of a version, or of the versions a provider publishes. An empty field is refused later.</summary>
    private static IReadOnlyList<DeclaredPart> ReadParts(JsonElement element, string name) =>
        [.. ReadArray(element, name, part => new DeclaredPart(
            GetString(part, "name") ?? string.Empty, GetString(part, "source") ?? string.Empty, GetString(part, "reference") ?? string.Empty))
            .OfType<DeclaredPart>()];

    /// <summary>Reads the optional alternative addresses of one version.</summary>
    /// <remarks>
    /// Anything that is not a list of strings becomes an empty address, which the validator
    /// refuses. A dropped entry would be a fallback the author believes exists.
    /// </remarks>
    private static IReadOnlyList<string> ReadAlternatives(JsonElement version)
    {
        if (!version.TryGetProperty("alternatives", out var alternatives))
        {
            return [];
        }

        return alternatives.ValueKind == JsonValueKind.Array
            ? [.. alternatives.EnumerateArray().Select(element =>
                element.ValueKind == JsonValueKind.String ? element.GetString()! : string.Empty)]
            : [string.Empty];
    }

    /// <summary>
    /// Reads declared dependencies, dropping any whose identifier is not a valid one.
    /// </summary>
    /// <remarks>
    /// A dropped entry does not pass silently: the validator compares the count it reads
    /// here against the count in the document and reports the difference, so a typo in a
    /// dependency identifier is a validation error rather than a requirement that quietly
    /// stops being checked.
    /// </remarks>
    private static IReadOnlyList<DeclaredDependency> ReadDependencies(JsonElement root) =>
        ReadArray(root, "dependsOn", element =>
            PackageId.TryCreate(GetString(element, "id"), out var id)
                ? new DeclaredDependency
                {
                    PackageId = id.Value,
                    Minimum = GetString(element, "minimum"),
                    Maximum = GetString(element, "maximum"),
                }
                : null)
        .OfType<DeclaredDependency>()
        .ToArray();

    private static IReadOnlyList<DeclaredConflict> ReadConflicts(JsonElement root) =>
        ReadArray(root, "incompatibleWith", element =>
            PackageId.TryCreate(GetString(element, "id"), out var id)
                ? new DeclaredConflict
                {
                    PackageId = id.Value,
                    ReasonCode = GetString(element, "reason") ?? string.Empty,
                }
                : null)
        .OfType<DeclaredConflict>()
        .ToArray();

    private static SitesDeclaration? ReadSites(JsonElement root) =>
        root.TryGetProperty("sites", out var sites)
            ? new SitesDeclaration
            {
                Template = GetString(sites, "template") ?? string.Empty,
                File = GetString(sites, "file") ?? string.Empty,
                IncludedBy = GetString(sites, "includedBy") ?? string.Empty,
                PublicFolders = ReadStrings(sites, "publicFolders"),
                SecureTemplate = GetString(sites, "secureTemplate"),
                SecureServerTemplate = GetString(sites, "secureServerTemplate"),
                AppTemplate = GetString(sites, "appTemplate"),
                SecureAppTemplate = GetString(sites, "secureAppTemplate"),
                UnknownTemplate = GetString(sites, "unknownTemplate"),
                SecureUnknownTemplate = GetString(sites, "secureUnknownTemplate"),
                FolderTemplate = GetString(sites, "folderTemplate"),
                FoldersFile = GetString(sites, "foldersFile"),
            }
            : null;

    private static ToolDeclaration? ReadTool(JsonElement root)
    {
        if (!root.TryGetProperty("tool", out var tool) || tool.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var connections = tool.TryGetProperty("connections", out var declared) ? declared : default;
        var readable = connections.ValueKind == JsonValueKind.Object;

        return new ToolDeclaration
        {
            Host = GetString(tool, "host") ?? string.Empty,
            ConnectionsFile = readable ? GetString(connections, "file") ?? string.Empty : string.Empty,
            Connections = readable
                ? [.. ReadArray(connections, "to", element => PackageId.TryCreate(GetString(element, "id"), out var id)
                    ? new ToolConnection(
                        id.Value, GetString(element, "user") ?? string.Empty, GetString(element, "open") ?? string.Empty, GetString(element, "openDatabase"))
                    : null).OfType<ToolConnection>()]
                : [],
        };
    }

    private static ModulesDeclaration? ReadModules(JsonElement root) =>
        root.TryGetProperty("modules", out var modules) && modules.ValueKind == JsonValueKind.Object
            ? new ModulesDeclaration
            {
                Value = GetString(modules, "value") ?? string.Empty,
                Lines = GetString(modules, "lines") ?? string.Empty,
                Folder = GetString(modules, "folder") ?? string.Empty,
                Prefix = GetString(modules, "prefix") ?? string.Empty,
                Suffix = GetString(modules, "suffix") ?? string.Empty,
                Setting = GetString(modules, "setting") ?? string.Empty,
                Core = ReadStrings(modules, "core"),
                CoreSetting = GetString(modules, "coreSetting") ?? string.Empty,
                Hidden = ReadStrings(modules, "hidden"),
            }
            : null;

    private static DatabasesDeclaration? ReadDatabases(JsonElement root)
    {
        if (!root.TryGetProperty("databases", out var databases) || databases.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        DatabaseProgram Read(string name) =>
            databases.TryGetProperty(name, out var program) ? ReadOne(program) : new DatabaseProgram(string.Empty, []);

        static DatabaseProgram ReadOne(JsonElement program) => program.ValueKind == JsonValueKind.Object
            ? new DatabaseProgram(GetString(program, "executable") ?? string.Empty, ReadStrings(program, "arguments"))
            : new DatabaseProgram(string.Empty, []);

        static IReadOnlyDictionary<string, IReadOnlyList<string>>? ReadLists(JsonElement element, string name) =>
            element.TryGetProperty(name, out var lists) && lists.ValueKind == JsonValueKind.Object
                ? lists.EnumerateObject().ToDictionary(entry => entry.Name, entry => ReadStrings(lists, entry.Name), StringComparer.Ordinal)
                : null;

        return new DatabasesDeclaration
        {
            Programs = PackageId.TryCreate(GetString(databases, "programs"), out var programs) ? programs.Value : null,
            MakesItself = databases.TryGetProperty("makesItself", out var makes) && makes.ValueKind == JsonValueKind.True,
            Format = databases.TryGetProperty("format", out var format) && format.ValueKind == JsonValueKind.Object &&
                GetString(format, "extension") is { Length: > 0 } extension && ReadStrings(format, "begins") is { Count: > 0 } begins
                    ? new DatabaseFormat(extension, begins)
                    : null,
            User = GetString(databases, "user") ?? string.Empty,
            Connect = databases.TryGetProperty("connect", out var connect) && connect.ValueKind == JsonValueKind.Object
                ? new DatabaseConnectDeclaration(
                    connect.TryGetProperty("port", out var usual) && usual.TryGetInt32(out var port) ? port : 0,
                    GetString(connect, "password") ?? string.Empty,
                    ReadLists(connect, "change") ?? new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal))
                {
                    Encrypted = ReadLists(connect, "encrypted"),
                }
                : null,
            Own = ReadStrings(databases, "own"),
            Environment = ReadEnvironment(databases),
            List = Read("list"),
            Create = Read("create"),
            Describe = databases.TryGetProperty("describe", out _) ? Read("describe") : null,
            CreateAs = databases.TryGetProperty("createAs", out var ways)
                ? ways.ValueKind == JsonValueKind.Array ? [.. ways.EnumerateArray().Select(ReadOne)] : [ReadOne(ways)]
                : [],
            Remove = Read("remove"),
            Save = Read("save"),
            Load = Read("load"),
            Content = databases.TryGetProperty("content", out _) ? Read("content") : null,
            Ready = databases.TryGetProperty("ready", out _) ? Read("ready") : null,
            Import = databases.TryGetProperty("import", out var import)
                ? import.ValueKind == JsonValueKind.Object
                    ? new DatabaseImportDeclaration(ReadOne(import), ReadStrings(import, "syntax"))
                    {
                        LeaveOut = ReadStrings(import, "leaveOut"),
                        Accounts = ReadStrings(import, "accounts"),
                        Lines = ReadStrings(import, "lines"),
                        Naming = ReadStrings(import, "naming"),
                        DataAfter = ReadStrings(import, "dataAfter"),
                        Cut = ReadStrings(import, "cut"),
                        Refuse = ReadStrings(import, "refuse"),
                        RefuseStart = ReadStrings(import, "refuseStart"),
                        Before = ReadStrings(import, "before"),
                        After = ReadStrings(import, "after"),
                        OtherFormats = ReadStrings(import, "otherFormats"),
                    }
                    : new DatabaseImportDeclaration(ReadOne(import), [])
                : null,
            Rescue = databases.TryGetProperty("rescue", out var rescue) && rescue.ValueKind == JsonValueKind.Object
                ? new DatabaseRescueDeclaration(
                    ReadStrings(rescue, "signs"),
                    ReadStrings(rescue, "otherReasons"),
                    ReadStrings(rescue, "arguments"),
                    rescue.TryGetProperty("make", out var make) ? ReadOne(make) : new DatabaseProgram(string.Empty, []),
                    ReadStrings(rescue, "own"),
                    rescue.TryGetProperty("tables", out var tables) ? ReadOne(tables) : new DatabaseProgram(string.Empty, []),
                    GetString(rescue, "without") ?? string.Empty,
                    ReadArray(rescue, "attempts", way => new DatabaseRescueWay(
                        ReadStrings(way, "arguments"),
                        ReadStrings(way, "remove"),
                        ReadStrings(way, "take"),
                        way.TryGetProperty("bring", out var bring) ? ReadOne(bring) : null,
                        GetString(way, "tableFile") ?? string.Empty,
                        way.TryGetProperty("losesExtras", out var loses) && loses.ValueKind == JsonValueKind.True)))
                : null,
        };
    }

    private static UpdateFeed? ReadUpdates(JsonElement root)
    {
        if (!root.TryGetProperty("updates", out var updates))
        {
            return null;
        }

        var checksum = updates.TryGetProperty("checksum", out var declared) ? declared : default;
        var signature = updates.TryGetProperty("signature", out declared) ? declared : default;

        return new UpdateFeed
        {
            Lists = ReadStrings(updates, "lists"),
            Pattern = GetString(updates, "pattern") ?? string.Empty,
            VersionTemplate = GetString(updates, "version"),
            Line = updates.TryGetProperty("line", out var line) && line.TryGetInt32(out var numbers) ? numbers : 0,
            StaysInLine = updates.TryGetProperty("staysInLine", out var stays) && stays.ValueKind == JsonValueKind.True,
            Source = GetString(updates, "source") ?? string.Empty,
            Alternatives = ReadStrings(updates, "alternatives"),
            Parts = ReadParts(updates, "parts"),
            ChecksumLocation = checksum.ValueKind == JsonValueKind.Object ? GetString(checksum, "location") ?? string.Empty : null,
            ChecksumPattern = checksum.ValueKind == JsonValueKind.Object ? GetString(checksum, "pattern") ?? string.Empty : null,
            SignatureLocation = signature.ValueKind == JsonValueKind.Object ? GetString(signature, "location") ?? string.Empty : null,
            SignatureKey = signature.ValueKind == JsonValueKind.Object ? GetString(signature, "key") ?? string.Empty : null,
            SignatureFingerprint = signature.ValueKind == JsonValueKind.Object ? GetString(signature, "fingerprint") ?? string.Empty : null,
        };
    }

    /// <summary>How many entries an array property declares, valid or not.</summary>
    private static int CountOf(JsonElement root, string name) =>
        root.TryGetProperty(name, out var array) && array.ValueKind == JsonValueKind.Array
            ? array.GetArrayLength()
            : 0;

    private static DiscoveryDeclaration ReadDiscovery(JsonElement root)
    {
        if (!root.TryGetProperty("discovery", out var discovery) ||
            discovery.ValueKind != JsonValueKind.Object)
        {
            return new DiscoveryDeclaration();
        }

        return new DiscoveryDeclaration
        {
            WellKnown = ReadArray(discovery, "wellKnown", element => new WellKnownLocation
            {
                Folder = GetString(element, "folder") ?? string.Empty,
                Relative = GetString(element, "relative") ?? string.Empty,
            }),
            SearchPath = ReadStrings(discovery, "path"),
            Registry = ReadArray(discovery, "registry", element => new CurrentUserRegistryLocation
            {
                Key = GetString(element, "key") ?? string.Empty,
                Value = GetString(element, "value") ?? string.Empty,
                Relative = GetString(element, "relative") ?? string.Empty,
            }),
            VersionProbe = discovery.TryGetProperty("versionProbe", out var probe) &&
                           probe.ValueKind == JsonValueKind.Object
                ? new VersionProbeDeclaration
                {
                    Executable = GetString(probe, "executable") ?? string.Empty,
                    Argument = GetString(probe, "argument") ?? string.Empty,
                    Pattern = GetString(probe, "pattern") ?? string.Empty,
                }
                : null,
        };
    }

    private static IReadOnlyDictionary<string, IReadOnlyList<DeclaredStep>> ReadOperations(
        JsonElement root,
        string component,
        out List<Problem> problems)
    {
        problems = [];

        var operations = new Dictionary<string, IReadOnlyList<DeclaredStep>>(StringComparer.Ordinal);

        if (!root.TryGetProperty("operations", out var element) ||
            element.ValueKind != JsonValueKind.Object)
        {
            return operations;
        }

        foreach (var operation in element.EnumerateObject())
        {
            var steps = new List<DeclaredStep>();

            if (operation.Value.ValueKind != JsonValueKind.Array)
            {
                problems.Add(Problem.Error(ProblemCodes.DeclarationOperationNotArray, component, operation.Name));
                continue;
            }

            foreach (var stepElement in operation.Value.EnumerateArray())
            {
                var step = ReadStep(stepElement, component, problems);

                if (step is not null)
                {
                    steps.Add(step);
                }
            }

            operations[operation.Name] = steps;
        }

        return operations;
    }

    private static DeclaredStep? ReadStep(JsonElement element, string component, List<Problem> problems)
    {
        var kind = GetString(element, "kind");

        switch (kind)
        {
            case "extractArchive":
                return new ExtractArchiveStep
                {
                    Strip = GetInt(element, "strip") ?? 0,
                    Skip = ReadStrings(element, "skip"),
                };

            case "placeArtifact":
                return new PlaceArtifactStep
                {
                    Target = GetString(element, "target") ?? string.Empty,
                    Entry = GetString(element, "entry"),
                };

            case "runInstaller":
                return new RunInstallerStep
                {
                    Arguments = ReadStrings(element, "arguments"),
                    TargetArgument = GetString(element, "targetArgument") ?? string.Empty,

                    // Twenty minutes when the declaration is silent, not the five that
                    // suits every other kind. A bound that is too short does not fail
                    // safely here: it kills a vendor installer part-way through writing to
                    // the machine, and what it half-did is in no record this application
                    // holds (`17` §3.5).
                    Timeout = GetTimeSpan(element, "timeout") ?? TimeSpan.FromMinutes(20),
                };

            case "ensureDirectory":
                return new EnsureDirectoryStep { Path = GetString(element, "path") ?? string.Empty };

            case "renderTemplate":
                return new RenderTemplateStep
                {
                    Template = GetString(element, "template") ?? string.Empty,
                    Target = GetString(element, "target") ?? string.Empty,
                    Values = ReadValues(element),
                };

            case "invoke":
                return new InvokeStep
                {
                    Executable = GetString(element, "executable") ?? string.Empty,
                    Arguments = ReadStrings(element, "arguments"),
                    Timeout = GetTimeSpan(element, "timeout") ?? TimeSpan.FromMinutes(5),
                    Unless = GetString(element, "unless"),
                };

            case "defineService":
                return new DefineServiceStep
                {
                    Executable = GetString(element, "executable") ?? string.Empty,
                    Arguments = ReadStrings(element, "arguments"),
                    Environment = ReadEnvironment(element),
                    WorkingDirectory = GetString(element, "workingDirectory") ?? string.Empty,
                    DisplayName = GetString(element, "displayName") ?? string.Empty,
                    StartType = ReadStartType(element, component, problems),
                    Account = ReadAccount(element, component, problems),
                    Readiness = ReadReadiness(element),
                };

            default:
                // The set is closed. An unrecognized kind is the case that would let a
                // declaration reach for behavior the interpreter does not offer, so it is
                // reported rather than skipped quietly.
                problems.Add(Problem.Error(ProblemCodes.DeclarationUnknownStepKind, component, kind));
                return null;
        }
    }

    /// <summary>Reads when Windows should start the service, or reports an unknown word.</summary>
    /// <remarks>
    /// <para>
    /// Reported rather than defaulted, and that asymmetry with <c>readiness.kind</c> above is
    /// deliberate. An unrecognized readiness kind falls back to the weakest observation and
    /// costs a little certainty; an unrecognized start type would silently register a service
    /// under a policy the declaration did not ask for, and the author would find out at the
    /// next boot of a machine that is not theirs.
    /// </para>
    /// <para>
    /// The spellings are the declaration's, lowercase-initial like every other enumerated
    /// value in this format, and they are matched exactly — a format that accepted
    /// <c>Automatic</c> and <c>automatic</c> would have two spellings of one value and a
    /// reviewer with no way to tell which one is the format.
    /// </para>
    /// </remarks>
    private static ServiceStartType ReadStartType(JsonElement element, string component, List<Problem> problems)
    {
        var declared = GetString(element, "startType");

        if (declared is null)
        {
            return ServiceStartType.Manual;
        }

        switch (declared)
        {
            case "manual":
                return ServiceStartType.Manual;

            case "automatic":
                return ServiceStartType.Automatic;

            case "disabled":
                return ServiceStartType.Disabled;

            default:
                problems.Add(Problem.Error(ProblemCodes.DeclarationServiceStartTypeInvalid, component, declared));
                return ServiceStartType.Manual;
        }
    }

    /// <summary>Reads which built-in account the service runs as.</summary>
    /// <remarks>
    /// The three built-in service accounts and nothing else. A named user account is not
    /// expressible because registering under one requires that user's password, and nothing
    /// in this application asks for, holds or passes one.
    /// </remarks>
    private static ServiceAccount ReadAccount(JsonElement element, string component, List<Problem> problems)
    {
        var declared = GetString(element, "account");

        if (declared is null)
        {
            return ServiceAccount.LocalSystem;
        }

        switch (declared)
        {
            case "localSystem":
                return ServiceAccount.LocalSystem;

            case "localService":
                return ServiceAccount.LocalService;

            case "networkService":
                return ServiceAccount.NetworkService;

            default:
                problems.Add(Problem.Error(ProblemCodes.DeclarationServiceAccountInvalid, component, declared));
                return ServiceAccount.LocalSystem;
        }
    }

    private static ReadinessDeclaration ReadReadiness(JsonElement element)
    {
        if (!element.TryGetProperty("readiness", out var readiness) ||
            readiness.ValueKind != JsonValueKind.Object)
        {
            return new ReadinessDeclaration { Kind = ReadinessKind.ProcessAlive };
        }

        var kind = GetString(readiness, "kind") switch
        {
            "port" => ReadinessKind.Port,
            _ => ReadinessKind.ProcessAlive,
        };

        return new ReadinessDeclaration
        {
            Kind = kind,
            Port = GetString(readiness, "port"),
            Timeout = GetTimeSpan(readiness, "timeout") ?? TimeSpan.FromSeconds(30),
        };
    }

    /// <summary>
    /// Reads what the Package suggests for the values a developer decides.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A number is accepted as well as a string, because a port written as <c>3307</c> is
    /// what an author will type and rejecting it would be a format rule with no reason
    /// behind it. Taken as its raw text so it is carried through exactly as written —
    /// parsing it into a number here and rendering it back would put this parser's idea of
    /// how a value looks between the declaration and the file it is substituted into.
    /// </para>
    /// <para>
    /// Anything else — a boolean, an object, an array — is skipped rather than coerced.
    /// None of them is a value a step can substitute, and the consequence of skipping is
    /// the safe one: the value simply has no suggestion, so a caller must supply it and is
    /// refused if it does not (`14` CR-29b).
    /// </para>
    /// </remarks>
    private static IReadOnlyDictionary<string, string> ReadDefaults(JsonElement root)
    {
        var defaults = new Dictionary<string, string>(StringComparer.Ordinal);

        if (!root.TryGetProperty("defaults", out var declared) ||
            declared.ValueKind != JsonValueKind.Object)
        {
            return defaults;
        }

        foreach (var value in declared.EnumerateObject())
        {
            var text = value.Value.ValueKind switch
            {
                JsonValueKind.String => value.Value.GetString(),
                JsonValueKind.Number => value.Value.GetRawText(),
                _ => null,
            };

            if (!string.IsNullOrWhiteSpace(text))
            {
                defaults[value.Name] = text;
            }
        }

        return defaults;
    }

    /// <summary>Reads what is said about each value.</summary>
    /// <remarks>
    /// What cannot be read becomes a kind that does not exist, which the validator refuses: a typing mistake
    /// here must not quietly turn a port into a text.
    /// </remarks>
    private static IReadOnlyDictionary<string, ValueDeclaration> ReadValueDeclarations(JsonElement root)
    {
        var values = new Dictionary<string, ValueDeclaration>(StringComparer.Ordinal);

        if (!root.TryGetProperty("values", out var declared))
        {
            return values;
        }

        if (declared.ValueKind != JsonValueKind.Object)
        {
            values["values"] = new ValueDeclaration(string.Empty, null);
            return values;
        }

        foreach (var value in declared.EnumerateObject())
        {
            values[value.Name] = value.Value.ValueKind == JsonValueKind.Object
                ? new ValueDeclaration(Word(value.Value, "kind"), Word(value.Value, "place"))
                : new ValueDeclaration(string.Empty, null);
        }

        return values;

        static string? Word(JsonElement element, string name) =>
            element.TryGetProperty(name, out _) ? GetString(element, name) ?? string.Empty : null;
    }

    /// <summary>
    /// Reads the environment variables a service is started with (CR-42).
    /// </summary>
    /// <remarks>
    /// Modelled on <see cref="ReadDefaults"/> rather than on <see cref="ReadValues"/>: a
    /// number is accepted as well as a string, because a request-recycle count written as
    /// <c>0</c> is what an author will type, and coercing it to a number here and rendering it
    /// back would put this parser's idea of how a value looks between the declaration and the
    /// process environment it lands in. Anything else — a boolean, an object, an array — is
    /// skipped rather than coerced: none of them is an environment-variable value, and the
    /// safe consequence of skipping is that the variable is simply not set.
    /// </remarks>
    private static IReadOnlyDictionary<string, string> ReadEnvironment(JsonElement element)
    {
        var environment = new Dictionary<string, string>(StringComparer.Ordinal);

        if (!element.TryGetProperty("environment", out var declared) ||
            declared.ValueKind != JsonValueKind.Object)
        {
            return environment;
        }

        foreach (var variable in declared.EnumerateObject())
        {
            var text = variable.Value.ValueKind switch
            {
                JsonValueKind.String => variable.Value.GetString(),
                JsonValueKind.Number => variable.Value.GetRawText(),
                _ => null,
            };

            // A blank name is not an environment variable; dropped here rather than carried
            // to the host, which would reject it. An empty value is legitimate — a variable
            // can be set to the empty string — so only the name is guarded.
            if (!string.IsNullOrWhiteSpace(variable.Name) && text is not null)
            {
                environment[variable.Name] = text;
            }
        }

        return environment;
    }

    private static IReadOnlyDictionary<string, string> ReadValues(JsonElement element)
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);

        if (element.TryGetProperty("values", out var declared) &&
            declared.ValueKind == JsonValueKind.Object)
        {
            foreach (var value in declared.EnumerateObject())
            {
                values[value.Name] = value.Value.GetString() ?? string.Empty;
            }
        }

        return values;
    }

    private static IReadOnlyList<T> ReadArray<T>(
        JsonElement parent,
        string name,
        Func<JsonElement, T> read)
    {
        if (!parent.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return [.. array.EnumerateArray().Select(read)];
    }

    private static IReadOnlyList<string> ReadStrings(JsonElement parent, string name)
    {
        if (!parent.TryGetProperty(name, out var array) || array.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        return [.. array.EnumerateArray()
            .Select(element => element.GetString())
            .Where(value => value is not null)
            .Select(value => value!)];
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static int? GetInt(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : null;

    private static TimeSpan? GetTimeSpan(JsonElement element, string name) =>
        TimeSpan.TryParse(GetString(element, name), out var parsed) ? parsed : null;
}
