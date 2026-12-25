using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using DevServer.Core.Abstractions;

namespace DevServer.Infrastructure.Databases;

/// <summary>
/// Goes through the text of a database statement by statement and gives on what is for one database, byte for byte.
/// </summary>
/// <remarks>
/// It has to know where a text, a name and a comment end, because what is in them is the user's data: a line that says
/// USE in a letter somebody wrote is not a statement. Which marks count is told by the declaration of the server. It
/// keeps at most the start of one statement in memory, so the size of the file does not matter.
/// <para>
/// Whoever wrote the file may want it to see something else than the program and the server do. Where the two could
/// differ, the file is refused.
/// </para>
/// </remarks>
internal sealed class DatabaseTextFilter
{
    /// <summary>What is looked at has at least this many bytes after it, unless the file ends. No mark is longer.</summary>
    public const int Lookahead = 256;

    /// <summary>How much of a statement is looked at. The longest head is that of a table with very many columns.</summary>
    private const int HeadLimit = 65536;

    /// <summary>What is kept of the words looked at before, for a pattern that begins in them.</summary>
    private const int WordsKept = 256;

    /// <summary>Together with its comments. No honest statement has more of them before it says what it is.</summary>
    private const int HeldLimit = 1 << 20;

    /// <summary>Where a part that is cut out can be. Names are short, and it stands before the name.</summary>
    private const int CutLimit = 2048;

    /// <summary>How much of a refused statement is told.</summary>
    private const int ToldLimit = 120;

    /// <summary>From this version on, the servers differ in whether they carry out what is conditional.</summary>
    private const int FirstDoubted = 50700;

    /// <summary>They are slow to make, every file is read twice, and there are as many as the declarations hold.</summary>
    private static readonly ConcurrentDictionary<string, Regex> Known = new(StringComparer.Ordinal);

    private static ReadOnlySpan<byte> SafetyLine => "/*M!999999\\-"u8;

    private readonly DeclaredDatabaseImport _import;
    private readonly Regex? _leaveOut;
    private readonly Regex? _accounts;
    private readonly Regex? _lines;
    private readonly Regex? _naming;
    private readonly Regex? _dataAfter;
    private readonly Regex? _cut;
    private readonly Regex? _refuse;
    private readonly Regex? _refuseStart;

    /// <summary>The statement so far as the patterns see it: without comments, and what is conditional without its marks.</summary>
    private readonly Seen _all = new();

    /// <summary>The same for a server that passes over what is conditional and in doubt.</summary>
    private readonly Seen _sure = new();

    /// <summary>The same as it is in the file, until it is known whether it is given on.</summary>
    private readonly ArrayBufferWriter<byte> _held = new();

    private readonly List<string> _databases = [];
    private readonly List<string> _tied = [];

    private byte[] _delimiter = [(byte)';'];
    private SearchValues<byte> _marks;
    private Mode _mode;
    private Statement _statement;
    private byte[] _closing = [];
    private bool _escapes;
    private bool _isConditional;

    /// <summary>In something conditional that one server carries out and another takes for a comment.</summary>
    private bool _isInDoubt;

    /// <summary>The statement holds such a part, so there are two ways to read it.</summary>
    private bool _hasDoubt;

    /// <summary>The last byte was the first half of the end of a comment.</summary>
    private bool _hasStar;

    /// <summary>Nothing but blanks since a text in which a backslash counts. Another text would go on with it.</summary>
    private bool _isAfterEscapes;

    private bool _dataFollows;
    private int _depth;

    /// <summary>The last two bytes of the statement, which say whether a mark stands by itself.</summary>
    private (byte Before, byte Last) _previous;

    /// <summary>How the word the statement ends with now began. It tells a number from a name.</summary>
    private byte _wordStart;

