using DevServer.Core.Capabilities;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>Which of the lines a server wrote is its reason, and how much of it a person needs.</summary>
public sealed class LastWordsTests
{
    private const string Host = "2026-12-24 07:00:00.123 +03:00";

    /// <summary>What each kind of server writes when it cannot start, between what its host writes.</summary>
    public static TheoryData<string, string[]> Servers => new()
    {
        {
            "unknown variable 'max_conections=200'.",
            [
                "2026-12-24T04:00:00.100000Z 0 [System] [MY-015015] [Server] MySQL Server - start.",
                "2026-12-24T04:00:00.123456Z 0 [Warning] [MY-000081] [Server] option 'x': unknown value adjusted.",
                "2026-12-24T04:00:00.223456Z 0 [ERROR] [MY-000067] [Server] unknown variable 'max_conections=200'.",
                "2026-12-24T04:00:00.224456Z 0 [ERROR] [MY-010119] [Server] Aborting",
                "2026-12-24T04:00:01.224456Z 0 [System] [MY-010910] [Server] mysqld.exe: Shutdown complete (mysqld 8.4.11)  MySQL Community Server - GPL.",
            ]
        },
        {
            "unknown variable 'max_conections=200'",
            [
                @"2026-12-24  7:00:00 0 [ERROR] C:\Users\me\DevServer\mariadb\bin\mariadbd.exe: unknown variable 'max_conections=200'",
                "2026-12-24  7:00:00 0 [ERROR] Aborting",
            ]
        },
        {
            "LOG: unrecognized configuration parameter \"max_conections\" in file \"postgresql.conf\" line 40",
            [
                "2026-12-24 07:00:00.123 +03 [1234] LOG:  unrecognized configuration parameter \"max_conections\" in file \"C:/data/postgresql/postgresql.conf\" line 40",
                "2026-12-24 07:00:00.124 +03 [1234] FATAL:  configuration file \"C:/data/postgresql/postgresql.conf\" contains errors",
            ]
        },
        {
            "nginx: [emerg] unknown directive \"foo\" in nginx.conf:12",
            [@"nginx: [emerg] unknown directive ""foo"" in C:\Users\me\packages\nginx\1.31.3/conf/nginx.conf:12"]
        },
        {
            "AH00526: Syntax error on line 5 of httpd.conf: Invalid command 'Foo', perhaps misspelled or defined by a module not included in the server configuration",
            [
                "AH00526: Syntax error on line 5 of C:/packages/apache/conf/httpd.conf:",
                "Invalid command 'Foo', perhaps misspelled or defined by a module not included in the server configuration",
            ]
        },
        {
            "Error parsing YAML config file: yaml-cpp: error at line 24, column 1: illegal map value",
            ["Error parsing YAML config file: yaml-cpp: error at line 24, column 1: illegal map value", "try 'mongod --help' for more information"]
        },
        {
            "DBException in initAndListen, terminating: Location28596: Unable to determine status of lock file",
            [
                """{"t":{"$date":"2026-12-24T07:00:00.123+03:00"},"s":"I","c":"CONTROL","id":1,"ctx":"-","msg":"Automatically disabling failed things"}""",
                """{"t":{"$date":"2026-12-24T07:00:00.223+03:00"},"s":"E","c":"CONTROL","id":20557,"ctx":"initandlisten","msg":"DBException in initAndListen, terminating","attr":{"error":"Location28596: Unable to determine status of lock file"}}""",
            ]
        },
        {
            "volume is not writable",
            ["""{"timestamp":"2026-12-24T04:00:00Z","level":"ERROR","fields":{"message":"volume is not writable"},"target":"store"}"""]
        },

        // Nothing that looks like a complaint: what it said last, as long as that is a sentence.
        { "Opening the store in the data folder", ["Welcome to the store", "Opening the store in the data folder", "done", ""] },
    };

    [Theory]
    [MemberData(nameof(Servers))]
    public void The_reason_is_found_among_what_else_was_written(string expected, string[] said) => Assert.Equal(expected, LastWords.Of(
    [
        $"{Host} [Information] Started 'x.exe' as process 12 in 'y'.",
        .. said,
        $"{Host} [Error] 'x.exe' (process 12) exited with code 1 without being asked to. Its last error output was: {string.Join(" / ", said)}",
        $"{Host} [Information] Application is shutting down...",
    ]));

    [Fact]
    public void A_server_that_said_nothing_is_not_given_the_words_of_its_host() => Assert.Null(LastWords.Of(
    [
        $"{Host} [Critical] This service did not start. 'x.exe' exited with code 3 within 250 ms of being started, so it never ran. Its last error output was: (it wrote nothing to its error output)",
    ]));

