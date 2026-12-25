using System.Buffers;
using System.IO.Compression;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;

namespace DevServer.Infrastructure.Databases;

/// <summary>
/// The text of a database in a file from elsewhere: as it is, compressed, or in a zip. What is read from it has been
/// through a <see cref="DatabaseTextFilter"/>.
/// </summary>
internal sealed class DatabaseTextFile : Stream
{
    private const int BufferLength = 131072;

    /// <summary>
    /// Put after a compressed file as one more part of it. A file that was cut short unpacks without a complaint, and
    /// then this does not come out at the end.
    /// </summary>
    private static readonly byte[] EndMark = "\n-- the end of the file --\n"u8.ToArray();

    private static readonly byte[] PackedEndMark = Pack(EndMark);

    private readonly Stream _text;
    private readonly IReadOnlyList<IDisposable> _open;
    private readonly DatabaseTextFilter _filter;
    private readonly ArrayBufferWriter<byte> _ready = new(BufferLength);
    private readonly bool _hasEndMark;
    private readonly byte[] _buffer = new byte[BufferLength];
    private readonly byte[] _after;

    private int _count;
    private int _given;
    private bool _isFirst = true;

    /// <summary>All of it is in the buffer.</summary>
    private bool _hasEnded;

    /// <summary>All of it went through the filter.</summary>
    private bool _isOver;

    private DatabaseTextFile(
        Stream text, IReadOnlyList<IDisposable> open, DatabaseTextFilter filter, DeclaredDatabaseImport import, bool hasEndMark)
    {
        _text = text;
        _open = open;
        _filter = filter;
        _hasEndMark = hasEndMark;

        var random = Guid.NewGuid().ToString("N");
        _ready.Write(Lines(import.Before));

        // The last line of the file may have no end.
        _after = import.After.Count == 0 ? [] : [(byte)'\n', .. Lines(import.After)];

        byte[] Lines(IReadOnlyList<string> lines) => Encoding.UTF8.GetBytes(string.Concat(lines.Select(line =>
            line.Replace(DeclaredDatabaseImport.RandomPlaceholder, random, StringComparison.Ordinal) + "\n")));
    }

