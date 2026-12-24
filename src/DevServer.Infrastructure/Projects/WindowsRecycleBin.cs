using System.IO;
using System.Runtime.InteropServices;
using DevServer.Core.Abstractions;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Projects;

/// <summary>The Recycle Bin of Windows, asked the way File Explorer asks it.</summary>
/// <remarks>
/// Where there is no Recycle Bin, Windows deletes for good without a word: on a network drive, for a
/// folder that is too large, or when the user turned the bin off. <see cref="RecycleBinRoom"/> finds that
/// out before Windows is asked. What it misses is stopped by <see cref="Watcher"/>, or Windows asks the user.
/// </remarks>
internal sealed class WindowsRecycleBin : IRecycleBin
{
    private const uint RecycleIfPossible = 0x80;

    private readonly Func<uint, bool> _mayGo;
    private readonly Func<string, long> _roomFor;
    private readonly ILogger<WindowsRecycleBin> _log;

    public WindowsRecycleBin(ILogger<WindowsRecycleBin> log)
        : this(GoesToTheBin, RecycleBinRoom.Of, log)
    {
    }

    /// <param name="mayGo">Decides by what Windows is about to do. A test refuses everything, so that nothing reaches the real bin.</param>
    /// <param name="roomFor">The most the bin for this folder takes, in bytes.</param>
    /// <param name="log">Where what stopped it is written.</param>
    internal WindowsRecycleBin(Func<uint, bool> mayGo, Func<string, long> roomFor, ILogger<WindowsRecycleBin> log)
    {
        _mayGo = mayGo;
        _roomFor = roomFor;
        _log = log;
    }

    /// <summary>Whether Windows is about to use the bin, by what it says before each item.</summary>
    internal static bool GoesToTheBin(uint intent) => (intent & RecycleIfPossible) != 0;

    /// <inheritdoc />
    public Task<RecycleOutcome> MoveAsync(string folder, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        var done = new TaskCompletionSource<RecycleOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);

