using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;

namespace DevServer.App.ViewModels;

/// <summary>One installed database server and what is in it.</summary>
public sealed partial class DatabaseServerItem(DatabaseServer server) : ObservableObject
{
    public DatabaseServer Server { get; } = server;

    public string Title { get; } = server is { IsAdded: true, Connection.Name: var name } ? $"{name} · {server.Name}" : $"{server.Name} {server.Version}";

    /// <summary>Whether the user added it (CR-109).</summary>
    public bool IsAdded { get; } = server.IsAdded;

    /// <summary>Who signs in to it, and where.</summary>
    public string Connection { get; } = server.Declared switch
    {
        { Address: { } address, User.Length: 0 } => Strings.Format(nameof(Strings.Databases_Connection_Windows), ProblemText.LeftToRight(address)),
        { Address: { } address, User: var user } => ProblemText.LeftToRight($"{user}@{address}"),
        var declared => ProblemText.LeftToRight(string.Create(
            CultureInfo.InvariantCulture, $"{declared.User}{(declared.User.Length > 0 ? "@" : string.Empty)}{declared.Host}:{declared.Port}")),
    };

    public string ChangeText => Strings.Format(nameof(Strings.Databases_Connection_Change_Named), Title);

    public string RemoveText => Strings.Format(nameof(Strings.Databases_Connection_Remove_Named), Title);

    /// <summary>What to think of before something is replaced or deleted on a server others may use, or empty.</summary>
    public string Careful => IsAdded
        ? Environment.NewLine + Environment.NewLine + Strings.Format(
            nameof(Strings.Databases_Connection_Careful), Server.Connection!.Name, ProblemText.LeftToRight(Server.Declared.Host))
        : string.Empty;

    /// <summary>What is filled in about how it is signed in to, or null.</summary>
    [ObservableProperty]
    private ConnectionForm? connecting;

    public bool IsRunning { get; } = server.IsRunning;

    public ServiceIndicator Indicator => Server.IsRunning && (CanCreate || !IsAdded) ? ServiceIndicator.Running : ServiceIndicator.Stopped;

    // An added one that answers and does not let this user in is not connected to.
    public string State => (IsAdded, Server.IsRunning && (CanCreate || !IsAdded)) switch
    {
        (true, true) => Strings.Databases_Connection_Answers,
        (true, false) => Strings.Databases_Connection_Silent,
        (false, true) => Strings.Databases_Running,
        _ => Strings.Databases_Stopped,
    };

    public ObservableCollection<DatabaseItem> Databases { get; } = [];

    /// <summary>The databases that are on it now, without those that only have backups left.</summary>
    public IReadOnlyList<string> Names { get; init; } = [];

    /// <summary>Whether its list could be read, so that something can be made on it.</summary>
    public bool CanCreate { get; init; }

    /// <summary>Whether an empty database can be made. Some are only there once something is written into them.</summary>
    public bool CanMake => CanCreate && !Server.Declared.MakesItself;

    /// <summary>What has to be installed before a backup can be made of it, or null (CR-110).</summary>
    public DatabaseKind? Needs { get; init; }

    public string NeedsText => Needs is null ? string.Empty : ConnectionForm.TextOf(Needs);

    public bool CanImport => CanCreate && Server.HasPrograms && (Server.Declared.Import is not null || Server.Declared.Format is not null);

    /// <summary>What is being filled in for it, or null.</summary>
    [ObservableProperty]
    private DatabaseForm? form;

    /// <summary>Why there is nothing under it.</summary>
    [ObservableProperty]
    private string note = string.Empty;

    /// <summary>What went wrong with it, or empty.</summary>
    [ObservableProperty]
    private string failure = string.Empty;

    /// <summary>What can be done about <see cref="Failure"/>, or null.</summary>
    [ObservableProperty]
    private FixItem? fix;

    /// <summary>More about <see cref="Failure"/> when that is that it did not start, or null.</summary>
    [ObservableProperty]
    private ServerFailureItem? explanation;
}

/// <summary>One database and its backups.</summary>
public sealed partial class DatabaseItem : ObservableObject
{
    public DatabaseItem(DatabaseServerItem server, string name, bool exists, IReadOnlyList<DatabaseBackup> backups, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(server);
        ArgumentNullException.ThrowIfNull(backups);

        Server = server;
        Name = name;
        CanBackUp = exists && server.IsRunning && server.Server.HasPrograms;
        MoreText = Strings.Format(nameof(Strings.Databases_More), name);
        Backups = [.. backups.Select(backup => new BackupItem(this, backup))];
        LastBackup = backups.Count > 0
            ? Strings.Format(nameof(Strings.Databases_LastBackup), When(backups[0].TakenAt, now))
            : Strings.Databases_NoBackup;
        Standing = exists || !server.IsRunning ? string.Empty : Strings.Databases_Gone;
        BackupsText = Strings.Format(nameof(Strings.Databases_Backups), backups.Count);
    }

    public DatabaseServerItem Server { get; }

    public string Name { get; }

    public bool CanBackUp { get; }

    /// <summary>What can be done with it apart from a backup.</summary>
    public IReadOnlyList<DatabaseAction> Actions { get; init; } = [];

    public string MoreText { get; }

    public IReadOnlyList<BackupItem> Backups { get; }

    public bool HasBackups => Backups.Count > 0;