    public DatabaseTextFilter(DeclaredDatabaseImport import)
    {
        ArgumentNullException.ThrowIfNull(import);

        _import = import;
        _leaveOut = Read(import.LeaveOut);
        _accounts = Read(import.Accounts);
        _lines = Read(import.Lines);
        _naming = Read(import.Naming);
        _dataAfter = Read(import.DataAfter);
        _cut = Read(import.Cut);
        _refuse = Read(import.Refuse);
        _refuseStart = Read(import.RefuseStart);
        _marks = MarksWith(_delimiter);

        // Of several the first that fits counts, as if they were tried one after the other.
        static Regex? Read(IReadOnlyList<string> patterns) => patterns.Count == 0 ? null : Known.GetOrAdd(
            string.Join('|', patterns.Select(pattern => $"(?:{pattern})")), text => new Regex(text, DeclaredDatabaseImport.PatternOptions));
    }

    private enum Mode
    {
        Code,
        Quoted,
        LineComment,
        BlockComment,

        /// <summary>Between two marks such as <c>$$</c>.</summary>
        Marked,

        /// <summary>The rest of the line before those.</summary>
        BeforeData,

        /// <summary>Lines that are data and not language.</summary>
        Data,
    }

    private enum Statement
    {
        /// <summary>Between two of them.</summary>
        None,

        /// <summary>Begun, and held until it is known what it is.</summary>
        Held,

        /// <summary>Given on.</summary>
        Passed,

        LeftOut,
    }

    /// <summary>The databases it was told to make or to go to, each once, in the order of the file.</summary>
    public IReadOnlyList<string> Databases => _databases;

    /// <summary>The databases it writes into by name.</summary>
    public IReadOnlyList<string> Tied => _tied;

    /// <summary>A command for the program that would read this, or null. Nothing after it is read.</summary>
    public string? Command { get; private set; }

    /// <summary>
    /// How a statement begins that reaches out of the database, or of which it cannot be told what the server would make
    /// of it, or null. Nothing after it is read.
    /// </summary>
    public string? Beyond { get; private set; }

    public bool IsRefused => Command is not null || Beyond is not null;

    /// <summary>Whether something about accounts, their rights or the server itself was left out.</summary>
    public bool LeftAccounts { get; private set; }

    /// <summary>How many statements were given on.</summary>
    public long Count { get; private set; }

    /// <summary>Whether what was read so far ends inside a text, a comment or data.</summary>
    public bool IsOpen => _mode is Mode.Quoted or Mode.BlockComment or Mode.Marked or Mode.BeforeData or Mode.Data || _isConditional;

    private bool Has(DatabaseTextSyntax syntax) => (_import.Syntax & syntax) != 0;

    /// <summary>Takes what it can of the input. The rest has to be offered again with more after it.</summary>
    /// <returns>How many bytes were taken.</returns>
    public int Read(ReadOnlySpan<byte> input, bool isLast, IBufferWriter<byte> output)
    {
        var at = 0;

        while (at < input.Length && !IsRefused && (isLast || input.Length - at >= Lookahead))
        {
            var taken = Step(input[at..], isLast, output);

            if (taken == 0)
            {
                // A line of which the end is not here yet.
                break;
            }

            at += taken;
        }

        if (isLast && !IsRefused && _statement != Statement.None)
        {
            // The last one needs nothing after it.
            Finish(output);
        }

        return at;
    }

    private int Step(ReadOnlySpan<byte> rest, bool isLast, IBufferWriter<byte> output) => _mode switch
    {
        Mode.Quoted => Quoted(rest, output),
        Mode.LineComment => LineComment(rest, output),
        Mode.BlockComment => BlockComment(rest, isLast, output),
        Mode.Marked => Marked(rest, isLast, output),
        Mode.BeforeData => BeforeData(rest, isLast, output),
        Mode.Data => Data(rest, isLast, output),
        _ => Code(rest, isLast, output),
    };

