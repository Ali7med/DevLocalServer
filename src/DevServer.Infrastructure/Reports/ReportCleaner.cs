using System.Text;
using System.Text.RegularExpressions;

namespace DevServer.Infrastructure.Reports;

/// <summary>
/// Takes out of a text what is nobody else's business: secrets, and who the user is.
/// </summary>
/// <remarks>
/// <para>
/// Two ways, because neither is enough alone. The secrets this computer knows are taken out wherever they stand.
/// Whatever looks like a secret is taken out too: a log holds what other programs wrote, and theirs are not known here.
/// </para>
/// <para>
/// When in doubt it is taken out. A line that lost too much can be asked for; a password that was handed on cannot be
/// taken back. That a password was wrong, or that none was used, is not a secret and is what help needs, so words
/// such as <c>YES</c> and <c>null</c> stay.
/// </para>
/// </remarks>
internal sealed partial class ReportCleaner
{
    internal const string Removed = "[removed]";

    internal const string User = "[user]";

    private const string Computer = "[computer]";

    /// <summary>Shorter than this, a value is as likely to be an ordinary word.</summary>
    private const int LeastSecret = 4;

    /// <summary>What a setting says when it has no value.</summary>
    private static readonly string[] Empty = ["null", "true", "false", "none", "yes", "no"];

    private readonly (string Text, string Instead)[] _known;
    private readonly Regex[] _names;
    private readonly string _computer;

    /// <param name="secrets">What is known to be secret on this computer.</param>
    /// <param name="users">The names the user goes by.</param>
    /// <param name="computer">The name of the computer, which often holds the user's.</param>
    public ReportCleaner(IEnumerable<string> secrets, IEnumerable<string> users, string computer)
    {
        // The longest first, or a short one inside a long one would leave the rest of it.
        _known =
        [
            .. secrets
                .Where(IsWorthHiding)
                .SelectMany(secret => new[] { secret, Uri.EscapeDataString(secret), secret.Replace("\\", "\\\\").Replace("\"", "\\\"") })
                .Distinct(StringComparer.Ordinal)
                .OrderByDescending(secret => secret.Length)
                .Select(secret => (secret, Removed)),
        ];
        _names =
        [
            .. users
                .Where(name => name.Trim().Length > 2)
                .SelectMany(name => new[] { name, Uri.EscapeDataString(name) })
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderByDescending(name => name.Length)
                .Select(Word),
        ];
        _computer = computer.Trim();
    }

    private static bool IsWorthHiding(string value) =>
        value.Trim().Length >= LeastSecret && !Empty.Contains(value.Trim(), StringComparer.OrdinalIgnoreCase);