    /// <summary>Opens it, and looks at how it begins. Whatever goes wrong with the file itself is thrown.</summary>
    public static async Task<OperationResult<DatabaseTextFile>> OpenAsync(
        string file,
        DeclaredDatabaseImport import,
        DatabaseTextFilter filter,
        IProgress<DatabaseFileProgress>? progress,
        CancellationToken cancellationToken)
    {
        var opened = Open(file, import, filter, progress, isWide: null);

        if (opened.Value is not { } text)
        {
            return opened;
        }

        try
        {
            await text.FillAsync(cancellationToken).ConfigureAwait(false);

            if (WideText(text._buffer.AsSpan(0, text._count)) is { } wide)
            {
                await text.DisposeAsync().ConfigureAwait(false);
                text = Open(file, import, filter, progress, wide).Value!;
                await text.FillAsync(cancellationToken).ConfigureAwait(false);
            }

            var start = text._buffer.AsSpan(0, text._count);

            if (import.OtherFormats.Any(format => text.Begins(format)))
            {
                await text.DisposeAsync().ConfigureAwait(false);
                return OperationResult<DatabaseTextFile>.Failure(Problem.Error(ProblemCodes.DatabaseFileOtherFormat));
            }

            if (start.Contains((byte)0))
            {
                await text.DisposeAsync().ConfigureAwait(false);
                return OperationResult<DatabaseTextFile>.Failure(Problem.Error(ProblemCodes.DatabaseFileNotText));
            }

            return OperationResult<DatabaseTextFile>.Success(text);
        }
        catch
        {
            await text.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static OperationResult<DatabaseTextFile> Open(
        string file, DeclaredDatabaseImport import, DatabaseTextFilter filter, IProgress<DatabaseFileProgress>? progress, Encoding? isWide)
    {
        var open = new List<IDisposable>();

        try
        {
            var stored = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, BufferLength, FileOptions.Asynchronous | FileOptions.SequentialScan);
            open.Add(stored);

            var first = new byte[4];
            var length = stored.ReadAtLeast(first, first.Length, throwOnEndOfStream: false);
            stored.Position = 0;

            var counted = new Counted(stored, stored.Length, progress);
            open.Add(counted);
            Stream text = counted;
            var hasEndMark = false;

            if (length > 1 && first[0] == 0x1F && first[1] == 0x8B)
            {
                hasEndMark = true;
                text = new GZipStream(
                    new Followed(counted, isWide is null ? PackedEndMark : Pack(isWide.GetBytes(Encoding.UTF8.GetString(EndMark)))), CompressionMode.Decompress);
                open.Add(text);
            }
            else if (first.AsSpan().SequenceEqual("PK\u0003\u0004"u8) || first.AsSpan().SequenceEqual("PK\u0005\u0006"u8))
            {
                var zip = new ZipArchive(counted, ZipArchiveMode.Read);
                open.Add(zip);
                ZipArchiveEntry[] found = [.. zip.Entries.Where(entry =>
                    entry.Name.EndsWith(".sql", StringComparison.OrdinalIgnoreCase) &&
                    !entry.Name.StartsWith("._", StringComparison.Ordinal))];

                if (found is not [var only])
                {
                    Close(open);
                    return OperationResult<DatabaseTextFile>.Failure(Problem.Error(ProblemCodes.DatabaseZipNotOne, detail: $"{found.Length}"));
                }

                text = only.Open();
                open.Add(text);
                counted.Restart(only.CompressedLength);
            }
            else
            {
                isWide = WideText(first);
            }

            if (isWide is not null)
            {
                text = Encoding.CreateTranscodingStream(text, isWide, Encoding.UTF8);
                open.Add(text);
            }

            return OperationResult<DatabaseTextFile>.Success(new DatabaseTextFile(text, open, filter, import, hasEndMark));
        }
        catch
        {
            Close(open);
            throw;
        }
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (_given == _ready.WrittenCount)
        {
            if (_isOver)
            {
                return 0;
            }

            _ready.ResetWrittenCount();
            _given = 0;
            await FillAsync(cancellationToken).ConfigureAwait(false);
            Pass();
        }

        var count = Math.Min(buffer.Length, _ready.WrittenCount - _given);
        _ready.WrittenMemory.Slice(_given, count).CopyTo(buffer);
        _given += count;

        return count;
    }

    /// <summary>Reads until the buffer is full or the file ends.</summary>
    private async Task FillAsync(CancellationToken cancellationToken)
    {
        while (!_hasEnded && _count < _buffer.Length)
        {
            var read = await _text.ReadAsync(_buffer.AsMemory(_count), cancellationToken).ConfigureAwait(false);
            _count += read;

            if (read > 0)
            {
                continue;
            }

            _hasEnded = true;

            if (_hasEndMark)
            {
                if (!_buffer.AsSpan(0, _count).EndsWith(EndMark))
                {
                    throw new InvalidDataException("The compressed file ends too early.");
                }

                _count -= EndMark.Length;
            }
        }
    }

    private void Pass()
    {
        var input = _buffer.AsSpan(0, _count);
        var from = 0;

        if (_isFirst)
        {
            _isFirst = false;
            from = input.StartsWith("\uFEFF"u8) ? 3 : 0;
            from += DatabaseCommands.LengthOfOurs(input[from..]);
        }

        // The mark is not part of the text, and until the file ends it may be what is at the end here.
        var to = _hasEndMark && !_hasEnded ? _count - EndMark.Length : _count;
        from += _filter.Read(input[from..to], _hasEnded, _ready);

        if (_filter.IsRefused)
        {
            // Not one byte after it is read. Whoever looked first knows, and this file is another one since.
            throw new InvalidDataException("The file holds something that is not for one database.");
        }

        input[from..].CopyTo(input);
        _count -= from;

        if (from == 0 && !_hasEnded)
        {
            // It is full, and all of it is one line that has to be there to its end.
            throw new InvalidDataException("A line of the file is too long.");
        }

        if (_hasEnded)
        {
            _isOver = true;
            _ready.Write(_after);
        }
    }

    /// <summary>Windows PowerShell writes what a program says in two bytes for each letter.</summary>
    private static Encoding? WideText(ReadOnlySpan<byte> start) => start switch
    {
        [0xFF, 0xFE, ..] => Encoding.Unicode,
        [0xFE, 0xFF, ..] => Encoding.BigEndianUnicode,
        _ => null,
    };

    private bool Begins(string format) => _buffer.AsSpan(0, _count).StartsWith(Encoding.UTF8.GetBytes(format));

    private static byte[] Pack(byte[] text)
    {
        using var packed = new MemoryStream();

        using (var stream = new GZipStream(packed, CompressionLevel.Fastest))
        {
            stream.Write(text);
        }

        return packed.ToArray();
    }

    private static void Close(IReadOnlyList<IDisposable> open)
    {
        foreach (var stream in open.Reverse())
        {
            stream.Dispose();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            Close(_open);
        }

        base.Dispose(disposing);
    }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    /// <summary>Tells how much of the file has been read, a few hundred times at most.</summary>
    private sealed class Counted(Stream stored, long total, IProgress<DatabaseFileProgress>? progress) : Stream
    {
        private const int Times = 400;

        private long _total = total;
        private long _read;
        private long _told;

        /// <summary>Only a part of the file is read from here on.</summary>
        public void Restart(long total) => (_total, _read, _told) = (total, 0, 0);

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Tell(await stored.ReadAsync(buffer, cancellationToken).ConfigureAwait(false));

        public override int Read(byte[] buffer, int offset, int count) => Tell(stored.Read(buffer, offset, count));

        public override int Read(Span<byte> buffer) => Tell(stored.Read(buffer));

        private int Tell(int count)
        {
            _read += count;

            if (_read - _told > _total / Times || (count == 0 && _told != _read))
            {
                _told = _read;
                progress?.Report(new DatabaseFileProgress(Math.Min(_read, _total), _total));
            }

            return count;
        }

        public override bool CanRead => true;

        public override bool CanSeek => true;

        public override bool CanWrite => false;

        public override long Length => stored.Length;

        public override long Position { get => stored.Position; set => stored.Position = value; }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => stored.Seek(offset, origin);

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>One stream and then a few bytes more.</summary>
    private sealed class Followed(Stream first, byte[] then) : Stream
    {
        private int _given = -1;

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_given < 0 && await first.ReadAsync(buffer, cancellationToken).ConfigureAwait(false) is > 0 and var count)
            {
                return count;
            }

            return Then(buffer.Span);
        }

        public override int Read(byte[] buffer, int offset, int count) =>
            _given < 0 && first.Read(buffer, offset, count) is > 0 and var read ? read : Then(buffer.AsSpan(offset, count));

        private int Then(Span<byte> buffer)
        {
            _given = Math.Max(_given, 0);
            var count = Math.Min(buffer.Length, then.Length - _given);
            then.AsSpan(_given, count).CopyTo(buffer);
            _given += count;

            return count;
        }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