    private int Code(ReadOnlySpan<byte> rest, bool isLast, IBufferWriter<byte> output)
    {
        if (_statement == Statement.None)
        {
            var blank = rest.IndexOfAnyExcept(" \t\r\n"u8);

            if (blank != 0)
            {
                return Give(blank < 0 ? rest : rest[..blank], output);
            }

            if (Has(DatabaseTextSyntax.Delimiter) && rest.Length > 10 && IsWord(rest, "DELIMITER"u8) && rest[9] is (byte)' ' or (byte)'\t')
            {
                return HasLine(rest, isLast) ? NewDelimiter(rest, output) : 0;
            }

            if (rest[0] == '\\')
            {
                return HasLine(rest, isLast) ? CommandLine(rest, output) : 0;
            }

            // Not only at the start of a file: whoever keeps several things in one puts lines of their own before it.
            if (Has(DatabaseTextSyntax.Conditional) && rest.StartsWith(SafetyLine))
            {
                return HasLine(rest, isLast) ? LeaveLine(rest, output) : 0;
            }

            // Without a space it is a comment here for some programs and not for others. Not given on, it is none for all.
            if (Has(DatabaseTextSyntax.Hash) && rest is [(byte)'-', (byte)'-', > (byte)' ', ..])
            {
                return HasLine(rest, isLast) ? LeaveLine(rest, output) : 0;
            }

            if (_lines is not null && IsLineLeftOut(rest))
            {
                return LeaveLine(rest, output);
            }
        }

        if (rest.StartsWith(_delimiter))
        {
            return End(rest[.._delimiter.Length], output);
        }

        var mark = rest.IndexOfAny(_marks);

        if (mark != 0)
        {
            return Take(mark < 0 ? rest : rest[..mark], output);
        }

        var next = rest.Length > 1 ? rest[1] : (byte)'\n';

        switch (rest[0])
        {
            case (byte)'\'' when _isAfterEscapes:
                Refuse();
                return rest.Length;

            case (byte)'\'':
                return Open(rest[..1], Mode.Quoted, output,
                    Has(DatabaseTextSyntax.Backslash) || (Has(DatabaseTextSyntax.EscapeText) && _previous is { Last: (byte)'E' or (byte)'e' } && !IsPartOfWord(_previous.Before)));

            case (byte)'"':
                return Open(rest[..1], Mode.Quoted, output, Has(DatabaseTextSyntax.Backslash));

            case (byte)'`':
                return Open(rest[..1], Mode.Quoted, output);

            case (byte)'-' when next == '-' && (!Has(DatabaseTextSyntax.Hash) || rest.Length < 3 || rest[2] <= ' '):
                return Comment(rest[..2], Mode.LineComment, output);

            case (byte)'#' when Has(DatabaseTextSyntax.Hash):
                return Comment(rest[..1], Mode.LineComment, output);

            case (byte)'/' when next == '*' && _isInDoubt:
                // Whoever passes over this part goes on after the first end of a comment, and that may be the inner one.
                Refuse();
                return rest.Length;

            case (byte)'/' when next == '*':
                if (Has(DatabaseTextSyntax.Conditional) && (rest[2..].StartsWith("!"u8) || rest[2..].StartsWith("M!"u8)))
                {
                    return Condition(rest, output);
                }

                if (Has(DatabaseTextSyntax.Conditional) && rest[2..].StartsWith("+"u8) && !IsPlainHint(rest))
                {
                    Refuse(rest);
                    return rest.Length;
                }

                _depth = 1;
                return Comment(rest[..2], Mode.BlockComment, output);

            case (byte)'*' when next == '/' && _isConditional:
                _isConditional = false;
                _isInDoubt = false;
                return Skip(rest[..2], output);

            case (byte)'$' when !Has(DatabaseTextSyntax.Dollar) &&
                (MarkAt(rest) is not null || (rest.Length >= Lookahead && rest[1..Lookahead].IndexOfAnyExcept(PartsOfWord) < 0)):
                // Newer versions of a server take what is between two such marks for text, and older ones do not.
                Refuse();
                return rest.Length;

            case (byte)'$' when Has(DatabaseTextSyntax.Dollar) && (!IsPartOfWord(_previous.Last) || _wordStart == '$' || char.IsAsciiDigit((char)_wordStart)):
                if (MarkAt(rest) is not { } marked)
                {
                    if (rest.Length >= Lookahead && rest[1..Lookahead].IndexOfAnyExcept(PartsOfWord) < 0)
                    {
                        // It may be the longest mark there ever was.
                        Refuse();
                        return rest.Length;
                    }

                    return Take(rest[..1], output);
                }

                if (IsPartOfWord(_previous.Last))
                {
                    // Behind a number it is a mark for some, and for others part of what is before it.
                    Refuse();
                    return rest.Length;
                }

                return Open(marked, Mode.Marked, output);

            case (byte)'\\':
                RefuseCommand(rest);
                return rest.Length;

            default:
                return Take(rest[..1], output);
        }
    }