    private static Regex Word(string name) =>
        new($@"(?<![\p{{L}}\p{{N}}]){Regex.Escape(name)}(?![\p{{L}}\p{{N}}])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The same lines without what does not belong to others.</summary>
    public IEnumerable<string> Clean(IEnumerable<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var isInKey = false;

        foreach (var line in lines)
        {
            // A private key is many lines, and only the first and the last say what they are.
            if (isInKey || KeyBegins().IsMatch(line))
            {
                if (!isInKey)
                {
                    yield return Removed;
                }

                isInKey = !KeyEnds().IsMatch(line);
                continue;
            }

            yield return Clean(line);
        }
    }

    /// <summary>One line.</summary>
    public string Clean(string line)
    {
        ArgumentNullException.ThrowIfNull(line);

        var text = new StringBuilder(line);

        foreach (var (secret, instead) in _known)
        {
            text.Replace(secret, instead);
        }

        var cleaned = text.ToString();
        cleaned = Header().Replace(cleaned, $"$1{Removed}");
        cleaned = Scheme().Replace(cleaned, $"$1 {Removed}");
        cleaned = Element().Replace(cleaned, $"$1{Removed}$3");
        cleaned = Named().Replace(cleaned, $"$1{Removed}");
        cleaned = Option().Replace(cleaned, $"$1{Removed}");
        cleaned = Statement().Replace(cleaned, $"$1{Removed}");
        cleaned = Frame().Replace(cleaned, $"$1$2{Removed}$2");
        cleaned = Login().Replace(cleaned, $"://{Removed}@");
        cleaned = Query().Replace(cleaned, $"?{Removed}");
        cleaned = Token().Replace(cleaned, Removed);
        cleaned = Mail().Replace(cleaned, "[email]");
        cleaned = Profile().Replace(cleaned, $"$1{User}");

        foreach (var name in _names)
        {
            cleaned = name.Replace(cleaned, User);
        }

        return _computer.Length > 2 ? Word(_computer).Replace(cleaned, Computer) : cleaned;
    }

    /// <summary>
    /// The values of a settings file that must not be seen: those whose name says so, the password in an address, and
    /// those that look made by chance.
    /// </summary>
    public static IEnumerable<string> SecretsIn(string settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        foreach (Match found in Setting().Matches(settings))
        {
            var value = found.Groups["literal"] is { Success: true } literal ? literal.Value : Plain(found.Groups["value"].Value);

            if (Address().Match(value) is { Success: true } address)
            {
                yield return Uri.UnescapeDataString(address.Groups[1].Value);
                yield return address.Groups[1].Value;
            }

            if (SecretName().IsMatch(found.Groups["name"].Value) || LooksRandom(value))
            {
                yield return value;
            }
        }
    }

    /// <summary>The value as the program reads it: without its quotes, and without the note that may follow it.</summary>
    private static string Plain(string value) => Quoted().Match(value) switch
    {
        { Success: true } quoted when quoted.Groups["double"].Success => quoted.Groups["double"].Value.Replace("\\\"", "\""),
        { Success: true } quoted => quoted.Groups["single"].Value,
        _ => Note().Replace(value, string.Empty).Trim().Trim('"', '\''),
    };

    private static bool LooksRandom(string value) =>
        value.Length >= 16 && value.Any(char.IsAsciiDigit) && value.Any(char.IsAsciiLetter) &&
        !value.AsSpan().ContainsAny(' ', '/', '\\') && !value.Contains("${", StringComparison.Ordinal);

    // What a name says when its value is secret.
    private const string Names =
        @"(?:passw(?:or)?d|passphrase|(?:(?<![a-z])pass|(?-i:Pass))(?![a-z])|pwd|secret|token|credential|authorization|cookie|session[_-]?id|salt|(?:api|app|access|private|master|auth|nonce|in|encryption)[_-]?key)";

    // What stands where the secret would, and is none.
    private const string Harmless = @"(?!(?:YES|NO|null|true|false|none)(?:[\s""',;)\]}]|$))";

    private const string Value = @"(?:\\""(?:(?!\\"").)*(?:\\"")?|""(?:\\.|[^""\\])*""?|'(?:\\.|[^'\\])*'?|[^\s""',;&)}\]]+)";

    [GeneratedRegex(@"((?:Proxy-)?Authorization\s*[:=]\s*|(?:Set-)?Cookie\s*:\s*).+$", RegexOptions.IgnoreCase)]
    private static partial Regex Header();

    [GeneratedRegex(@"\b(Bearer|Basic)\s+[A-Za-z0-9._~+/=-]{8,}", RegexOptions.IgnoreCase)]
    private static partial Regex Scheme();

    [GeneratedRegex(@"(<([\w:.-]{0,60}" + Names + @"[\w:.-]*)>)[^<]+(</)", RegexOptions.IgnoreCase)]
    private static partial Regex Element();

    /// <summary>Also as a page prints it: <c>[password] => x</c>, and <c>[password:protected] => x</c> of an object.</summary>
    /// <remarks>
    /// What stands before the word is not looked for: a line without any spaces, as a packed file has them, was
    /// gone through again from each of its letters and took seconds.
    /// </remarks>
    [GeneratedRegex(@"(" + Names + @"[\w.-]*(?:\\?[""'])?(?:(?::[\w\\]+)*\])?(?:\s*(?:=>|[:=,])\s*))" + Harmless + Value, RegexOptions.IgnoreCase)]
    private static partial Regex Named();

    [GeneratedRegex(@"((?<![\w-])--?[\w-]{0,60}" + Names + @"[\w-]*\s+)" + Harmless + @"(?!-)" + Value, RegexOptions.IgnoreCase)]
    private static partial Regex Option();

    /// <summary>What a database is told, and what it says of the password it made up.</summary>
    [GeneratedRegex(@"(\bIDENTIFIED\s+(?:BY|WITH\s+\S+\s+(?:AS|BY|USING))\s+(?:PASSWORD\s+)?|\bpassword\s+(?:is|was)\b[^:]*:\s*)" + Value, RegexOptions.IgnoreCase)]
    private static partial Regex Statement();

    /// <summary>
    /// The texts a function was called with, in the list of calls after an error. The user and the password of a
    /// database are among them, and nothing there says which is which.
    /// </summary>
    [GeneratedRegex(@"(#\d+\s[^'""]*)(['""])(?:.*\2|.*$)")]
    private static partial Regex Frame();

    [GeneratedRegex(@"://[^/\s""'@]+@")]
    private static partial Regex Login();

    /// <summary>What was asked for after the "?". A page puts names, addresses and keys there.</summary>
    [GeneratedRegex(@"(?<=[\w/.%=-])\?[^\s""'<>]+")]
    private static partial Regex Query();

    /// <summary>Keys of well-known services, signed tokens, and anything long that no person would have written, except the names this application gives its services.</summary>
    [GeneratedRegex(
        @"eyJ[\w-]+\.[\w-]+(?:\.[\w-]*)?|\b(?:gh[pousr]_|github_pat_|glpat-|xox[abeprs]-|[srp]k_(?:live|test)_|sk-|AKIA|ASIA|AIza)[\w-]{12,}|" +
        @"base64:[A-Za-z0-9+/=_-]{16,}|(?<![\w/\\.-])(?!DevServer_)(?=[A-Za-z0-9+/_-]*[0-9])(?=[A-Za-z0-9+/_-]*[A-Za-z])[A-Za-z0-9+/_-]{40,}={0,2}(?![\w/\\.-])")]
    private static partial Regex Token();

    [GeneratedRegex(@"(?<![\w.+-])[\w.+-]+@[\w-]+(?:\.[\w-]+)*\.[A-Za-z]{2,}\b")]
    private static partial Regex Mail();

    /// <summary>The folder of any user, also of another one than who is signed in. A name may have spaces in it.</summary>
    [GeneratedRegex(@"([\\/]Users[\\/]+)(?:[^\\/:*?""<>|\r\n]{1,64}(?=[\\/])|[^\\/\s:*?""'<>|,;)]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Profile();

    [GeneratedRegex("-----BEGIN [A-Z ]*PRIVATE KEY")]
    private static partial Regex KeyBegins();

    [GeneratedRegex("-----END [A-Z ]*PRIVATE KEY")]
    private static partial Regex KeyEnds();

    /// <summary>One line of an .env file, or one <c>define('NAME', 'value')</c>. Never the next line: many a password is empty.</summary>
    [GeneratedRegex(@"^[ \t]*(?:export[ \t]+)?(?<name>[\w.]+)[ \t]*=(?<value>[^\r\n]*)|define\(\s*['""](?<name>\w+)['""]\s*,\s*['""](?<literal>[^\r\n]*?)['""]\s*\)", RegexOptions.Multiline)]
    private static partial Regex Setting();

    [GeneratedRegex(@"^\s*(?:""(?<double>(?:\\.|[^""\\])*)""|'(?<single>[^']*)')")]
    private static partial Regex Quoted();

    [GeneratedRegex(@"\s#.*$")]
    private static partial Regex Note();

    [GeneratedRegex(@"^[\w+.-]+://[^:/\s@]*:([^@/\s]+)@")]
    private static partial Regex Address();

    [GeneratedRegex(Names + "|key$", RegexOptions.IgnoreCase)]
    private static partial Regex SecretName();
}
