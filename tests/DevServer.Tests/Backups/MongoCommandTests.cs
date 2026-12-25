using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using DevServer.Infrastructure.Databases;
using Xunit;

namespace DevServer.Tests.Backups;

/// <summary>What is said to MongoDB and read of it, without one (CR-110). The run with <c>--mongodb</c> asks a real one.</summary>
public sealed class MongoCommandTests
{
    [Fact]
    public void A_command_is_the_same_after_it_was_written_and_read()
    {
        const string Text = """{"insert":"مرحبا","ordered":true,"wait":null,"many":5000000000.5,"documents":[{"a":1,"b":{"c":["x",2]}}]}""";

        var read = BsonText.Read(BsonText.Write(BsonText.FromJson(Text)));

        Assert.Equal(["insert", "ordered", "wait", "many", "documents"], read.Keys);
        Assert.Equal(("مرحبا", true, null, 5000000000.5), (read["insert"], read["ordered"], read["wait"], read["many"]));
        Assert.Equal(["x", "2"], MongoCommand.Follow(read, new[] { "documents", "b", "c" }));
        Assert.Empty(MongoCommand.Follow(read, new[] { "documents", "nothing", "c" }));
    }

    [Theory]
    [InlineData("")]
    [InlineData("05000000")]
    [InlineData("FFFFFF7F00")]
    [InlineData("0A0000000261000500")]
    [InlineData("0C000000106100010000")]
    [InlineData("0700000099610000")]
    public void A_damaged_answer_is_said_to_be_one(string bytes) => Assert.Throws<InvalidDataException>(() => BsonText.Read(Convert.FromHexString(bytes)));

    /// <summary>The examples of RFC 5802 and RFC 7677.</summary>
    [Theory]
    [InlineData(
        "SHA1", "fyko+d2lbbFgONRv9qkxdawL", "r=fyko+d2lbbFgONRv9qkxdawL3rfcNHYJY1ZVvWVs7j,s=QSXCR+Q6sek8bf92,i=4096",
        "v0X8v3Bz2T0CJGbJQyF0X+HI4Ts=", "rmF9pqV8S7suAoZWja4dJRkFsKQ=")]
    [InlineData(
        "SHA256", "rOprNGfwEbeRWgbNEkqO", "r=rOprNGfwEbeRWgbNEkqO%hvYDpWUa2RaTCAfuxFIlj)hNlF$k0,s=W22ZaJ0SNY7soEsUEjb6gQ==,i=4096",
        "dHzbZapWIk4jUhN+Ute9ytag9zjfMHgsqmmiz7AndVQ=", "6rriTRBi23WpRR/wtup+mMhUZUn/dB5nLTJRsjl95G4=")]
    public void The_password_is_shown_to_be_known_as_the_standard_says(string hash, string nonce, string said, string proof, string signature)
    {
        var shown = MongoCommand.Prove(new HashAlgorithmName(hash), "pencil", $"n=user,r={nonce}", said, nonce, MongoCommand.PartsOf(said));

        Assert.EndsWith($",p={proof}", shown.Proof, StringComparison.Ordinal);
        Assert.Equal(signature, shown.Signature);
        Assert.Throws<InvalidDataException>(() => MongoCommand.Prove(new HashAlgorithmName(hash), "pencil", "n=user", said, "another", MongoCommand.PartsOf(said)));
    }

    [Theory]
    [InlineData("", MongoCommand.HungUp)]
    [InlineData("HTTP/1.1 400 Bad Request\r\nConnection: close\r\n\r\nThis is a web server", "no MongoDB")]
    public async Task Something_else_that_answers_is_told_apart(string answer, string said)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var answering = Task.Run(async () =>
        {
            using var client = await listener.AcceptTcpClientAsync();
            var stream = client.GetStream();
            await stream.ReadAtLeastAsync(new byte[64], 21);
            await stream.WriteAsync(Encoding.ASCII.GetBytes(answer));
            client.Client.Shutdown(SocketShutdown.Send);

            try
            {
                await stream.CopyToAsync(Stream.Null);
            }
            catch (IOException)
            {
                // Whoever asked hung up without reading everything.
            }
        });

        var (value, refusal) = await MongoCommand.AskAsync(
            ["--host=127.0.0.1", $"--port={((IPEndPoint)listener.LocalEndpoint).Port}", "--database=admin", "--command={\"ping\":1}"], string.Empty, CancellationToken.None);

        Assert.Null(value);
        Assert.Contains(said, refusal, StringComparison.Ordinal);
        await answering;
    }

    [Fact]
    public async Task A_password_can_be_read_like_a_file_as_often_as_somebody_wants_and_only_while_it_is_needed()
    {
        string path;

        await using (var secret = new SecretPipe("p \"w\" \\ سر"))
        {
            path = secret.Path;
            Assert.Equal("password: \"p \\\"w\\\" \\\\ سر\"\n", await File.ReadAllTextAsync(path));
            Assert.Equal(await File.ReadAllTextAsync(path), await File.ReadAllTextAsync(path));
        }

        Assert.ThrowsAny<IOException>(() => File.ReadAllText(path));
    }

    [Fact]
    public async Task An_archive_says_which_databases_are_in_it()
    {
        static byte[] About(string database) => BsonText.Write([new("db", database), new("collection", "notes"), new("size", 1)]);
        byte[] archive = [.. BsonText.Write([new("server_version", "8")]), .. About("admin"), .. About("shop"), .. About("shop"), .. About("blog"), 0xFF, 0xFF, 0xFF, 0xFF, 1, 2];

        Assert.Equal(["shop", "blog"], await MongoArchive.DatabasesInAsync(new MemoryStream(archive), CancellationToken.None));
        Assert.True(MongoArchive.Begins([0x6D, 0xE2, 0x99, 0x81, 0]));
        Assert.False(MongoArchive.Begins("CREATE"u8));
        await Assert.ThrowsAsync<EndOfStreamException>(() => MongoArchive.DatabasesInAsync(new MemoryStream(archive[..40]), CancellationToken.None));
    }
}