    private int Quoted(ReadOnlySpan<byte> rest, IBufferWriter<byte> output)
    {
        var quote = _closing[0];
        var end = _escapes ? rest.IndexOfAny(quote, (byte)'\\') : rest.IndexOf(quote);

        if (end < 0)
        {
            return TakeText(rest, output);
        }

        // What follows decides, and at the end of what is here it is not to be seen yet.
        if (end == rest.Length - 1 && end > 0)
        {
            return TakeText(rest[..end], output);
        }

        if (rest[end] == '\\' || (end + 1 < rest.Length && rest[end + 1] == quote))
        {
            return TakeText(rest[..Math.Min(end + 2, rest.Length)], output);
        }

        _mode = Mode.Code;
        TakeText(rest[..end], output);
        Take(rest.Slice(end, 1), output);
        _isAfterEscapes = _escapes && !Has(DatabaseTextSyntax.Backslash);

        return end + 1;
    }

    private int LineComment(ReadOnlySpan<byte> rest, IBufferWriter<byte> output)
    {
        // Where # begins none, a line of a comment also ends where only the first half of a new line is.
        var end = Has(DatabaseTextSyntax.Hash) ? rest.IndexOf((byte)'\n') : rest.IndexOfAny((byte)'\n', (byte)'\r');

        if (end >= 0)
        {
            _mode = Mode.Code;
        }

        var part = end < 0 ? rest : rest[..(end + 1)];
        LookForEnd(part);

        return Give(part, output);
    }

    private int BlockComment(ReadOnlySpan<byte> rest, bool isLast, IBufferWriter<byte> output)
    {
        var at = 0;

        while (rest[at..].IndexOfAny((byte)'*', (byte)'/') is >= 0 and var found && at + found + 1 < rest.Length)
        {
            at += found;

            if (rest[at] == '*' && rest[at + 1] == '/')
            {
                at += 2;

                if (--_depth == 0)
                {
                    _mode = Mode.Code;
                    return Give(rest[..at], output);
                }
            }
            else if (rest[at] == '/' && rest[at + 1] == '*' && Has(DatabaseTextSyntax.Nested))
            {
                _depth++;
                at += 2;
            }
            else
            {
                at++;
            }
        }

        // The last one can be the first half of a mark.
        return Give(isLast ? rest : rest[..Math.Max(at, rest.Length - 1)], output);
    }

    private int Marked(ReadOnlySpan<byte> rest, bool isLast, IBufferWriter<byte> output)
    {
        var end = rest.IndexOf(_closing);

        if (end < 0)
        {
            return TakeText(isLast ? rest : rest[..(rest.Length - _closing.Length + 1)], output);
        }

        _mode = Mode.Code;
        TakeText(rest[..end], output);
        Take(rest.Slice(end, _closing.Length), output);

        // The mark is no part of a word that comes after it.
        _previous = default;

        return end + _closing.Length;
    }

    /// <summary>
    /// The data begins on the next line. The program would come back to what stands on this one after the data, so
    /// nothing may.
    /// </summary>
    private int BeforeData(ReadOnlySpan<byte> rest, bool isLast, IBufferWriter<byte> output)
    {
        var blank = rest.IndexOfAnyExcept(" \t\r"u8);

        if (blank == 0 && rest[0] == '\n')
        {
            _mode = Mode.Data;
            return Data(rest, isLast, output);
        }

        if (blank == 0)
        {
            RefuseCommand(rest);
            return rest.Length;
        }

        return Give(blank < 0 ? rest : rest[..blank], output);
    }

    private int Data(ReadOnlySpan<byte> rest, bool isLast, IBufferWriter<byte> output)
    {
        var end = rest.IndexOf("\n\\."u8);

        if (end < 0)
        {
            return Give(isLast ? rest : rest[..(rest.Length - 3)], output);
        }

        if (rest.Length - end < 5 && !isLast && end > 0)
        {
            return Give(rest[..end], output);
        }

        if (rest[(end + 3)..] is [] or [(byte)'\n', ..] or [(byte)'\r', (byte)'\n', ..])
        {
            _mode = Mode.Code;
        }

        return Give(rest[..(end + 3)], output);
    }