    [Fact]
    public void One_that_could_not_even_be_begun_has_the_reason_of_Windows() => Assert.Equal(
        "The system cannot find the file specified.",
        LastWords.Of([$@"{Host} [Critical] This service did not start. An error occurred trying to start process 'C:\x\y.exe' with working directory 'C:\x'. The system cannot find the file specified."]));

    /// <summary>A server repeats the setting it does not know, and that can be a password whose name was mistyped.</summary>
    [Theory]
    [InlineData("error: unknown variable 'pasword=my cat's name 7'.", "error: unknown variable 'pasword=***'.")]
    [InlineData("error: unknown setting admin_password: \"hunter2\" at line 3", "error: unknown setting admin_password: *** at line 3")]
    [InlineData("error: invalid argument --master-key abcdef0123", "error: invalid argument --master-key ***")]
    [InlineData("Fatal: cannot reach postgres://root:hunter2@localhost:5432/shop", "Fatal: cannot reach postgres://***@localhost:5432/shop")]
    [InlineData("error: Access denied for user 'root'@'localhost' (using password: YES)", "error: Access denied for user 'root'@'localhost' (using password: YES)")]
    [InlineData("error: password authentication failed for user 'root'", "error: password authentication failed for user 'root'")]
    [InlineData("error: syntax error, unexpected token '='", "error: syntax error, unexpected token '='")]
    [InlineData("error: the check has not passed: 3", "error: the check has not passed: 3")]
    public void A_password_is_not_repeated(string said, string expected) => Assert.Equal(expected, LastWords.Of([said]));

    /// <summary>Only the folder of a file goes, and never the words after it.</summary>
    [Theory]
    [InlineData(@"error: C:\Users\my name\php.ini could not be read and/or written", "error: php.ini could not be read and/or written")]
    [InlineData(@"error: file 'C:\data\ibdata1' (errno 13 / denied)", "error: file 'ibdata1' (errno 13 / denied)")]
    public void What_stands_behind_a_path_stays(string said, string expected) => Assert.Equal(expected, LastWords.Of([said]));

    [Fact]
    public void A_line_that_calls_itself_an_error_is_one_whatever_else_is_in_it() =>
        Assert.Equal("Cannot open the debug log", LastWords.Of(["starting up now", "2026-12-24T04:00:00Z 0 [ERROR] Cannot open the debug log", "[warning] cannot do more"]));

    [Theory]
    [InlineData("Server started, ready to accept connections")]
    [InlineData("Listening on port 80")]
    [InlineData("Shutting down the server")]
    public void That_it_was_ready_is_not_called_the_reason(string said) => Assert.Null(LastWords.Of(["Welcome to the store", said]));

    [Fact]
    public void It_fits_beside_a_button()
    {
        var said = LastWords.Of([$"error: {new string('x', 50)} {new string('y', 1000)}"]);

        Assert.Equal(LastWords.MostLetters + 1, said!.Length);
        Assert.EndsWith("…", said, StringComparison.Ordinal);
    }

    [Fact]
    public void Colours_and_marks_of_direction_are_left_out() =>
        Assert.Equal("error: the port", LastWords.Of(["\u001b[31merror:\u001b[0m\tthe\u200F port"]));

    [Fact]
    public void Of_a_log_that_is_added_to_only_this_attempt_counts()
    {
        var began = LastWords.Began([$"{Host} [Information] Started"]);
        Assert.Equal(new DateTimeOffset(2026, 12, 24, 7, 0, 0, 123, TimeSpan.FromHours(3)), began);

        var local = began!.Value.ToLocalTime();
        string[] log =
        [
            $"[{local.AddHours(-1).ToString("ddd MMM dd HH:mm:ss.ffffff yyyy", System.Globalization.CultureInfo.InvariantCulture)}] [core:error] [pid 1:tid 2] yesterday's error",
            "  and more about it",
            $"[{local.ToString("ddd MMM dd HH:mm:ss.ffffff yyyy", System.Globalization.CultureInfo.InvariantCulture)}] [core:error] [pid 1:tid 2] today's error",
            "  and more about that",
        ];

        Assert.Equal(log[2..], LastWords.Since(log, began.Value));
        Assert.Equal("today's error", LastWords.Complaint(LastWords.Since(log, began.Value)));
        Assert.Equal(2, LastWords.Since([$"{local:yyyy/MM/dd HH:mm:ss} [emerg] 12#34: a", "b"], began.Value).Count);
        Assert.Empty(LastWords.Since([$"{local.AddSeconds(-5):yyyy/MM/dd HH:mm:ss} [emerg] 12#34: a", "b"], began.Value));
    }
}