        // The shell works in a single-threaded apartment only.
        var thread = new Thread(() =>
        {
            try
            {
                done.SetResult(Move(folder));
            }
            catch (Exception ex) when (ex is COMException or IOException or UnauthorizedAccessException or OperationCanceledException or ArgumentException or InvalidCastException)
            {
                _log.LogWarning(ex, "Windows did not move {Folder} to the Recycle Bin", folder);
                done.SetResult(RecycleOutcome.Failed);
            }
            catch (Exception ex)
            {
                done.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "Recycle Bin",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        return done.Task;
    }

    private RecycleOutcome Move(string folder)
    {
        if (!RecycleBinRoom.Takes(folder, _roomFor(folder)))
        {
            return RecycleOutcome.Impossible;
        }

        var operation = (IFileOperation)new FileOperation();

        try
        {
            var watcher = new Watcher(_mayGo);
            operation.SetOperationFlags(
                Flags.Silent | Flags.NoConfirmation | Flags.AllowUndo | Flags.NoErrorUi |
                Flags.AskBeforeDeletingForGood | Flags.RecycleOnDelete | Flags.EarlyFailure);
            operation.DeleteItem(ItemOf(folder), watcher);

            var result = operation.PerformOperations();
            operation.GetAnyOperationsAborted(out var aborted);

            if (watcher.Refused)
            {
                return RecycleOutcome.Impossible;
            }

            if (result >= 0 && watcher.Result >= 0 && !aborted)
            {
                return RecycleOutcome.Moved;
            }

            _log.LogWarning(
                "Windows did not move {Folder} to the Recycle Bin: 0x{Result:X8}, 0x{Item:X8}", folder, result, watcher.Result);

            return RecycleOutcome.Failed;
        }
        finally
        {
            Marshal.FinalReleaseComObject(operation);
        }
    }

    private static IShellItem ItemOf(string folder)
    {
        var kind = typeof(IShellItem).GUID;
        Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(folder, IntPtr.Zero, in kind, out var item));

        return item;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(
        string path, IntPtr context, in Guid kind, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    /// <summary>FOF_ and FOFX_ values.</summary>
    [Flags]
    private enum Flags : uint
    {
        Silent = 0x4,
        NoConfirmation = 0x10,
        AllowUndo = 0x40,
        NoErrorUi = 0x400,
        AskBeforeDeletingForGood = 0x4000,
        RecycleOnDelete = 0x0008_0000,
        EarlyFailure = 0x0010_0000,
    }

    /// <summary>Told by Windows what it is about to do to each item, and able to forbid it.</summary>
    [ComVisible(true)]
    [ClassInterface(ClassInterfaceType.None)]
    private sealed class Watcher(Func<uint, bool> mayGo) : IFileOperationProgressSink
    {
        private const int Ok = 0;
        private const int Abort = unchecked((int)0x80004004);

        public bool Refused { get; private set; }

        /// <summary>How the item ended. Zero or more is success.</summary>
        public int Result { get; private set; }

        public int PreDeleteItem(uint flags, IntPtr item)
        {
            if (mayGo(flags))
            {
                return Ok;
            }

            Refused = true;

            return Abort;
        }

        public int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr created)
        {
            Result = result;

            return Ok;
        }

        public int StartOperations() => Ok;

        public int FinishOperations(int result) => Ok;

        public int PreRenameItem(uint flags, IntPtr item, IntPtr name) => Ok;

        public int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr created) => Ok;

        public int PreMoveItem(uint flags, IntPtr item, IntPtr target, IntPtr name) => Ok;

        public int PostMoveItem(uint flags, IntPtr item, IntPtr target, IntPtr name, int result, IntPtr created) => Ok;

        public int PreCopyItem(uint flags, IntPtr item, IntPtr target, IntPtr name) => Ok;

        public int PostCopyItem(uint flags, IntPtr item, IntPtr target, IntPtr name, int result, IntPtr created) => Ok;

        public int PreNewItem(uint flags, IntPtr target, IntPtr name) => Ok;

        public int PostNewItem(uint flags, IntPtr target, IntPtr name, IntPtr template, uint attributes, int result, IntPtr created) => Ok;

        public int UpdateProgress(uint total, uint done) => Ok;

        public int ResetTimer() => Ok;

        public int PauseTimer() => Ok;

        public int ResumeTimer() => Ok;
    }

    [ComImport]
    [Guid("3ad05575-8857-4850-9277-11b85bdb8e09")]
    private class FileOperation;

    [ComImport]
    [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem;

    /// <summary>Only what is used is spelled out. The rest keeps the order Windows expects.</summary>
    [ComImport]
    [Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(IntPtr sink, out uint cookie);

        void Unadvise(uint cookie);

        void SetOperationFlags(Flags flags);

        void SetProgressMessage(IntPtr message);

        void SetProgressDialog(IntPtr dialog);

        void SetProperties(IntPtr properties);

        void SetOwnerWindow(IntPtr window);

        void ApplyPropertiesToItem(IntPtr item);

        void ApplyPropertiesToItems(IntPtr items);

        void RenameItem(IntPtr item, IntPtr name, IntPtr sink);

        void RenameItems(IntPtr items, IntPtr name);

        void MoveItem(IntPtr item, IntPtr target, IntPtr name, IntPtr sink);

        void MoveItems(IntPtr items, IntPtr target);

        void CopyItem(IntPtr item, IntPtr target, IntPtr name, IntPtr sink);

        void CopyItems(IntPtr items, IntPtr target);

        void DeleteItem(IShellItem item, IFileOperationProgressSink sink);

        void DeleteItems(IntPtr items);

        void NewItem(IntPtr target, uint attributes, IntPtr name, IntPtr template, IntPtr sink);

        [PreserveSig]
        int PerformOperations();

        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [ComImport]
    [Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperationProgressSink
    {
        [PreserveSig]
        int StartOperations();

        [PreserveSig]
        int FinishOperations(int result);

        [PreserveSig]
        int PreRenameItem(uint flags, IntPtr item, IntPtr name);

        [PreserveSig]
        int PostRenameItem(uint flags, IntPtr item, IntPtr name, int result, IntPtr created);

        [PreserveSig]
        int PreMoveItem(uint flags, IntPtr item, IntPtr target, IntPtr name);

        [PreserveSig]
        int PostMoveItem(uint flags, IntPtr item, IntPtr target, IntPtr name, int result, IntPtr created);

        [PreserveSig]
        int PreCopyItem(uint flags, IntPtr item, IntPtr target, IntPtr name);

        [PreserveSig]
        int PostCopyItem(uint flags, IntPtr item, IntPtr target, IntPtr name, int result, IntPtr created);

        [PreserveSig]
        int PreDeleteItem(uint flags, IntPtr item);

        [PreserveSig]
        int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr created);

        [PreserveSig]
        int PreNewItem(uint flags, IntPtr target, IntPtr name);

        [PreserveSig]
        int PostNewItem(uint flags, IntPtr target, IntPtr name, IntPtr template, uint attributes, int result, IntPtr created);

        [PreserveSig]
        int UpdateProgress(uint total, uint done);

        [PreserveSig]
        int ResetTimer();

        [PreserveSig]
        int PauseTimer();

        [PreserveSig]
        int ResumeTimer();
    }
}
