using System.Buffers.Binary;
using System.Globalization;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Text;
using DevServer.Core.Abstractions;

namespace DevServer.Infrastructure.Databases;

/// <summary>
/// Gives MongoDB one command and writes what is asked for of its answer, one on each line (CR-110). MongoDB comes without a
/// program that does this, and its shell would be a download of its own for four short commands.
/// </summary>
/// <remarks>
/// It is called like the programs of the other servers, so that everything around it is the same: <c>--host</c>,
/// <c>--port</c>, <c>--database</c>, <c>--command</c> as JSON, <c>--answer</c> as a path into the answer, <c>--username</c>,
/// <c>--authenticationDatabase</c> and <c>--ssl</c>.
/// </remarks>
internal sealed class MongoCommand : IDisposable
{
    public const string Name = "@mongodb";

    /// <summary>The server ended the connection without a word, as one does that wants an encrypted one.</summary>
    public const string HungUp = "The server ended the connection";

    private const int Message = 2013;

    private readonly TcpClient _client = new();
    private Stream _stream = Stream.Null;
    private int _number;

    public void Dispose()
    {
        _stream.Dispose();
        _client.Dispose();
    }

    /// <summary>What the server answered, or why it did not.</summary>
    /// <exception cref="OperationCanceledException">It was stopped.</exception>
    public static async Task<(string? Answer, string? Refusal)> AskAsync(
        IReadOnlyList<string> arguments, string password, CancellationToken cancellationToken)
    {
        string? Said(string name) => arguments.FirstOrDefault(argument => argument.StartsWith($"--{name}=", StringComparison.Ordinal))?[(name.Length + 3)..];

        using var server = new MongoCommand();

        try
        {
            await server.OpenAsync(
                Said("host")!, int.Parse(Said("port")!, NumberStyles.None, CultureInfo.InvariantCulture), arguments.Contains("--ssl"), cancellationToken).ConfigureAwait(false);

            if (Said("username") is { Length: > 0 } user)
            {
                await server.SignInAsync(Said("authenticationDatabase") ?? "admin", user, password, cancellationToken).ConfigureAwait(false);
            }

            var answer = await server.RunAsync(Said("database")!, BsonText.FromJson(Said("command")!), cancellationToken).ConfigureAwait(false);

            return (string.Join('\n', Said("answer") is { } path ? Follow(answer, path.Split('.')) : []), null);
        }
        catch (MongoRefusal refusal)
        {
            return (null, refusal.Message);
        }
        catch (Exception ex) when (ex is EndOfStreamException ||
            (ex as SocketException ?? ex.InnerException as SocketException)?.SocketErrorCode is SocketError.ConnectionReset or SocketError.ConnectionAborted)
        {
            return (null, HungUp);
        }
        catch (Exception ex) when (ex is SocketException or IOException or AuthenticationException or InvalidDataException)
        {
            return (null, (ex.InnerException as SocketException ?? ex).Message);
        }
    }

    /// <summary>The values at the end of a path. A list on the way is gone through.</summary>
    internal static IEnumerable<string> Follow(object? value, ReadOnlyMemory<string> path) => value switch
    {
        List<object?> list => list.SelectMany(item => Follow(item, path)),
        _ when path.Length == 0 => value is null ? [] : [Convert.ToString(value, CultureInfo.InvariantCulture)!],
        Dictionary<string, object?> document => Follow(document.GetValueOrDefault(path.Span[0]), path[1..]),
        _ => [],
    };

