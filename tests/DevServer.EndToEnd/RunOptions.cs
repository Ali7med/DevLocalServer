namespace DevServer.EndToEnd;

/// <summary>What the command line asked for.</summary>
internal sealed record RunOptions(string Root, string? Cache, bool Keep, bool Sites, string? NewProjects, bool Databases, string? Import, bool Fixes, bool Blueprint, bool Data, bool Dumps, bool Share, bool Mcp, bool Update, string? Php, bool Apps, string? Rust, bool Storage, bool Making, bool Prepare, bool DatabaseFiles, bool Check, bool Window, bool SqlServer = false, string? Rescue = null, bool SqlServerLaravel = false, string? Connections = null, bool Mongo = false)
{
    public const string Usage =
        """
        Usage: DevServer.EndToEnd [--root <dir>] [--cache <dir>] [--keep] [--sites]

          --root <dir>   Where everything is installed. Must not exist yet, or must be left
                         over from an earlier run of this program. Default: a new folder
                         under %TEMP%.
          --cache <dir>  Keep downloaded archives here and reuse them. Never deleted.
          --keep         Do not delete the root folder at the end.
          --php <line>   Use this PHP, such as 7.4, where the run does not name one itself.
          --sites        Run projects at their own addresses, on two PHP versions and two web
                         servers, instead of the usual run.
          --new <db>     Make a new Laravel and a new WordPress project instead, with their
                         databases in mysql, mariadb or postgresql.
          --rust <db>    Make a new Laravel for Rust project instead, with its database in mysql,
                         mariadb or postgresql, or in a file with "none". Takes many minutes.
          --databases    Back up and restore a database of each server instead.
          --database-files
                         Import files into databases of MySQL and MariaDB, export and delete them
                         instead.
          --sql-server   Use an SQL Server that is on this computer already, instead. It is one of this
                         run's own, made with LocalDB and removed again.
          --sql-server-laravel
                         Make a new Laravel project on such an SQL Server instead.
          --connections <db>
                         Give the accounts of mysql or mariadb a password, and add servers by their
                         address, instead.
          --mongodb      Back up, restore, move and delete databases of MongoDB instead, with and without
                         accounts, and on an encrypted connection.
          --rescue <db>  Damage the files of mysql or mariadb, and bring the databases back, instead.
          --blueprint    Describe a project in a file, and set up a copy of it from nothing instead.
          --data         Let a site use the Redis-compatible server and MongoDB instead.
          --storage      Let a site search and keep files, and make WordPress with wp, instead.
          --dumps        Catch what pages show with dump() instead.
          --share        Open a site to others instead, with a stand-in for Cloudflare's servers.
          --mcp          Ask as an AI tool does instead.
          --update       Update what a running site stands on instead.
          --apps         Run what is not PHP: Node.js in two versions, each project on its own.
          --fixes        Break things and mend them with what is offered instead.
          --making       Look at projects while they are being made, and use them too early, instead.
          --prepare      Prepare projects as a repository holds them, and read their own logs, instead.
          --check        Ask for first pages that fail in the known ways, and mend them, instead.
          --window       Open the real window on a desktop nobody sees, and use it as a person does, instead.
          --import <dir> Bring sites and databases from this XAMPP folder instead. It is copied
                         first and never changed.
        """;

    /// <summary>Reads the arguments, or returns null and says what is wrong with them.</summary>
    public static RunOptions? Parse(string[] args, out string error)
    {
        string? root = null;
        string? cache = null;
        var keep = false;
        var sites = false;
        string? newProjects = null;
        var databases = false;
        string? import = null;
        var fixes = false;
        var blueprint = false;
        var data = false;
        var dumps = false;
        var share = false;
        var mcp = false;
        var update = false;
        string? php = null;
        var apps = false;
        string? rust = null;
        var storage = false;
        var making = false;
        var prepare = false;
        var databaseFiles = false;
        var check = false;
        var window = false;
        var sqlServer = false;
        var sqlServerLaravel = false;
        string? rescue = null;
        string? connections = null;
        var mongo = false;
        error = string.Empty;

        for (var index = 0; index < args.Length; index++)
        {
            switch (args[index])
            {
                case "--keep":
                    keep = true;
                    break;

                case "--sites":
                    sites = true;
                    break;

                case "--root" or "--cache" or "--new" or "--import" or "--php" or "--rust" or "--rescue" or "--connections" when index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal):
                    error = $"{args[index]} needs a value.";
                    return null;

                case "--databases":
                    databases = true;
                    break;

                case "--database-files":
                    databaseFiles = true;
                    break;

                case "--sql-server-laravel":
                    sqlServerLaravel = true;
                    break;

                case "--sql-server":
                    sqlServer = true;
                    break;

                case "--mongodb":
                    mongo = true;
                    break;

                case "--connections":
                    connections = args[++index];
                    break;

                case "--rescue":
                    rescue = args[++index];
                    break;

                case "--blueprint":
                    blueprint = true;
                    break;

                case "--data":
                    data = true;
                    break;

                case "--storage":
                    storage = true;
                    break;

                case "--dumps":
                    dumps = true;
                    break;

                case "--share":
                    share = true;
                    break;

                case "--mcp":
                    mcp = true;
                    break;

                case "--update":
                    update = true;
                    break;

                case "--apps":
                    apps = true;
                    break;

                case "--fixes":
                    fixes = true;
                    break;

                case "--making":
                    making = true;
                    break;

                case "--prepare":
                    prepare = true;
                    break;

                case "--check":
                    check = true;
                    break;

                case "--window":
                    window = true;
                    break;

                case "--import":
                    import = Path.GetFullPath(args[++index]);
                    break;

                case "--php":
                    php = args[++index];
                    break;

                case "--rust":
                    rust = args[++index];
                    break;

                case "--new":
                    newProjects = args[++index];
                    break;

                case "--root":
                    root = Path.GetFullPath(args[++index]);
                    break;

                case "--cache":
                    cache = Path.GetFullPath(args[++index]);
                    break;

                default:
                    error = $"Unknown argument: {args[index]}";
                    return null;
            }
        }

        // The space is deliberate: a path with one is ordinary on Windows and easy to break.
        root ??= Path.Combine(Path.GetTempPath(), $"DevServer e2e {Guid.NewGuid():N}"[..22]);

        if (cache is not null && IsInside(cache, root))
        {
            error = "--cache must be outside --root, which is deleted at the end.";
            return null;
        }

        return new RunOptions(root, cache, keep, sites, newProjects, databases, import, fixes, blueprint, data, dumps, share, mcp, update, php, apps, rust, storage, making, prepare, databaseFiles, check, window, sqlServer, rescue, sqlServerLaravel, connections, mongo);
    }

    private static bool IsInside(string path, string folder)
    {
        var relative = Path.GetRelativePath(folder, path);

        return !Path.IsPathRooted(relative) &&
            relative != ".." &&
            !relative.StartsWith(@"..\", StringComparison.Ordinal);
    }
}
