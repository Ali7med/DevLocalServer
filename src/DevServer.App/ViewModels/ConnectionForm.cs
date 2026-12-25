using System.Globalization;
using System.IO;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using DevServer.App.Presentation;
using DevServer.App.Resources;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;

namespace DevServer.App.ViewModels;

/// <summary>What is asked about a server the user adds, or about how an installed one is signed in to (CR-109).</summary>
public sealed partial class ConnectionForm : ObservableObject
{
    private const int LongestName = 60;

    private readonly IReadOnlyList<DatabaseConnection> _others;
    private readonly DatabaseConnection? _saved;
    private readonly bool _isOutside;
    private readonly bool _canHaveNoUser;

    /// <summary>For one that is added, or was added before.</summary>
    /// <param name="kinds">Every one, also those whose programs are still to be installed.</param>
    /// <param name="server">The one to change, or null for a new one.</param>
    public ConnectionForm(IReadOnlyList<DatabaseKind> kinds, IReadOnlyList<DatabaseConnection> connections, DatabaseServerItem? server = null)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        ArgumentNullException.ThrowIfNull(connections);

        _saved = server?.Server.Connection;
        _others = [.. connections.Where(other => other.IsAdded && _saved?.IsSame(other) != true)];
        Server = server?.Server;
        IsAdded = true;
        Heading = server is null ? Strings.Databases_Connection_Add_Heading : Strings.Format(nameof(Strings.Databases_Connection_Change_Heading), server.Title);