    private async Task OpenAsync(string host, int port, bool isEncrypted, CancellationToken cancellationToken)
    {
        await _client.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
        _client.NoDelay = true;
        _stream = _client.GetStream();

        if (isEncrypted)
        {
            // As the other servers' programs do it: encrypted, and whoever it is that answers. Most have a certificate they made themselves.
            var secured = new SslStream(_stream, leaveInnerStreamOpen: false, (_, _, _, _) => true);
            _stream = secured;
            await secured.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = host }, cancellationToken).ConfigureAwait(false);
        }
    }

    // ----- one question and its answer --------------------------------------------------------

    private async Task<Dictionary<string, object?>> RunAsync(
        string database, List<KeyValuePair<string, object?>> command, CancellationToken cancellationToken)
    {
        var document = BsonText.Write([.. command, KeyValuePair.Create<string, object?>("$db", database)]);
        var message = new byte[16 + 4 + 1 + document.Length];
        BinaryPrimitives.WriteInt32LittleEndian(message, message.Length);
        BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(4), ++_number);
        BinaryPrimitives.WriteInt32LittleEndian(message.AsSpan(12), Message);
        document.CopyTo(message, 21);
        await _stream.WriteAsync(message, cancellationToken).ConfigureAwait(false);
        await _stream.FlushAsync(cancellationToken).ConfigureAwait(false);

        var head = new byte[21];
        await _stream.ReadExactlyAsync(head, cancellationToken).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(head);

        if (length is < 26 or > BsonText.Largest || BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(12)) != Message || head[20] != 0)
        {
            throw new InvalidDataException("What answered is no MongoDB, or an older one than 3.6.");
        }

        var body = new byte[length - head.Length];
        await _stream.ReadExactlyAsync(body, cancellationToken).ConfigureAwait(false);
        var answer = BsonText.Read(body);

        if (Convert.ToDouble(answer.GetValueOrDefault("ok") ?? 0, CultureInfo.InvariantCulture) != 1)
        {
            throw new MongoRefusal(answer.GetValueOrDefault("errmsg") as string ?? "The server refused.");
        }

        return Follow(answer, new[] { "writeErrors", "errmsg" }).FirstOrDefault() is { } refused ? throw new MongoRefusal(refused) : answer;
    }

    // ----- who is asking: SCRAM, RFC 5802 -----------------------------------------------------

    private async Task SignInAsync(string database, string user, string password, CancellationToken cancellationToken)
    {
        var hello = await RunAsync(
            "admin", [new("hello", 1), new("saslSupportedMechs", $"{database}.{user}")], cancellationToken).ConfigureAwait(false);

        // An account that is not known is not told apart, and is refused with the newer one.
        var isOld = hello.GetValueOrDefault("saslSupportedMechs") is List<object?> ways && ways.Contains("SCRAM-SHA-1") && !ways.Contains("SCRAM-SHA-256");
        var hash = isOld ? HashAlgorithmName.SHA1 : HashAlgorithmName.SHA256;
        var secret = isOld
            ? Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes($"{user}:mongo:{password}")))
            : password.Normalize(NormalizationForm.FormKC);

        var nonce = Convert.ToBase64String(RandomNumberGenerator.GetBytes(24));
        var first = $"n={user.Replace("=", "=3D", StringComparison.Ordinal).Replace(",", "=2C", StringComparison.Ordinal)},r={nonce}";
        var begun = await RunAsync(
            database,
            [
                new("saslStart", 1), new("mechanism", isOld ? "SCRAM-SHA-1" : "SCRAM-SHA-256"), new("payload", Encoding.UTF8.GetBytes($"n,,{first}")),
                new("options", new List<KeyValuePair<string, object?>> { new("skipEmptyExchange", true) }),
            ],
            cancellationToken).ConfigureAwait(false);

        var said = Encoding.UTF8.GetString((byte[])begun["payload"]!);
        var parts = PartsOf(said);
        var (proof, signature) = Prove(hash, secret, first, said, nonce, parts);
        var ended = await RunAsync(
            database,
            [new("saslContinue", 1), new("conversationId", begun["conversationId"]), new("payload", Encoding.UTF8.GetBytes(proof))],
            cancellationToken).ConfigureAwait(false);

        // Only who knows the password can say this.
        if (PartsOf(Encoding.UTF8.GetString((byte[])ended["payload"]!)).GetValueOrDefault('v') != signature)
        {
            throw new MongoRefusal("What answered does not know this account.");
        }

        if (ended.GetValueOrDefault("done") is not true)
        {
            await RunAsync(
                database, [new("saslContinue", 1), new("conversationId", begun["conversationId"]), new("payload", Array.Empty<byte>())], cancellationToken).ConfigureAwait(false);
        }
    }

    internal static Dictionary<char, string> PartsOf(string said) =>
        said.Split(',').Where(part => part.Length > 1 && part[1] == '=').ToDictionary(part => part[0], part => part[2..]);

    /// <summary>What shows that the password is known, and what the server has to answer to that.</summary>
    internal static (string Proof, string Signature) Prove(
        HashAlgorithmName hash, string password, string first, string said, string nonce, IReadOnlyDictionary<char, string> parts)
    {
        if (!parts.TryGetValue('r', out var both) || !both.StartsWith(nonce, StringComparison.Ordinal) || !parts.TryGetValue('s', out var salt) ||
            !int.TryParse(parts.GetValueOrDefault('i'), NumberStyles.None, CultureInfo.InvariantCulture, out var rounds) || rounds is < 1 or > 10_000_000)
        {
            throw new InvalidDataException("The server does not sign in as it should.");
        }

        byte[] Sign(byte[] key, string text) => CryptographicOperations.HmacData(hash, key, Encoding.UTF8.GetBytes(text));

        var length = hash == HashAlgorithmName.SHA1 ? 20 : 32;
        var salted = Rfc2898DeriveBytes.Pbkdf2(password, Convert.FromBase64String(salt), rounds, hash, length);
        var key = Sign(salted, "Client Key");
        var last = $"c=biws,r={both}";
        var all = $"{first},{said},{last}";
        var signature = Sign(CryptographicOperations.HashData(hash, key), all);
        var proof = key.Zip(signature, (one, other) => (byte)(one ^ other)).ToArray();

        return ($"{last},p={Convert.ToBase64String(proof)}", Convert.ToBase64String(Sign(Sign(salted, "Server Key"), all)));
    }

    /// <summary>What the server itself said no with.</summary>
    private sealed class MongoRefusal(string message) : Exception(message);
}