    /// <summary>What ends a statement from here on. The program is told as well.</summary>
    private int NewDelimiter(ReadOnlySpan<byte> rest, IBufferWriter<byte> output)
    {
        var line = LineOf(rest);
        var word = line[9..].Trim(" \t\r\n"u8);

        // The program has rules of its own for what is quoted, long or missing, and for a second word.
        if (word.Length is 0 or > 8 || word.IndexOfAny("'\"`\\ \t\r\f\v\0"u8) >= 0)
        {
            Refuse(line);
            return line.Length;
        }

        _delimiter = word.ToArray();
        _marks = MarksWith(_delimiter);

        return Give(line, output);
    }

    /// <summary>What is after a condition such as <c>/*!80016</c> is carried out by the servers from that version on.</summary>
    private int Condition(ReadOnlySpan<byte> rest, IBufferWriter<byte> output)
    {
        var from = rest.IndexOf((byte)'!') + 1;
        var digits = rest[from..].IndexOfAnyExceptInRange((byte)'0', (byte)'9');
        digits = digits < 0 ? rest.Length - from : digits;

        var isCertain = from == 3 && (digits == 0 || (digits == 5 && int.Parse(rest.Slice(from, 5), CultureInfo.InvariantCulture) < FirstDoubted));

        _isConditional = true;

        if (!isCertain)
        {
            Doubt();
            _isInDoubt = true;
            _hasStar = false;
        }

        return Skip(rest[..(from + digits)], output);
    }

    /// <summary>
    /// Whether what is in <c>/*+ */</c> can be nothing but advice. The program looks for texts and the end of a statement
    /// in it, and the server does not.
    /// </summary>
    private bool IsPlainHint(ReadOnlySpan<byte> rest)
    {
        var end = rest.IndexOf("*/"u8);
        return end >= 0 && rest[3..end].IndexOfAny("'\"`\\;\n/#-"u8) < 0 && rest[3..end].IndexOf(_delimiter) < 0 &&
            !Encoding.ASCII.GetString(rest[3..end]).Contains("DELIMITER", StringComparison.OrdinalIgnoreCase);
    }

    private void Doubt()
    {
        if (!_hasDoubt)
        {
            _hasDoubt = true;
            _sure.Become(_all);
        }
    }

    /// <summary>
    /// Whether the end of a comment stands in a text or a comment of a part that is in doubt. A server that passes over
    /// that part goes on right there, in what looks like a text.
    /// </summary>
    private void LookForEnd(ReadOnlySpan<byte> part)
    {
        if (!_isInDoubt || part.IsEmpty)
        {
            return;
        }

        if ((_hasStar && part[0] == '/') || part.IndexOf("*/"u8) >= 0)
        {
            Refuse();
        }

        _hasStar = part[^1] == '*';
    }

    /// <summary>A command for the program and not for the server. Those that only go to a database are left out.</summary>
    private int CommandLine(ReadOnlySpan<byte> rest, IBufferWriter<byte> output)
    {
        var line = LineOf(rest);

        if (!IsLeftOut(Encoding.UTF8.GetString(line.TrimEnd("\r\n"u8))))
        {
            RefuseCommand(line);
            return line.Length;
        }

        return LeaveLine(rest, output);
    }

    /// <summary>A statement that ends with its line, whatever else ends one.</summary>
    private bool IsLineLeftOut(ReadOnlySpan<byte> rest)
    {
        var line = LineOf(rest[..Math.Min(rest.Length, Lookahead)]);

        return (line[^1] == '\n' || line.Length == rest.Length) && line.IndexOf(_delimiter) < 0 &&
            IsLeftOut(_lines, Encoding.UTF8.GetString(line).Trim());
    }

    private static int LeaveLine(ReadOnlySpan<byte> rest, IBufferWriter<byte> output)
    {
        var line = LineOf(rest);
        GiveLines(line, output);

        return line.Length;
    }

