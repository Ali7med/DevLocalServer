using System.Collections.Concurrent;
using System.Net.NetworkInformation;
using DevServer.App.Presentation;
using DevServer.App.Services;
using DevServer.Core.Abstractions;

namespace DevServer.EndToEnd.Windowed;

/// <summary>
/// Windows' own windows, and other people's programs. What they would answer is given beforehand, and what they were
/// asked is written down. DevServer's own questions are the real ones.
/// </summary>
internal sealed class WindowsStandIn(string bin) : IDialogService, ITerminalService, IEditors, IRecycleBin
{
    private IDialogService _own = null!;

    /// <summary>What is chosen in the next windows that ask for a folder or a file. With none left they are closed.</summary>
    public ConcurrentQueue<string> Chosen { get; } = [];

    /// <summary>What was opened, copied or thrown away.</summary>
    public ConcurrentQueue<string> Done { get; } = [];

    public IDialogService Over(IDialogService own)
    {
        _own = own;
        return this;
    }

    public void ShowError(string title, string message) => _own.ShowError(title, message);

    public void ShowMessage(string title, string message) => _own.ShowMessage(title, message);

    public DialogReply Choose(DialogContent question) => _own.Choose(question);

    public bool FolderExists(string path) => _own.FolderExists(path);

    public string? PickFolder(string title, string? initialDirectory = null) => Next($"asked for a folder: {title}");

    public string? PickFile(string title, string filter) => Next($"asked for a file: {title}");

    public string? PickNewFile(string title, string filter, string suggestedName, string extension) =>
        Next($"asked where to save: {title}, {suggestedName}");

    public void OpenPage(Uri page) => Done.Enqueue($"opened {page}");

    public bool OpenFolder(string path) => Shown(path, Directory.Exists(path));

    public bool OpenTextFile(string path) => Shown(path, File.Exists(path));

    public bool Copy(string text)
    {
        Done.Enqueue($"copied {text}");
        return true;
    }

    public bool Open(ProjectToolset toolset)
    {
        Done.Enqueue($"terminal in {toolset.Location}");
        return true;
    }

    public Task<IReadOnlyList<Editor>> FindAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult<IReadOnlyList<Editor>>([new Editor("code", "Visual Studio Code", @"C:\Editor\code.exe")]);

    public bool Open(Editor editor, string folder)
    {
        Done.Enqueue($"{editor.Name} on {folder}");
        return Directory.Exists(folder);
    }

    public Task<RecycleOutcome> MoveAsync(string folder, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(bin);
        Directory.Move(folder, Path.Combine(bin, $"{Path.GetFileName(folder)} {Guid.NewGuid():N}"));
        Done.Enqueue($"thrown away {folder}");
        return Task.FromResult(RecycleOutcome.Moved);
    }

    private bool Shown(string path, bool isThere)
    {
        Done.Enqueue($"showed {path}{(isThere ? string.Empty : ", which is not there")}");
        return isThere;
    }

    private string? Next(string asked)
    {
        Done.Enqueue(asked);
        return Chosen.TryDequeue(out var answer) ? answer : null;
    }
}

/// <summary>
/// Says that the ports everybody uses are taken, so that everything here chooses others: the servers of whoever works on
/// this computer may only be stopped for a moment.
/// </summary>
internal sealed class HighPorts : IPortProbe
{
    private const int First = 21_000;

    public Task<bool> IsInUseAsync(int port, CancellationToken cancellationToken = default) => Task.FromResult(port < First || Listens(port).Length > 0);

    public Task<bool> IsOnlyOnIpv6Async(int port, CancellationToken cancellationToken = default) =>
        Task.FromResult(Listens(port) is { Length: > 0 } there && there.All(address => address.Equals(System.Net.IPAddress.IPv6Loopback)));

    public Task<string?> DescribeListenerAsync(int port, CancellationToken cancellationToken = default) =>
        Task.FromResult(Listens(port).Length > 0 || port < First ? "another program" : null);

    private static System.Net.IPAddress[] Listens(int port) =>
        [.. IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Where(place => place.Port == port).Select(place => place.Address)];
}