        // What it is cannot be changed: its backups are of that kind.
        this.kinds = [.. kinds.Where(kind => _saved is null || kind.PackageId == _saved.PackageId).Select(kind => new ConnectionKind(kind))];
        kind = this.kinds.FirstOrDefault(one => one.Kind.IsInstalled) ?? this.kinds.FirstOrDefault();
        name = _saved?.Name ?? string.Empty;
        host = _saved?.Host ?? string.Empty;
        folder = _saved?.Folder ?? string.Empty;
        port = _saved is { Port: > 0 } known ? Text(known.Port) : kind is null ? string.Empty : Text(kind.Kind.Port);
        user = _saved?.User ?? kind?.Kind.User ?? string.Empty;
        password = _saved?.Password ?? string.Empty;
        backsUp = _saved?.BacksUp ?? true;
        isEncrypted = _saved?.IsEncrypted ?? false;
    }

    /// <summary>For one that is installed on this computer.</summary>
    public ConnectionForm(DatabaseServerItem server)
    {
        ArgumentNullException.ThrowIfNull(server);

        _saved = server.Server.Connection;
        _others = [];
        Server = server.Server;
        Heading = Strings.Format(nameof(Strings.Databases_Connection_Change_Heading), server.Title);
        kinds = [];
        _isOutside = server.Server.Declared.Address is not null;
        _canHaveNoUser = server.Server.Declared.IsOpen;
        name = folder = string.Empty;
        host = server.Server.Declared.Host;
        port = Text(server.Server.Declared.Port);
        user = server.Server.Declared.User;
        password = _saved?.Password ?? string.Empty;
        backsUp = server.Server.BacksUp;
    }

    /// <summary>The server it is about, or null for a new one.</summary>
    public DatabaseServer? Server { get; }

    public string Heading { get; }

    /// <summary>Whether it is a server the user adds, with an address of its own.</summary>
    public bool IsAdded { get; }

    /// <summary>Whether it is installed here at a port that is chosen elsewhere.</summary>
    public bool HasPortElsewhere => !IsAdded && !HasWindowsUser;

    /// <summary>Whether Windows can say who signs in.</summary>
    public bool HasWindowsUser => IsAdded ? IsOutside : _isOutside;

    /// <summary>Whether a server is to be added that writes its files itself, and can be found by a name on its computer.</summary>
    public bool IsOutside => Kind is { Kind.IsOutside: true };

    /// <summary>Why nothing can be saved for this kind yet, or empty.</summary>
    public string Missing => Kind is not { Kind: { IsInstalled: false } wanted } ? string.Empty
        : wanted.IsOutside ? Strings.Format(nameof(Strings.Databases_Connection_Programs), wanted.Name, ProblemText.LeftToRight(wanted.Programs))
        : wanted.Programs.Length > 0 ? Strings.Format(nameof(Strings.Databases_Connection_Needs), wanted.Name, ProblemText.LeftToRight(wanted.Programs))
        : Strings.Format(nameof(Strings.Databases_Connection_NotInstalled), wanted.Name);

    /// <summary>Whether what is missing can be installed from here.</summary>
    public bool CanInstall => Kind is { Kind: { IsInstalled: false, IsOutside: false } };

    public string InstallText => Kind is null ? string.Empty : TextOf(Kind.Kind);

    /// <summary>What the button that installs it says.</summary>
    internal static string TextOf(DatabaseKind kind) => Strings.Format(
        nameof(Strings.Databases_Connection_Install), kind.Programs.Length > 0 ? ProblemText.LeftToRight(kind.Programs) : kind.Name);

    /// <summary>Whether such a server can be open to everybody who reaches it.</summary>
    public bool CanHaveNoUser => IsAdded ? Kind is { Kind: { IsOutside: false, User.Length: 0 } } : _canHaveNoUser;

    /// <summary>Whether the user has to say that the way there is encrypted.</summary>
    public bool OffersEncryption => IsAdded && Kind is { Kind.OffersEncryption: true };

    /// <summary>Whether something is saved about an installed one that can be forgotten again.</summary>
    public bool CanForget => !IsAdded && _saved is not null;

    /// <summary>What it is cannot be changed later: its backups are of that kind.</summary>
    public bool CanChooseKind => _saved is null;

    [ObservableProperty]
    private IReadOnlyList<ConnectionKind> kinds;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOutside))]
    [NotifyPropertyChangedFor(nameof(HasWindowsUser))]
    [NotifyPropertyChangedFor(nameof(Missing))]
    [NotifyPropertyChangedFor(nameof(CanInstall))]
    [NotifyPropertyChangedFor(nameof(InstallText))]
    [NotifyPropertyChangedFor(nameof(CanHaveNoUser))]
    [NotifyPropertyChangedFor(nameof(OffersEncryption))]
    [NotifyPropertyChangedFor(nameof(HostProblem))]
    [NotifyPropertyChangedFor(nameof(PortProblem))]
    [NotifyPropertyChangedFor(nameof(NeedsPort))]
    [NotifyPropertyChangedFor(nameof(FolderProblem))]
    [NotifyPropertyChangedFor(nameof(IsComplete))]
    private ConnectionKind? kind;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NameProblem))]
    [NotifyPropertyChangedFor(nameof(IsComplete))]
    private string name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HostProblem))]
    [NotifyPropertyChangedFor(nameof(PortProblem))]
    [NotifyPropertyChangedFor(nameof(NeedsPort))]
    [NotifyPropertyChangedFor(nameof(FolderProblem))]
    [NotifyPropertyChangedFor(nameof(IsComplete))]
    private string host;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(PortProblem))]
    [NotifyPropertyChangedFor(nameof(IsComplete))]
    private string port;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UserProblem))]
    [NotifyPropertyChangedFor(nameof(IsComplete))]
    private string user;

    [ObservableProperty]
    private string password;

    /// <summary>What this computer and the server both open, for one that writes its backups itself.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(FolderProblem))]
    [NotifyPropertyChangedFor(nameof(IsComplete))]
    private string folder;

    [ObservableProperty]
    private bool backsUp;

    [ObservableProperty]
    private bool isEncrypted;

    /// <summary>Why it did not connect, or empty.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFailed))]
    private string failure = string.Empty;

    /// <summary>Whether it was tried in vain. A server that is switched off now can be saved all the same.</summary>
    public bool HasFailed => Failure.Length > 0;

    public string NameProblem => IsAdded && _others.Any(other => string.Equals(other.Name, Name.Trim(), StringComparison.CurrentCultureIgnoreCase))
        ? Strings.Databases_Connection_Name_Taken
        : string.Empty;

    /// <summary>Nothing is said before anything is there.</summary>
    public string HostProblem => Host.Trim().Length == 0 || IsAddress(Host.Trim()) ? string.Empty
        : IsOutside ? Strings.Databases_Connection_Host_Instance : Strings.Databases_Connection_Host_Help;

    /// <summary>One that is found by its name is not asked for at a port.</summary>
    public bool NeedsPort => !IsOutside || !IsNamed;

    public string PortProblem => !NeedsPort || Port.Trim().Length == 0 || Number is not null ? string.Empty : Strings.Databases_Connection_Port_Help;

    /// <summary>Said as soon as the address is one of another computer, because nothing could be backed up without it.</summary>
    public string FolderProblem => !IsOutside || !IsAddress(Host.Trim()) || (IsHere && Folder.Trim().Length == 0) || Path.IsPathFullyQualified(Folder.Trim())
        ? string.Empty
        : Strings.Databases_Connection_Folder_Needed;

    public string UserProblem => IsUser(User) ? string.Empty : Strings.Databases_Connection_User_Help;

    public bool IsComplete => IsUser(User) && (IsAdded
        ? Kind is { Kind.IsInstalled: true } && Name.Trim().Length is > 0 and <= LongestName && NameProblem.Length == 0 && IsAddress(Host.Trim()) &&
            (Number is not null || !NeedsPort) && FolderProblem.Length == 0 && (User.Length > 0 || HasWindowsUser || CanHaveNoUser)
        : HasWindowsUser || CanHaveNoUser || User.Length > 0);

    private int? Number => int.TryParse(Port.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is > 0 and <= 65535 ? number : null;

    /// <summary>Where it leads, for a sentence.</summary>
    public string Place => IsAdded ? NeedsPort ? $"{Host.Trim()}:{Port.Trim()}" : Host.Trim() : Server?.Declared.Address ?? $"{Host}:{Port}";

    partial void OnKindChanged(ConnectionKind? oldValue, ConnectionKind? newValue)
    {
        // What the user typed stays. What was only suggested follows the kind.
        if (oldValue is not null && newValue is not null)
        {
            Port = Port == Text(oldValue.Kind.Port) ? Text(newValue.Kind.Port) : Port;
            User = User == oldValue.Kind.User ? newValue.Kind.User : User;
        }

        Failure = string.Empty;
    }

    /// <summary>Something was installed. What is filled in stays.</summary>
    public void Renew(IReadOnlyList<DatabaseKind> now)
    {
        ArgumentNullException.ThrowIfNull(now);

        var chosen = Kind?.Kind.PackageId;
        var renewed = now.Where(one => Kinds.Any(old => old.Kind.PackageId == one.PackageId)).Select(one => new ConnectionKind(one)).ToList();

        // First the list: a choice that is not in it would be taken back by the field.
        Kinds = renewed;
        Kind = renewed.FirstOrDefault(one => one.Kind.PackageId == chosen);
    }

    // What failed was the last one that was tried, and not what is there now.
    partial void OnHostChanged(string value) => Failure = string.Empty;

    partial void OnPortChanged(string value) => Failure = string.Empty;

    partial void OnUserChanged(string value) => Failure = string.Empty;

    partial void OnPasswordChanged(string value) => Failure = string.Empty;

    partial void OnFolderChanged(string value) => Failure = string.Empty;

    partial void OnIsEncryptedChanged(bool value) => Failure = string.Empty;

    /// <summary>What is to be saved.</summary>
    public DatabaseConnection Connection() => IsAdded
        ? new DatabaseConnection
        {
            PackageId = _saved?.PackageId ?? Kind!.Kind.PackageId, Id = _saved?.Id ?? NewId(), IsAdded = true,
            Name = Name.Trim(), Host = Direct(Host.Trim()), Port = NeedsPort ? Number ?? 0 : 0, User = User,
            Password = User.Length == 0 ? string.Empty : Password, Folder = IsOutside ? Folder.Trim() : string.Empty, IsEncrypted = OffersEncryption && IsEncrypted, BacksUp = BacksUp,
        }
        : new DatabaseConnection
        {
            PackageId = Server!.PackageId, Id = Server.ConnectionId, User = User,
            Password = User.Length == 0 ? string.Empty : Password, BacksUp = BacksUp,
        };

    /// <summary>
    /// Out of the first name, and the same again for the same name: backups of a connection that was removed are there
    /// again when it is added again. No version of a program is called like this.
    /// </summary>
    private string NewId()
    {
        var basis = $"connection-{DatabaseName.From(Name.Trim(), "server").Replace('_', '-')}";
        var free = basis;

        for (var number = 2; _others.Any(other => string.Equals(other.Id, free, StringComparison.OrdinalIgnoreCase)); number++)
        {
            free = string.Create(CultureInfo.InvariantCulture, $"{basis}-{number}");
        }

        return free;
    }

    /// <summary>
    /// This computer by its number. By that name every program tries its newer number first, which hardly any server
    /// listens on, and Windows takes two seconds to say so each time.
    /// </summary>
    private static string Direct(string host) => string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase) ? DeclaredDatabaseServer.Here : host;

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    /// <summary>The name or the number of a computer, and nothing a program could take for something else.</summary>
    private static bool IsHost(string text) => text.Length is > 0 and <= 253 &&
        (text.Contains(':', StringComparison.Ordinal)
            ? IPAddress.TryParse(text, out _) && !text.Contains('[', StringComparison.Ordinal)
            : char.IsAsciiLetterOrDigit(text[0]) && text.All(character => char.IsAsciiLetterOrDigit(character) || character is '.' or '-' or '_'));

    /// <summary>A computer, and behind it the name of one of the servers on it where those have names.</summary>
    private bool IsAddress(string text)
    {
        if (!IsOutside)
        {
            return IsHost(text);
        }

        var parts = text.Split('\\', 2);

        return (IsNameOfThis(parts[0]) || IsHost(parts[0])) &&
            (parts.Length == 1 ? !IsLocal(parts[0]) : parts[1].Length is > 0 and <= 128 && parts[1].All(character => char.IsLetterOrDigit(character) || character is '_' or '$' or '#' or '-'));
    }

    /// <summary>Whether the address names the server itself, so that it needs no port.</summary>
    private bool IsNamed => Host.Contains('\\', StringComparison.Ordinal) || IsNameOfThis(Host.Trim());

    private bool IsHere => Host.Trim().Split('\\')[0] is var computer &&
        (IsNameOfThis(computer) || SettingsTemplate.IsHere(computer) || string.Equals(computer, Environment.MachineName, StringComparison.OrdinalIgnoreCase));

    /// <summary>What such a server calls this computer.</summary>
    private static bool IsNameOfThis(string text) => text == "." || string.Equals(text, "(local)", StringComparison.OrdinalIgnoreCase) || IsLocal(text);

    /// <summary>One that has no server without a name.</summary>
    private static bool IsLocal(string text) => string.Equals(text, "(localdb)", StringComparison.OrdinalIgnoreCase);

    private static bool IsUser(string text) => text.Length == 0 || (text[0] is not ('-' or '/') && !text.Any(char.IsControl) && !text.Contains('{', StringComparison.Ordinal));
}

/// <summary>A kind of server, as it is shown in a list.</summary>
public sealed record ConnectionKind(DatabaseKind Kind)
{
    /// <summary>What is shown, and what a screen reader says of it.</summary>
    public override string ToString() => Kind.IsInstalled ? Kind.Name : $"{Kind.Name} · {Strings.Databases_Connection_NotYet}";
}