    /// <summary>Whether a line is here to its end. One that never ends is refused.</summary>
    private bool HasLine(ReadOnlySpan<byte> rest, bool isLast)
    {
        if (isLast || rest.Contains((byte)'\n'))
        {
            return true;
        }

        if (rest.Length >= HeadLimit)
        {
            Refuse(rest);
        }

        return false;
    }

    private void RefuseCommand(ReadOnlySpan<byte> rest) => Command = Told(LineOf(rest[..Math.Min(rest.Length, Lookahead)]));

    private void Refuse() => Refuse(_held.WrittenCount > 0 ? _held.WrittenSpan : _all.Head);

    private void Refuse(ReadOnlySpan<byte> statement) => Beyond ??= Told(statement[..Math.Min(statement.Length, Lookahead)]);

    private static string Told(ReadOnlySpan<byte> start)
    {
        var text = string.Join(' ', Encoding.UTF8.GetString(start).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

        return text.Length > ToldLimit ? text[..ToldLimit] + "…" : text;
    }

    private static ReadOnlySpan<byte> LineOf(ReadOnlySpan<byte> rest) =>
        rest.IndexOf((byte)'\n') is >= 0 and var end ? rest[..(end + 1)] : rest;

    private int End(ReadOnlySpan<byte> delimiter, IBufferWriter<byte> output)
    {
        Finish(output);

        // What came before it was left out too.
        if (_statement != Statement.LeftOut)
        {
            output.Write(delimiter);
        }

        _mode = _dataFollows ? Mode.BeforeData : Mode.Code;
        _dataFollows = false;
        _statement = Statement.None;
        _all.Clear();
        _sure.Clear();
        _hasDoubt = _isInDoubt;
        _isAfterEscapes = false;
        _previous = default;
        _wordStart = default;

        return delimiter.Length;
    }

    /// <summary>All of a statement is there.</summary>
    private void Finish(IBufferWriter<byte> output)
    {
        if (_statement is Statement.None or Statement.Held)
        {
            Decide(output);
        }

        if (_statement == Statement.Passed)
        {
            LookAtWords();
        }
    }

    private int Open(ReadOnlySpan<byte> mark, Mode mode, IBufferWriter<byte> output, bool escapes = false)
    {
        _mode = mode;
        _closing = mark.ToArray();
        _escapes = escapes;

        return Take(mark, output);
    }

    private int Comment(ReadOnlySpan<byte> mark, Mode mode, IBufferWriter<byte> output)
    {
        _mode = mode;

        return SkipInHead(mark, output);
    }

    /// <summary>The marks around something conditional: they are part of the statement, and nothing a pattern has to know.</summary>
    private int Skip(ReadOnlySpan<byte> mark, IBufferWriter<byte> output)
    {
        if (_statement == Statement.None)
        {
            _statement = Statement.Held;
        }

        return SkipInHead(mark, output);
    }

    private int SkipInHead(ReadOnlySpan<byte> mark, IBufferWriter<byte> output)
    {
        if (_statement is Statement.Held or Statement.Passed)
        {
            See(" "u8, isText: false);
        }

        _previous = default;
        _wordStart = default;

        return Give(mark, output);
    }

    /// <summary>A part of a statement.</summary>
    private int Take(ReadOnlySpan<byte> part, IBufferWriter<byte> output)
    {
        if (_isAfterEscapes && part.IndexOfAnyExcept(" \t\r\n\f\v"u8) >= 0)
        {
            _isAfterEscapes = false;
        }

        if (Has(DatabaseTextSyntax.Dollar))
        {
            var others = part.LastIndexOfAnyExcept(PartsOfWord);

            if (others == part.Length - 1)
            {
                _wordStart = default;
            }
            else if (others >= 0 || !IsPartOfWord(_previous.Last))
            {
                // Behind a colon it is a variable of the program, whose name ends before the sign.
                _wordStart = (others >= 0 ? part[others] : _previous.Last) == ':' ? (byte)'$' : part[others + 1];
            }
        }

        _previous = part.Length > 1 ? (part[^2], part[^1]) : (_previous.Last, part[0]);

        return Take(part, isText: false, output);
    }

    /// <summary>What is in a text, a name or between marks. The marks themselves are not in it.</summary>
    private int TakeText(ReadOnlySpan<byte> part, IBufferWriter<byte> output)
    {
        LookForEnd(part);

        return Take(part, isText: true, output);
    }

    private int Take(ReadOnlySpan<byte> part, bool isText, IBufferWriter<byte> output)
    {
        if (_statement == Statement.None)
        {
            _statement = Statement.Held;
        }

        See(part, isText);
        Give(part, output);

        if (_statement == Statement.Held && _all.Head.Length >= HeadLimit)
        {
            Decide(output);
        }

        return part.Length;
    }

    private void See(ReadOnlySpan<byte> part, bool isText)
    {
        if (_statement == Statement.LeftOut)
        {
            return;
        }

        _all.Add(part, isText, isHead: _statement == Statement.Held);

        if (_hasDoubt && !_isInDoubt)
        {
            _sure.Add(part, isText, isHead: _statement == Statement.Held);
        }

        if (_statement == Statement.Passed && _all.Words.Length >= HeadLimit)
        {
            LookAtWords();
        }
    }

    /// <summary>Looks for what may stand nowhere in a statement, and forgets the words it has looked at.</summary>
    private void LookAtWords()
    {
        if (_refuse is not null && (_all.HasWord(_refuse) || (_hasDoubt && _sure.HasWord(_refuse))))
        {
            Refuse();
        }

        _all.ForgetWords();
        _sure.ForgetWords();
    }

    /// <summary>Whatever it is, it goes where the statement it is in goes.</summary>
    private int Give(ReadOnlySpan<byte> part, IBufferWriter<byte> output)
    {
        if (_statement == Statement.Held)
        {
            _held.Write(part);

            if (_held.WrittenCount > HeldLimit)
            {
                Refuse();
            }
        }
        else if (_statement != Statement.LeftOut)
        {
            output.Write(part);
        }
        else
        {
            GiveLines(part, output);
        }

        return part.Length;
    }

    /// <summary>Whether the statement is for the chosen database, now that enough of it is there.</summary>
    private void Decide(IBufferWriter<byte> output)
    {
        var text = _all.Text;
        var other = _hasDoubt ? _sure.Text : text;

        if (IsLeftOut(text) || (_hasDoubt && IsLeftOut(other)))
        {
            _statement = Statement.LeftOut;
            GiveLines(_held.WrittenSpan, output);
            _held.ResetWrittenCount();
            return;
        }

        foreach (var way in _hasDoubt ? [text, other] : new[] { text })
        {
            if (Named(_naming, way) is { Length: > 0 } tied)
            {
                Add(_tied, tied);
            }
        }

        _dataFollows = _dataAfter?.IsMatch(text) == true;

        if (!_dataFollows && _refuseStart is not null && (_refuseStart.IsMatch(text) || (_hasDoubt && _refuseStart.IsMatch(other))))
        {
            Refuse();
            return;
        }

        _statement = Statement.Passed;
        Count += text.Length > 0 ? 1 : 0;
        GiveWithoutCut(output);
        _held.ResetWrittenCount();
    }

    /// <summary>Gives on what was held, without the part of it that is about an account.</summary>
    private void GiveWithoutCut(IBufferWriter<byte> output)
    {
        var held = _held.WrittenSpan;

        if (_cut is not null)
        {
            // Every byte is one letter here, so that a place in the text is a place in the file.
            var start = Encoding.Latin1.GetString(held[..Math.Min(held.Length, CutLimit)]);

            if (_cut.Match(start).Groups[DeclaredDatabaseImport.CutGroup] is { Success: true } cut)
            {
                output.Write(held[..cut.Index]);
                GiveLines(held.Slice(cut.Index, cut.Length), output);
                held = held[(cut.Index + cut.Length)..];
            }
        }

        output.Write(held);
    }

    private bool IsLeftOut(string text)
    {
        if (IsLeftOut(_leaveOut, text))
        {
            return true;
        }

        if (Named(_accounts, text) is null)
        {
            return false;
        }

        LeftAccounts = true;

        return true;
    }

    private bool IsLeftOut(Regex? patterns, string text)
    {
        if (Named(patterns, text) is not { } database)
        {
            return false;
        }

        if (database.Length > 0)
        {
            Add(_databases, database);
        }

        return true;
    }

    /// <returns>The database the first pattern that fits found, an empty text when it names none, or null when none fits.</returns>
    private static string? Named(Regex? patterns, string text)
    {
        return patterns?.Match(text) is not { Success: true } match ? null
            : match.Groups[DeclaredDatabaseImport.DatabaseGroup] is { Success: true } name
                ? name.Value.Replace("``", "`", StringComparison.Ordinal).Replace("\"\"", "\"", StringComparison.Ordinal)
                : string.Empty;
    }

    private static void Add(List<string> names, string name)
    {
        if (!names.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            names.Add(name);
        }
    }

    /// <summary>The server names a line when it refuses one, and that has to be the line in the user's file.</summary>
    private static void GiveLines(ReadOnlySpan<byte> part, IBufferWriter<byte> output)
    {
        for (var left = part.Count((byte)'\n'); left > 0; left--)
        {
            output.Write("\n"u8);
        }
    }

    /// <summary>A mark such as <c>$$</c> or <c>$body$</c>, or null where the sign means something else.</summary>
    private static byte[]? MarkAt(ReadOnlySpan<byte> rest)
    {
        var end = rest[1..Math.Min(rest.Length, Lookahead)].IndexOf((byte)'$');

        if (end < 0)
        {
            return null;
        }

        var name = rest.Slice(1, end);

        foreach (var letter in name)
        {
            if (!IsPartOfWord(letter))
            {
                return null;
            }
        }

        return name.Length > 0 && char.IsAsciiDigit((char)name[0]) ? null : rest[..(end + 2)].ToArray();
    }

    private static readonly SearchValues<byte> PartsOfWord = SearchValues.Create(
        [.. Enumerable.Range(0, 256).Select(value => (byte)value).Where(letter =>
            letter >= 0x80 || letter == '_' || letter == '$' || char.IsAsciiLetterOrDigit((char)letter))]);

    private static bool IsPartOfWord(byte letter) => PartsOfWord.Contains(letter);

    private static bool IsWord(ReadOnlySpan<byte> rest, ReadOnlySpan<byte> word) => Ascii.EqualsIgnoreCase(rest[..word.Length], word);

    private static SearchValues<byte> MarksWith(byte[] delimiter) => SearchValues.Create([.. "'\"`-#/*$\\"u8, delimiter[0]]);

    /// <summary>One way to read the statement so far.</summary>
    private sealed class Seen
    {
        private readonly ArrayBufferWriter<byte> _head = new();
        private readonly ArrayBufferWriter<byte> _words = new();

        /// <summary>Its start, with what is in its texts and names.</summary>
        public ReadOnlySpan<byte> Head => _head.WrittenSpan;

        /// <summary>All of it since the last look, without what is in its texts and names.</summary>
        public ReadOnlySpan<byte> Words => _words.WrittenSpan;

        public string Text => Encoding.UTF8.GetString(Head).Trim();

        public void Add(ReadOnlySpan<byte> part, bool isText, bool isHead)
        {
            if (isHead)
            {
                _head.Write(part[..Math.Min(part.Length, HeadLimit - _head.WrittenCount)]);
            }

            if (!isText)
            {
                _words.Write(part);
            }
        }

        public bool HasWord(Regex patterns) => patterns.IsMatch(Encoding.UTF8.GetString(Words).TrimStart());

        public void ForgetWords()
        {
            byte[] kept = [.. Words[^Math.Min(Words.Length, WordsKept)..]];
            _words.ResetWrittenCount();

            // What comes now is not how the statement begins.
            _words.Write("\u0001"u8);
            _words.Write(kept);
        }

        public void Become(Seen other)
        {
            Clear();
            _head.Write(other.Head);
            _words.Write(other.Words);
        }

        public void Clear()
        {
            _head.ResetWrittenCount();
            _words.ResetWrittenCount();
        }
    }
}
