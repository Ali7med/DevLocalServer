using DevServer.Infrastructure.Reports;
using Xunit;

namespace DevServer.Tests.Logging;

/// <summary>What a problem report must not carry to somebody else.</summary>
public sealed class ReportCleanerTests
{
    private const string Known = "q7Hk2!mnW\"x";

    private static readonly ReportCleaner Cleaner = new([Known, "null", "abc"], ["Sam Rivers", "sam"], "SAM-LAPTOP");

    [Theory]
    [InlineData("DB_PASSWORD=hunter2-hunter2", "hunter2")]
    [InlineData("password: hunter2", "hunter2")]
    [InlineData("'password' => 'hunt er2',", "er2")]
    [InlineData("{\"user\":\"a\",\"accessToken\":\"hunter2\",\"n\":1}", "hunter2")]
    [InlineData("{\\\"api_key\\\":\\\"hunter2\\\"}", "hunter2")]
    [InlineData("define('AUTH_KEY', 'hunter2 x');", "hunter2")]
    [InlineData("<db:password>hunter2</db:password>", "hunter2")]
    [InlineData("    [DB_PASSWORD] => hunter2", "hunter2")]
    [InlineData("auth: { user: 'a', pass: 'hunter2' }", "hunter2")]
    [InlineData("SMTP_PASS=hunter2", "hunter2")]
    [InlineData("CREATE USER 'shop'@'%' IDENTIFIED BY 'hunter2'", "hunter2")]
    [InlineData("ALTER USER root IDENTIFIED WITH caching_sha2_password AS 'hunter2'", "hunter2")]
    [InlineData("A temporary password is generated for root@localhost: hunter2", "hunter2")]
    [InlineData("#0 C:\\shop\\db.php(3): PDO->__construct('mysql:host=127.0...', 'root', 'hunter2')", "hunter2")]
    [InlineData("[24-Dec-2026] PHP #12 {closure}(\"hunter2\")", "hunter2")]
    [InlineData("mysqld --password hunter2 --port 3306", "hunter2")]
    [InlineData("tool --api-key=hunter2 --x", "hunter2")]
    [InlineData("Authorization: Digest username=\"a\", response=\"hunter2\"", "hunter2")]
    [InlineData("Set-Cookie: laravel=hunter2; path=/", "hunter2")]
    [InlineData("sent Bearer hunter2hunter2 to it", "hunter2")]
    [InlineData("redis://default:hunter2@127.0.0.1:6379", "hunter2")]
    [InlineData("127.0.0.1 - \"GET /reset?code=hunter2&mail=a HTTP/1.1\" 200", "hunter2")]
    [InlineData("jwt eyJhbGciOi.eyJzdWIi.c2lnbmF0dXJl end", "eyJ")]
    [InlineData("using sk_live_abcdefghijkl1234", "sk_live")]
    [InlineData("found ghp_abcdefghijklmnop1234", "ghp_")]
    [InlineData("key base64:QUJDREVGR0hJSktMTU5PUA==", "QUJDREVG")]
    [InlineData("sig 0a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e", "0a1b2c3d")]
    [InlineData("mail to pat.doe@example.com failed", "pat.doe")]
    [InlineData("it was q7Hk2!mnW\"x again", "q7Hk2")]
    [InlineData("as json \"q7Hk2!mnW\\\"x\"", "q7Hk2")]
    [InlineData("in a link q7Hk2%21mnW%22x", "q7Hk2")]
    [InlineData(@"C:\Users\Sam Rivers\AppData\x.log", "Sam")]
    [InlineData(@"open 'C:\\Users\\sam\\a'", "sam")]
    [InlineData("file:///C:/Users/Sam%20Rivers/a", "Sam")]
    [InlineData(@"D:\Users\other.person\a", "other.person")]
    [InlineData(@"cd C:\Users\other", "other")]
    [InlineData("SAM signed in on sam-laptop", "sam")]
    [InlineData("C:/data/sam-laptop.err", "sam")]
    public void It_is_taken_out(string line, string secret)
    {
        var cleaned = Cleaner.Clean(line);

        Assert.DoesNotContain(secret, cleaned, StringComparison.OrdinalIgnoreCase);
        Assert.Contains('[', cleaned);
    }

    [Theory]
    [InlineData("Access denied for user 'root'@'localhost' (using password: YES)")]
    [InlineData("REDIS_PASSWORD=null")]
    [InlineData("2026-12-24 10:00:00.000 +03:00 [Error] 'C:/x/php-cgi.exe' (process 12) exited with code 3")]
    [InlineData("added vite@5.0.1 in 2s, http://localhost:5173/ and http://shop.localhost:8080/index.php")]
    [InlineData("nginx: [emerg] bind() to 127.0.0.1:80 failed (10013: An attempt was made)")]
    [InlineData(@"C:\Tools\php\8.5.9\ext\php_openssl.dll was not found")]
    [InlineData("the same thing happened to samples")]
    [InlineData("the test passed: 3 of 3, compass: north")]
    [InlineData("#0 C:\\shop\\db.php(3): Shop\\Cart->total(Array, 3)")]
    [InlineData("DevServer_project_0f8fad5b-d9cb-469f-a165-70867728950e_queue")]
    public void What_helps_stays(string line) => Assert.Equal(line, Cleaner.Clean(line));

    [Theory]
    [InlineData("x")]
    [InlineData("-")]
    [InlineData("a-b.c_")]
    [InlineData("<a")]
    [InlineData("eyJ")]
    [InlineData("#1 ")]
    public void A_line_that_is_long_and_has_nothing_in_it_is_no_work(string piece)
    {
        var lines = Enumerable.Repeat(string.Concat(Enumerable.Repeat(piece, 8000 / piece.Length)), 20);
        var clock = System.Diagnostics.Stopwatch.StartNew();

        Assert.Equal(20, Cleaner.Clean(lines).Count());

        // One such line took eight seconds. This is far from what it takes now, on a busy computer too.
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"It took {clock.Elapsed}.");
    }

    [Fact]
    public void A_private_key_goes_from_its_first_line_to_its_last() =>
        Assert.Equal(
            ["before", "[removed]", "after"],
            Cleaner.Clean(["before", "-----BEGIN RSA PRIVATE KEY-----", "MIIEow", "abc", "-----END RSA PRIVATE KEY-----", "after"]));

    [Fact]
    public void The_secrets_of_a_settings_file_are_found_and_its_ordinary_values_are_not()
    {
        const string settings = """
            APP_NAME=Laravel
            APP_KEY=base64:abc/def=
            DB_HOST=127.0.0.1
            DB_PASSWORD="pass word"
            export MAIL_PASS='mp'
            DATABASE_URL=mysql://root:in%2Furl@127.0.0.1:3306/shop
            SOMETHING=a1b2c3d4e5f6a7b8
            APP_URL=http://shop.localhost
            define( 'NONCE_SALT', 'it is salt' );
            define( 'DB_NAME', 'shop' );
            AWS_ACCESS_KEY_ID=
            AWS_SECRET_ACCESS_KEY=after an empty one
            REDIS_PASSWORD=with a note # the one of the test server
            PUSHER_APP_SECRET="quoted # and" # a note
            NOTHING_SECRET= # only a note
            OPEN_SECRET="not closed
            """;

        Assert.Equal(
            ["base64:abc/def=", "pass word", "mp", "in/url", "in%2Furl", "a1b2c3d4e5f6a7b8", "it is salt",
                "after an empty one", "with a note", "quoted # and", "not closed"],
            ReportCleaner.SecretsIn(settings).Where(secret => secret.Length > 0));
    }
}
