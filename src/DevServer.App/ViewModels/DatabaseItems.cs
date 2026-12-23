using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.App.Services;
using DevServer.Core.Abstractions;

namespace DevServer.App.ViewModels;

/// <summary>One installed database server and what is in it.</summary>
public sealed partial class DatabaseServerItem(DatabaseServer server) : ObservableObject
{
    public DatabaseServer Server { get; } = server;

    public string Title { get; } = $"{server.Name} {server.Version}";

    public bool IsRunning { get; } = server.IsRunning;

    public ServiceIndicator Indicator { get; } = server.IsRunning ? ServiceIndicator.Running : ServiceIndicator.Stopped;

    public string State { get; } = server.IsRunning ? Strings.Databases_Running : Strings.Databases_Stopped;

    public ObservableCollection<DatabaseItem> Databases { get; } = [];

    /// <summary>Why there is nothing under it.</summary>
    [ObservableProperty]
    private string note = string.Empty;

    /// <summary>What went wrong with it, or empty.</summary>
    [ObservableProperty]
    private string failure = string.Empty;

    /// <summary>What can be done about <see cref="Failure"/>, or null.</summary>
    [ObservableProperty]
    private FixItem? fix;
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
        CanBackUp = exists && server.IsRunning;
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

    private static string When(DateTimeOffset taken, DateTimeOffset now) => (now.LocalDateTime.Date - taken.LocalDateTime.Date).Days switch
    {
        0 => Strings.Format(nameof(Strings.Databases_Today), Time(taken)),
        1 => Strings.Format(nameof(Strings.Databases_Yesterday), Time(taken)),
        _ => Day(taken),
    };

    internal static string Day(DateTimeOffset taken) => taken.LocalDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    internal static string Time(DateTimeOffset taken) => taken.LocalDateTime.ToString("HH:mm", CultureInfo.InvariantCulture);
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
        _ => Strings.Databases_Reason_Asked,
    };
}