    public string LastBackup { get; }

    /// <summary>Said of one that has backups and is not on the server any more.</summary>
    public string Standing { get; }

    public string BackupsText { get; }

    [ObservableProperty]
    private bool isOpen;

    [ObservableProperty]
    private string failure = string.Empty;

    [ObservableProperty]
    private string notice = string.Empty;

    internal static string When(DateTimeOffset taken, DateTimeOffset now) => (now.LocalDateTime.Date - taken.LocalDateTime.Date).Days switch
    {
        0 => Strings.Format(nameof(Strings.Databases_Today), Time(taken)),
        1 => Strings.Format(nameof(Strings.Databases_Yesterday), Time(taken)),
        _ => Day(taken),
    };

    internal static string Day(DateTimeOffset taken) => taken.LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static string Time(DateTimeOffset taken) => taken.LocalDateTime.ToString("HH:mm", CultureInfo.InvariantCulture);
}

/// <summary>One line of a database's menu.</summary>
public sealed record DatabaseAction(string Text, ICommand Command, object Parameter);

/// <summary>A page to open on one database.</summary>
public sealed record DatabaseOpening(DatabaseItem Database, WebTool Tool);

/// <summary>What is asked for a new database, or for a file to import.</summary>
public sealed partial class DatabaseForm : ObservableObject
{
    private readonly DatabaseServer _server;
    private readonly IReadOnlyList<string> _taken;

    /// <param name="file">The file to import, or null for an empty database.</param>
    public DatabaseForm(DatabaseServerItem server, string? file)
    {
        ArgumentNullException.ThrowIfNull(server);

        _server = server.Server;
        _taken = [.. server.Names, .. server.Server.Declared.Own];
        IsImport = file is not null;
        Heading = Strings.Format(IsImport ? nameof(Strings.Databases_Import_Heading) : nameof(Strings.Databases_New_Heading), server.Title);
        Targets = [new DatabaseTarget(null, Strings.Databases_Import_IntoNew), .. server.Names.Select(name => new DatabaseTarget(name, name))];
        target = Targets[0];
        File = file ?? string.Empty;
        name = file is null ? string.Empty : Suggestion(file);
    }

    public DatabaseServer Server => _server;

    public bool IsImport { get; }

    public string Heading { get; }

    /// <summary>A new one, and those that are there.</summary>
    public IReadOnlyList<DatabaseTarget> Targets { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNew))]
    [NotifyPropertyChangedFor(nameof(NameProblem))]
    [NotifyPropertyChangedFor(nameof(IsComplete))]
    private DatabaseTarget target;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameProblem))]
    [NotifyPropertyChangedFor(nameof(IsComplete))]
    private string name;

    [ObservableProperty]
    private string file = string.Empty;

    public bool IsNew => Target.Name is null;

    /// <summary>What is wrong with the name, while it is typed. Nothing is said before anything is there.</summary>
    public string NameProblem =>
        !IsNew || Name.Length == 0 ? string.Empty
        : !DatabaseName.IsNew(Name) ? Strings.Format(nameof(Strings.Databases_Name_Help), DatabaseName.Longest)
        : _taken.Contains(Name, StringComparer.OrdinalIgnoreCase) ? Strings.Databases_Name_Taken
        : string.Empty;

    public bool IsComplete => !IsNew || (Name.Length > 0 && NameProblem.Length == 0);

    /// <summary>The file's own name in what every server accepts, with a number when that is taken.</summary>
    private string Suggestion(string path)
    {
        var bare = Path.GetFileName(path);

        foreach (var ending in new[] { ".gz", ".zip", ".sql", ".bak", ".archive" })
        {
            bare = bare.EndsWith(ending, StringComparison.OrdinalIgnoreCase) ? bare[..^ending.Length] : bare;
        }

        var basis = DatabaseName.From(bare, "database");
        var free = basis;

        for (var number = 2; _taken.Contains(free, StringComparer.OrdinalIgnoreCase); number++)
        {
            free = string.Create(CultureInfo.InvariantCulture, $"{basis}_{number}");
        }

        return free;
    }
}

/// <param name="Name">The database, or null for a new one.</param>
public sealed record DatabaseTarget(string? Name, string Text)
{
    /// <summary>What a screen reader says of it.</summary>
    public override string ToString() => Text;
}

/// <summary>One backup of a database.</summary>
public sealed class BackupItem(DatabaseItem database, DatabaseBackup backup)
{
    public DatabaseItem Database { get; } = database;

    public DatabaseBackup Backup { get; } = backup;

    public string TakenAt { get; } = $"{DatabaseItem.Day(backup.TakenAt)} {DatabaseItem.Time(backup.TakenAt)}";

    public string Size { get; } = SizeText.Of(backup.SizeInBytes);

    public string Reason { get; } = backup.Reason switch
    {
        BackupReason.Scheduled => Strings.Databases_Reason_Scheduled,
        BackupReason.BeforeRestore => Strings.Databases_Reason_BeforeRestore,
        BackupReason.BeforeImport => Strings.Databases_Reason_BeforeImport,
        BackupReason.BeforeDelete => Strings.Databases_Reason_BeforeDelete,
        BackupReason.Rescued => Strings.Databases_Reason_Rescued,
        _ => Strings.Databases_Reason_Asked,
    };
}
