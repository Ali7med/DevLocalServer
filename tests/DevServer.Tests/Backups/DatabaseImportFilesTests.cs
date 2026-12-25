using System.Buffers;
using System.IO.Compression;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Databases;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Backups;

/// <summary>What of a file from elsewhere reaches the server, read with what the shipped declarations say.</summary>
public sealed class DatabaseImportFilesTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly DatabaseCommands _commands = new(NullLogger<DatabaseCommands>.Instance);

    public void Dispose() => _directory.Dispose();

    /// <summary>The rules of a shipped server, and a program that writes what it is given to a file.</summary>
    internal static DeclaredDatabaseImport RulesOf(string package) =>
        ShippedDeclarations.Catalog.Declarations.Single(declaration => declaration.Id.Value == package)
            .Databases!.Import!.For(new DatabaseCommand("none.exe", []));

    /// <summary>Reads a text in pieces of a size, so that every mark is cut in two somewhere.</summary>
    private static (string Text, DatabaseTextFilter Filter) Pass(string package, string text, int piece = int.MaxValue)
    {
        var filter = new DatabaseTextFilter(RulesOf(package));
        var output = new ArrayBufferWriter<byte>();
        var input = Encoding.UTF8.GetBytes(text);
        var from = 0;

        for (var to = Math.Min(piece, input.Length); ; to = Math.Min(to + piece, input.Length))
        {
            from += filter.Read(input.AsSpan(from..to), to == input.Length, output);

            if (to == input.Length || filter.IsRefused)
            {
                return (Encoding.UTF8.GetString(output.WrittenSpan), filter);
            }
        }
    }

    private const string FromPhpMyAdmin = """
        -- phpMyAdmin SQL Dump
        --
        SET SQL_MODE = "NO_AUTO_VALUE_ON_ZERO";
        START TRANSACTION;
        /*!40101 SET NAMES utf8mb4 */;

        --
        -- Database: `client_shop`
        --
        CREATE DATABASE IF NOT EXISTS `client_shop` DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_general_ci;
        USE `client_shop`;

        CREATE TABLE `notes` (`id` int(11) NOT NULL, `body` text) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4;
        INSERT INTO `notes` (`id`, `body`) VALUES
        (1, 'It''s here;\r\nUSE `other`; \\'),
        (2, 'مرحبا; "quoted" `ticked` -- no comment /* nor this');
        DELIMITER $$
        CREATE DEFINER=`root`@`localhost` PROCEDURE `make` ()  BEGIN -- it's a comment;
          SELECT 1; # and so's this
        END$$
        DELIMITER ;
        COMMIT;

        """;

    private const string FromADumper = """
        -- MySQL dump 10.13  Distrib 8.4.13, for Win64 (x86_64)
        /*!40101 SET @OLD_CHARACTER_SET_CLIENT=@@CHARACTER_SET_CLIENT */;
        SET @MYSQLDUMP_TEMP_LOG_BIN = @@SESSION.SQL_LOG_BIN;
        SET @@SESSION.SQL_LOG_BIN= 0;

        SET @@GLOBAL.GTID_PURGED=/*!80000 '+'*/ '3e11fa47-71ca-11e1-9e33-c80aa9429562:1-5';

        /*!40000 DROP DATABASE IF EXISTS `client-shop`*/;

        CREATE DATABASE /*!32312 IF NOT EXISTS*/ `client-shop` /*!40100 DEFAULT CHARACTER SET utf8mb4 COLLATE utf8mb4_0900_ai_ci */ /*!80016 DEFAULT ENCRYPTION='N' */;

        USE `client-shop`;
        INSERT INTO `notes` VALUES (1,'a\'b;\nDROP DATABASE x;');
        ALTER DATABASE `client-shop` CHARACTER SET latin1 COLLATE latin1_swedish_ci ;
        DELIMITER ;;
        /*!50003 CREATE*/ /*!50017 DEFINER=`root`@`%`*/ /*!50003 TRIGGER `t` BEFORE INSERT ON `notes` FOR EACH ROW BEGIN SET NEW.id = 1; END */;;
        DELIMITER ;
        /*!50001 CREATE ALGORITHM=UNDEFINED */
        /*!50013 DEFINER=`root`@`%` SQL SECURITY DEFINER */
        /*!50001 VIEW `v` AS select `notes`.`id` AS `id`,'*/' AS `x` from `notes` */;
        -- Dump completed

        """;

    private const string FromPostgres = """
        --
        -- PostgreSQL database dump
        --
        \restrict 8fUq0aKx1

        SET statement_timeout = 0;
        SET transaction_timeout = 0;
        SET client_encoding = 'UTF8';
        DROP DATABASE IF EXISTS "client shop";
        CREATE DATABASE "client shop" WITH TEMPLATE = template0 ENCODING = 'UTF8' LOCALE_PROVIDER = libc LOCALE = 'C';
        ALTER DATABASE "client shop" OWNER TO shopkeeper;
        \connect -reuse-previous=on "dbname='client shop'"
        CREATE FUNCTION public.say() RETURNS text LANGUAGE plpgsql AS $_$ BEGIN RETURN 'a;$$'; -- it's
        END; $_$;
        ALTER FUNCTION public.say() OWNER TO shopkeeper;
        CREATE TABLE public.notes (id integer, body text DEFAULT E'it\'s; '::text, "odd;name" text);
        ALTER TABLE public.notes OWNER TO "shop keeper";
        COPY public.notes (id, body) FROM stdin;
        1	DROP DATABASE x; it's "one
        2	\\. \N
        \.
        /* a /* nested */ ; comment's */
        INSERT INTO public.notes VALUES (3, 'a \', 'two
        \connect other
        lines');
        GRANT ALL ON TABLE public.notes TO shopkeeper;
        \unrestrict 8fUq0aKx1

        """;

    [Theory]
    [InlineData("mysql", FromPhpMyAdmin, "client_shop", new[] { "CREATE DATABASE", "USE `client_shop`" })]
    [InlineData("mariadb", FromPhpMyAdmin, "client_shop", new[] { "CREATE DATABASE", "USE `client_shop`" })]
    [InlineData("mysql", FromADumper, "client-shop", new[] { "DROP DATABASE IF", "CREATE DATABASE", "USE ", "ALTER DATABASE", "GTID_PURGED" })]
    [InlineData("postgresql", FromPostgres, "client shop", new[] { "DATABASE IF", "CREATE DATABASE", "OWNER TO", @"\connect -", "GRANT", "restrict", "_timeout" })]
    public void Only_what_is_not_for_one_database_is_left_out(string package, string dump, string database, string[] gone)
    {
        dump = dump.ReplaceLineEndings("\n");

        // Line for line: what is left out leaves its line, so the server's "at line 12" is line 12 of the user's file.
        // Of the accounts that made something, none has to be known here.
        var expected = string.Join('\n', dump.Split('\n').Select(line => gone.Any(start => line.Contains(start, StringComparison.Ordinal)) ? string.Empty : line))
            .Replace("DEFINER=`root`@`localhost`", string.Empty, StringComparison.Ordinal)
            .Replace("DEFINER=`root`@`%`", string.Empty, StringComparison.Ordinal);

        foreach (var piece in new[] { int.MaxValue, 257, 300, 1000 })
        {
            var (text, filter) = Pass(package, dump, piece);

            Assert.Equal(expected, text);
            Assert.Equal([database], filter.Databases);
            Assert.Empty(filter.Tied);
            Assert.False(filter.IsOpen);
            Assert.False(filter.IsRefused);
            Assert.Equal(package == "postgresql", filter.LeftAccounts);
        }
    }

    /// <summary>Each of these was carried out by a real server or its program when it went through.</summary>
    [Theory]
    [InlineData("SELECT 1; /*!99999 ' */ DROP DATABASE other; /* ' */;")]
    [InlineData("SELECT 1; /*!99999 # */ DROP DATABASE other;\n*/;")]
    [InlineData("SELECT 1; /*!80000 a /* b */ ; DROP DATABASE other; */")]
    [InlineData("SELECT 1; /*+ ' */ DROP DATABASE other; /* ' */")]
    [InlineData("DELIMITER $$\nSELECT 1; DROP DATABASE other$$")]
    [InlineData("DELIMITER $$\nSELECT 1; USE other$$")]
    [InlineData("DELIMITER $$\nCREATE PROCEDURE p() BEGIN SELECT 1; END; DROP DATABASE other$$")]
    [InlineData("DELIMITER $$\nCREATE PROCEDURE p() BEGIN DROP DATABASE other; END$$")]
    [InlineData("\fDELIMITER $$\nDROP DATABASE other$$\nDELIMITER ;")]
    [InlineData("SELECT $$ ' $$; DROP DATABASE other; -- ';")]
    [InlineData("SELECT $a$ ' $a$; DROP DATABASE other; -- ';")]
    [InlineData("DELIMITERx' ;\nDROP DATABASE other;\n';")]
    [InlineData("DELIMITER'//\nSELECT 1//DROP DATABASE other//'")]
    [InlineData("SELECT aDELIMITER $$\nDROP DATABASE other$$")]
    [InlineData("SELECT 1 DELIMITER $$\nDROP DATABASE other$$")]
    [InlineData("DELIMITER '$$'\nSELECT 1$$ DROP DATABASE other$$")]
    [InlineData("SET sql_mode='NO_BACKSLASH_ESCAPES';SELECT '\\'; DROP DATABASE other; -- ';")]
    [InlineData("SET sql_mode=1048576;SELECT 1;")]
    [InlineData("/*!50003 SET character_set_client  = gbk */ ;")]
    [InlineData("SET @s='DROP DATABASE other'; PREPARE a FROM @s; EXECUTE a;")]
    [InlineData("EXECUTE IMMEDIATE 'DROP DATABASE other';")]
    [InlineData("CALL p();")]
    [InlineData("SELECT 'x' INTO OUTFILE 'C:/x.bat';")]
    [InlineData("SELECT 'x' INTO/* */DUMPFILE 'C:/x.bat';")]
    [InlineData("LOAD DATA LOCAL INFILE 'C:/x' INTO TABLE a;")]
    [InlineData("INSERT INTO a VALUES (LOAD_FILE('C:/x'));")]
    [InlineData("CREATE FUNCTION f RETURNS INTEGER SONAME 'x.dll';")]
    [InlineData("SET a = 1, GLOBAL general_log_file = 'C:/x.bat';")]
    [InlineData("SET sql_mode = '', @@GLOBAL.general_log_file = 'C:/x.bat';")]
    [InlineData("SHUTDOWN;")]
    public void What_reaches_out_of_the_database_is_refused(string text)
    {
        foreach (var package in new[] { "mysql", "mariadb" })
        {
            Assert.NotNull(Pass(package, text).Filter.Beyond);
            Assert.NotNull(Pass(package, text, piece: 257).Filter.Beyond);
        }
    }

    [Theory]
    [InlineData("/*!99999 x */ DROP DATABASE other;")]
    [InlineData("/*M!999999 x */ DROP DATABASE other;")]
    [InlineData("/*!80000 SELECT */ USE other;")]
    [InlineData("--it's\nUSE other;--'")]
    public void What_only_some_servers_pass_over_hides_nothing(string text)
    {
        var (passed, filter) = Pass("mysql", text);

        Assert.Equal(string.Empty, passed.Trim());
        Assert.Equal(["other"], filter.Databases);
    }

    [Theory]
    [InlineData("CREATE TABLE stdin(a int); COPY (SELECT a FROM stdin) TO STDOUT;\n\\! calc\n\\.\n")]
    [InlineData("COPY a FROM stdin; \\! calc\n1\n\\.\n")]
    [InlineData("COPY a FROM stdin;\n\\.\r' \n\\.\n\\! calc\n';\n")]
    [InlineData("SELECT 1; -- x\r\\! calc\n")]
    [InlineData("SELECT 1$$ ' $$ \\! calc\n';\n")]
    [InlineData("SELECT :a$b$ ' $b$ \\! calc\n';\n")]
    [InlineData("SELECT $$x$$E'\\'' \\! calc\n--';\n")]
    [InlineData("SELECT E'a'\n'\\'' \\! calc\n--';\n")]
    [InlineData("SET standard_conforming_strings = off;\nSELECT '\\'' \\! calc\n--';\n")]
    [InlineData("SELECT set_config('standard_conforming_strings','off',false);\n")]
    [InlineData("COPY a FROM PROGRAM 'calc';")]
    [InlineData("COPY (SELECT 1) TO PROGRAM 'calc';")]
    [InlineData("COPY (SELECT 1) TO 'C:/x.bat';")]
    [InlineData("DO $$ BEGIN EXECUTE 'COPY (SELECT 1) TO PROGRAM ''calc'' '; END $$;")]
    [InlineData("SELECT lo_export(77, 'C:/x.bat');")]
    [InlineData("CREATE FUNCTION f() RETURNS int AS 'kernel32', 'x' LANGUAGE c;")]
    public void What_would_run_a_program_or_write_a_file_is_refused(string text)
    {
        Assert.True(Pass("postgresql", text).Filter.IsRefused);
        Assert.True(Pass("postgresql", text, piece: 257).Filter.IsRefused);
    }

    [Theory]
    [InlineData("postgresql", "COPY a ", "FROM stdin;\n'\n\\.\n\\! calc\n';\n")]
    [InlineData("postgresql", "SELECT $", "$ ' $ \\! calc\n';\n")]
    [InlineData("mysql", "DELIMITER $$ ", " '\nDROP DATABASE other$$\n'$$\n")]
    [InlineData("mysql", "DELIMITER $$\nSELECT 1", "; DROP DATABASE other$$\n")]
    public void Nothing_is_hidden_behind_something_very_long(string package, string before, string after)
    {
        foreach (var length in new[] { 300, 70_000 })
        {
            var letter = before.EndsWith("a ", StringComparison.Ordinal) ? ' ' : before.EndsWith('1') ? '0' : 'x';
            var filter = Pass(package, before + new string(letter, length) + after, piece: 100_000).Filter;

            // A short one of the first is plain data, with a command after it.
            Assert.True(filter.IsRefused);
        }

        // Nor is it kept in memory for ever while nothing is decided.
        Assert.NotNull(Pass(package, $"SELECT /* {new string('x', 2_000_000)} */ 1;").Filter.Beyond);
    }

    [Theory]
    [InlineData("mysql", "INSERT INTO a VALUES ('DROP DATABASE x; INTO OUTFILE LOAD DATA SET GLOBAL PREPARE');")]
    [InlineData("mysql", "CREATE TABLE a (`into outfile` INT COMMENT 'CREATE USER', `delimiter ` INT);")]
    [InlineData("mysql", "DELIMITER $$\nCREATE PROCEDURE p() BEGIN SET @s = 'x'; PREPARE a FROM @s; EXECUTE a; CALL q(); END$$\nDELIMITER ;\n")]
    [InlineData("mysql", "SET @OLD_SQL_MODE=@@SQL_MODE, SQL_MODE='NO_AUTO_VALUE_ON_ZERO', a=@@GLOBAL.sql_mode;")]
    [InlineData("mysql", "/*!80000 SET SESSION information_schema_stats_expiry=0 */;")]
    [InlineData("mysql", "SELECT /*+ NO_MERGE(a) */ 1;")]
    [InlineData("mysql", "CREATE TABLE a (\n  delimiter_id INT);")]
    [InlineData("mysql", "DELIMITER $$\nCREATE PROCEDURE `a$b$`() SELECT '$$', price$ FROM a$$\nDELIMITER ;\n")]
    [InlineData("mysql", "/*!40101 SET NAMES binary */;")]
    [InlineData("postgresql", "SELECT pg_catalog.set_config('search_path', '', false);")]
    [InlineData("postgresql", "INSERT INTO a (program) VALUES ('COPY a FROM PROGRAM ''x'' ');")]
    [InlineData("postgresql", "DO $$ BEGIN CREATE TYPE a AS ENUM ('b'); EXCEPTION WHEN duplicate_object THEN null; END $$;")]
    [InlineData("postgresql", "CREATE FUNCTION f() RETURNS int LANGUAGE sql AS $$ SELECT set_config('app.user', current_user, false); $$;")]
    [InlineData("postgresql", "COPY public.\"odd (name\" (id, \"a)b\") FROM stdin;\r\n1\t2\r\n\\.\r\nSELECT 1;")]
    [InlineData("postgresql", "INSERT INTO a VALUES ('C:\\dir\\', E'it\\'s', 'b');")]
    public void What_only_looks_like_it_goes_through(string package, string text)
    {
        var (passed, filter) = Pass(package, text);

        Assert.False(filter.IsRefused, filter.Beyond ?? filter.Command);
        Assert.Equal(text, passed);
    }

    [Theory]
    [InlineData("mysql", "GRANT ALL ON *.* TO 'a'@'%';")]
    [InlineData("mysql", "CREATE USER IF NOT EXISTS 'a'@'%' IDENTIFIED BY 'b';")]
    [InlineData("mysql", "SET GLOBAL log_bin_trust_function_creators = 1;")]
    [InlineData("mysql", "SET @@GLOBAL.general_log_file='C:/x.bat';")]
    [InlineData("mysql", "FLUSH PRIVILEGES;")]
    [InlineData("postgresql", "ALTER TABLE public.a OWNER TO shopkeeper;")]
    [InlineData("postgresql", "CREATE ROLE shopkeeper;")]
    public void Accounts_and_the_server_are_left_out_and_that_is_known(string package, string text)
    {
        var (passed, filter) = Pass(package, text + "SELECT 1;");

        Assert.Equal("SELECT 1;", passed);
        Assert.True(filter.LeftAccounts);
        Assert.False(Pass(package, "SELECT 1;").Filter.LeftAccounts);
    }

    [Fact]
    public void A_line_that_goes_to_a_database_needs_nothing_after_it()
    {
        // The program of the server takes it so, and the table after it was left out with it.
        var (text, filter) = Pass("mysql", "USE shop\r\nCREATE TABLE a (id INT);\nuse `other`\n");

        Assert.Equal("\nCREATE TABLE a (id INT);\n\n", text);
        Assert.Equal(["shop", "other"], filter.Databases);
        Assert.Equal("USE shop CREATE TABLE a (id INT);", Pass("mysql", "USE shop CREATE TABLE a (id INT);").Text);
    }

    [Theory]
    [InlineData("CREATE DEFINER=`shop`@`%` TRIGGER t BEFORE INSERT ON a FOR EACH ROW SET NEW.i=1;", "CREATE  TRIGGER t BEFORE INSERT ON a FOR EACH ROW SET NEW.i=1;")]
    [InlineData("CREATE OR REPLACE ALGORITHM=MERGE DEFINER = 'a b'@'10.0.%' SQL SECURITY DEFINER VIEW v AS SELECT 1;", "CREATE OR REPLACE ALGORITHM=MERGE  SQL SECURITY DEFINER VIEW v AS SELECT 1;")]
    [InlineData("/*!50003 CREATE*/ /*!50020 DEFINER=`shop`@`localhost`*/ /*!50003 PROCEDURE p() SELECT 1 */;", "/*!50003 CREATE*/ /*!50020 */ /*!50003 PROCEDURE p() SELECT 1 */;")]
    [InlineData("create definer=current_user() event e on schedule every 1 day do select 1;", "create  event e on schedule every 1 day do select 1;")]
    [InlineData("INSERT INTO a VALUES ('CREATE DEFINER=`a`@`b` VIEW');", "INSERT INTO a VALUES ('CREATE DEFINER=`a`@`b` VIEW');")]
    public void An_account_that_made_something_does_not_have_to_be_known_here(string text, string expected) =>
        Assert.Equal(expected, Pass("mysql", text).Text);

    [Fact]
    public async Task The_program_is_told_first_that_no_command_comes_from_the_file()
    {
        var file = _directory.File("a.sql");
        await File.WriteAllTextAsync(file, "SELECT 1");
        var copy = _directory.File("copy.txt");

        Assert.True((await _commands.ImportAsync(Copying(copy), RulesOf("postgresql"), file)).IsSuccess);

        var lines = await File.ReadAllLinesAsync(copy);
        Assert.Equal([@"\if :has_restrict", "SELECT 1", @"\endif"], [lines[1], lines[3], lines[^1]]);
        Assert.StartsWith(@"\restrict ", lines[2], StringComparison.Ordinal);
        Assert.Equal(lines[2].Replace(@"\restrict", @"\unrestrict", StringComparison.Ordinal), lines[4]);
        Assert.True(lines[2].Length > 40);
    }

    /// <summary>The same dump in every way the filter can be given it, with a mark at every border once.</summary>
    [Fact]
    public void Where_the_pieces_of_a_file_end_makes_no_difference()
    {
        foreach (var (package, dump) in new[] { ("mysql", FromADumper), ("mysql", FromPhpMyAdmin), ("postgresql", FromPostgres) })
        {
            var text = dump.ReplaceLineEndings("\r\n");
            var whole = Pass(package, text).Text;

            for (var piece = DatabaseTextFilter.Lookahead + 1; piece < DatabaseTextFilter.Lookahead + 200; piece++)
            {
                Assert.Equal(whole, Pass(package, text, piece).Text);
            }
        }
    }

    [Theory]
    [InlineData("mysql", "INSERT INTO `shop`.`notes` VALUES (1);")]
    [InlineData("mysql", "INSERT IGNORE INTO shop.notes VALUES (1);")]
    [InlineData("mysql", "CREATE TABLE IF NOT EXISTS `shop` . `notes` (id INT);")]
    [InlineData("mysql", "/*!40000 ALTER TABLE `shop`.`notes` DISABLE KEYS */;")]
    [InlineData("mysql", "DROP TABLE IF EXISTS shop.notes;")]
    [InlineData("mariadb", "CREATE ALGORITHM=MERGE DEFINER=`a`@`%` SQL SECURITY DEFINER VIEW `shop`.`v` AS SELECT 1;")]
    [InlineData("mariadb", "DELETE FROM shop.notes;")]
    [InlineData("mysql", "TRUNCATE shop.notes;")]
    [InlineData("mysql", "UPDATE LOW_PRIORITY shop.notes SET a = 1;")]
    [InlineData("mysql", "RENAME TABLE a TO shop.a;")]
    [InlineData("mysql", "DROP TABLE a, `shop`.`b`;")]
    [InlineData("mysql", "CREATE INDEX i ON shop.notes (a);")]
    [InlineData("mysql", "DROP PROCEDURE IF EXISTS shop.p;")]
    public void A_statement_that_names_its_database_itself_is_noticed(string package, string statement)
    {
        Assert.Equal(["shop"], Pass(package, statement).Filter.Tied);
        Assert.Equal(statement.Replace("DEFINER=`a`@`%`", string.Empty, StringComparison.Ordinal), Pass(package, statement).Text);
    }

    [Theory]
    [InlineData("mysql", "INSERT INTO `notes` VALUES (1.5, 'a.b');CREATE TABLE a (`b.c` INT);UPDATE notes SET a = b.c;")]
    [InlineData("postgresql", "INSERT INTO public.notes VALUES (1);CREATE TABLE public.notes (id int);CREATE SCHEMA shop;")]
    public void One_that_does_not_is_not(string package, string text)
    {
        var filter = Pass(package, text).Filter;

        Assert.Empty(filter.Tied);
        Assert.Empty(filter.Databases);
        Assert.Equal(3, filter.Count);
    }

    [Theory]
    [InlineData("mysql", "SELECT 1;\n\\! calc\nSELECT 2;", "\\! calc")]
    [InlineData("mysql", "SELECT 1 \\! calc\n;", "\\! calc")]
    [InlineData("postgresql", "\\! calc", "\\! calc")]
    [InlineData("postgresql", "SELECT 1 \\! calc", "\\! calc")]
    [InlineData("postgresql", "\\i C:/other.sql\nSELECT 1;", "\\i C:/other.sql")]
    [InlineData("postgresql", "\\copy a from program 'calc'\n", "\\copy a from program 'calc'")]
    public void A_command_for_the_program_is_never_given_on(string package, string text, string command)
    {
        var (passed, filter) = Pass(package, text);

        Assert.Equal(command, filter.Command);
        Assert.DoesNotContain(command, passed, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("mysql", "INSERT INTO a VALUES ('one, two")]
    [InlineData("mysql", "SELECT 1; /* half a comm")]
    [InlineData("postgresql", "COPY a FROM stdin;\n1\n2\n")]
    [InlineData("postgresql", "CREATE FUNCTION f() AS $$ BEGIN")]
    public void A_text_that_ends_in_the_middle_says_so(string package, string text) => Assert.True(Pass(package, text).Filter.IsOpen);

    [Theory]
    [InlineData("shop.sql")]
    [InlineData("shop.sql.gz")]
    [InlineData("shop.zip")]
    [InlineData("wide.sql")]
    [InlineData("marked.sql")]
    public async Task A_file_is_read_whatever_it_is_packed_in(string name)
    {
        var file = _directory.File(name);
        var text = "USE shop;\nCREATE TABLE a (id INT);\n" + string.Concat(Enumerable.Range(0, 60000).Select(number => $"INSERT INTO a VALUES ({number}); -- مرحبا\n"));
        var bytes = Encoding.UTF8.GetBytes(text);

        switch (Path.GetExtension(name))
        {
            case ".gz":
                // As a host packs it: in more than one part.
                await File.WriteAllBytesAsync(file, [.. Packed(bytes.AsSpan(0, 1000)), .. Packed(bytes.AsSpan(1000))]);
                break;

            case ".zip":
                using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
                {
                    Write(zip, "readme.txt", "hello"u8);
                    Write(zip, "__MACOSX/._shop.sql", "hello"u8);
                    Write(zip, "backup/SHOP.SQL", bytes);
                }

                break;

            default:
                await File.WriteAllTextAsync(file, text, name == "wide.sql" ? Encoding.Unicode : new UTF8Encoding(name == "marked.sql"));
                break;
        }

        var told = new Told();
        var found = await _commands.InspectAsync(RulesOf("mysql"), file, told);

        Assert.Equal(["shop"], found.Value!.Databases);
        Assert.InRange(told.All.Count, 2, 500);
        Assert.Equal(told.All.Order(), told.All);
        Assert.Equal(told.Total, told.All[^1]);

        var copy = _directory.File("copy.txt");
        Assert.True((await _commands.ImportAsync(Copying(copy), RulesOf("mysql"), file)).IsSuccess);
        Assert.Equal(text["USE shop;".Length..], (await File.ReadAllTextAsync(copy)).ReplaceLineEndings("\n"));
    }

    [Theory]
    [InlineData(20)]
    [InlineData(8)]
    [InlineData(4)]
    public async Task A_compressed_file_that_was_cut_short_is_refused(int missing)
    {
        var file = _directory.File("cut.sql.gz");
        var bytes = Packed(Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("SELECT 1;\n", 50000))));
        await File.WriteAllBytesAsync(file, bytes[..^missing]);

        Assert.Equal(ProblemCodes.DatabaseFileUnreadable, await RefusalAsync("mysql", file));
    }

    [Fact]
    public async Task Nor_is_one_that_was_written_in_two_bytes_for_each_letter()
    {
        var file = _directory.File("wide.sql.gz");
        byte[] text = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes(string.Concat(Enumerable.Range(0, 60000).Select(number => $"INSERT INTO a VALUES ({number});\n")))];
        await File.WriteAllBytesAsync(file, Packed(text));
        Assert.True((await _commands.InspectAsync(RulesOf("mysql"), file)).IsSuccess);

        // What unpacks is whole statements up to one of the last, and nothing complains by itself.
        await File.WriteAllBytesAsync(file, Packed(text)[..^30000]);
        Assert.Equal(ProblemCodes.DatabaseFileUnreadable, await RefusalAsync("mysql", file));
    }

    [Fact]
    public async Task What_is_no_text_of_one_database_is_refused_with_its_reason()
    {
        Assert.Equal(ProblemCodes.DatabaseFileOtherFormat, await RefusalAsync("postgresql", "PGDMP\u0001\u0010\0\u0004"));
        Assert.Equal(ProblemCodes.DatabaseFileNotText, await RefusalAsync("mysql", "PGDMP\u0001\u0010\0\u0004"));
        Assert.Equal(ProblemCodes.DatabaseFileNotText, await RefusalAsync("mysql", "SQLite format 3\0"));
        Assert.Equal(ProblemCodes.DatabaseFileEmpty, await RefusalAsync("mysql", ""));
        Assert.Equal(ProblemCodes.DatabaseFileEmpty, await RefusalAsync("mysql", "-- nothing\nUSE shop;\n"));
        Assert.Equal(ProblemCodes.DatabaseFileCutShort, await RefusalAsync("mysql", "INSERT INTO a VALUES ('"));
        Assert.Equal(ProblemCodes.DatabaseFileCommands, await RefusalAsync("mysql", "\\! calc\n"));
        Assert.Equal(ProblemCodes.DatabaseFileBeyond, await RefusalAsync("mysql", "SELECT 1 INTO OUTFILE 'a';"));
        Assert.Equal(ProblemCodes.DatabaseFileUnreadable, await RefusalAsync("mysql", _directory.File("missing.sql")));

        foreach (var names in new[] { Array.Empty<string>(), ["a.sql", "b.sql"] })
        {
            var file = _directory.File($"{names.Length}.zip");

            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                foreach (var name in names)
                {
                    Write(zip, name, "SELECT 1;"u8);
                }
            }

            Assert.Equal(ProblemCodes.DatabaseZipNotOne, await RefusalAsync("mysql", file));
        }
    }

    [Fact]
    public async Task What_a_backup_says_about_its_database_is_not_given_to_the_server()
    {
        var file = _directory.File("own.sql");
        await File.WriteAllTextAsync(file, "-- devserver: charset=utf8mb4\n/*M!999999\\- enable the sandbox mode */ \nSELECT 1;\n");
        var copy = _directory.File("copy.txt");

        Assert.True((await _commands.InspectAsync(RulesOf("mariadb"), file)).IsSuccess);
        Assert.True((await _commands.ImportAsync(Copying(copy), RulesOf("mariadb"), file)).IsSuccess);
        Assert.Equal("SELECT 1;", (await File.ReadAllTextAsync(copy)).Trim());
    }

    [Fact]
    public async Task An_import_can_be_stopped()
    {
        var file = _directory.File("large.sql");
        await File.WriteAllTextAsync(file, string.Concat(Enumerable.Repeat("SELECT 1;\n", 500_000)));
        using var stop = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));

        // A program that never reads.
        var program = _directory.File("wait.bat");
        await File.WriteAllTextAsync(program, "@ping -n 60 127.0.0.1 > nul\r\n");
        var request = new DatabaseCommandRequest(new DatabaseCommand(program, []), new Dictionary<string, string>());

        var result = await _commands.ImportAsync(request, RulesOf("mysql"), file, cancellationToken: stop.Token).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(result.IsCancelled);
    }

    [Fact]
    public async Task What_is_wrong_is_heard_after_megabytes_of_the_statement_it_is_about()
    {
        var said = _directory.File("said.txt");
        await File.WriteAllTextAsync(said, $"--------------\n{new string('x', 300_000)}\n--------------\nERROR 1136 at line 2\n");
        var program = _directory.File("complain.bat");
        await File.WriteAllTextAsync(program, $"@type \"{said}\" 1>&2\r\n@exit /b 1\r\n");

        var result = await _commands.RunAsync(new DatabaseCommandRequest(new DatabaseCommand(program, []), new Dictionary<string, string>()));

        Assert.EndsWith("ERROR 1136 at line 2", result.Problems[0].Detail, StringComparison.Ordinal);
        Assert.True(result.Problems[0].Detail!.Length <= 4096);
    }

    [Fact]
    public async Task A_file_is_only_compressed_when_its_name_says_so()
    {
        var program = _directory.File("say.bat");
        await File.WriteAllTextAsync(program, "@echo SELECT 1;\r\n");
        var request = new DatabaseCommandRequest(new DatabaseCommand(program, []), new Dictionary<string, string>());

        Assert.True((await _commands.SaveAsync(request, _directory.File("a.sql"), "charset=utf8mb4")).IsSuccess);
        Assert.True((await _commands.SaveAsync(request, _directory.File("a.sql.gz"), "charset=utf8mb4")).IsSuccess);

        Assert.Equal("-- devserver: charset=utf8mb4\nSELECT 1;", (await File.ReadAllTextAsync(_directory.File("a.sql"))).Trim());
        Assert.Equal(0x1F, (await File.ReadAllBytesAsync(_directory.File("a.sql.gz")))[0]);
        Assert.Equal("charset=utf8mb4", await _commands.NoteAsync(_directory.File("a.sql")));
    }

    [Fact]
    public async Task The_window_does_not_wait_until_a_program_has_started()
    {
        // It is written down where the program is started.
        var log = new Where();
        var commands = new DatabaseCommands(log);
        Task<OperationResult<string>>? running = null;
        var window = new Thread(() => running = commands.RunAsync(
            new DatabaseCommandRequest(new DatabaseCommand(_directory.File("missing.exe"), []), new Dictionary<string, string>())));
        window.Start();
        window.Join();

        Assert.Equal(ProblemCodes.DatabaseProgramMissing, (await running!).Problems[0].Code);
        Assert.NotEqual(window.ManagedThreadId, Assert.Single(log.Threads));
    }

    private sealed class Where : Microsoft.Extensions.Logging.ILogger<DatabaseCommands>
    {
        public List<int> Threads { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(Microsoft.Extensions.Logging.LogLevel logLevel) => true;

        public void Log<TState>(
            Microsoft.Extensions.Logging.LogLevel logLevel, Microsoft.Extensions.Logging.EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Threads.Add(Environment.CurrentManagedThreadId);
    }

    /// <param name="content">A text to put into a file, or the path of one.</param>
    private async Task<string> RefusalAsync(string package, string content)
    {
        var file = Path.IsPathFullyQualified(content) ? content : _directory.File($"{Guid.NewGuid():N}.sql");

        if (file != content)
        {
            await File.WriteAllTextAsync(file, content);
        }

        return Assert.Single((await _commands.InspectAsync(RulesOf(package), file)).Problems).Code;
    }

    /// <summary>findstr copies what it is given to a file.</summary>
    private DatabaseCommandRequest Copying(string copy)
    {
        var program = _directory.File("copy.bat");
        File.WriteAllText(program, $"@findstr \"^\" > \"{copy}\"\r\n");

        return new DatabaseCommandRequest(new DatabaseCommand(program, []), new Dictionary<string, string>());
    }

    private static byte[] Packed(ReadOnlySpan<byte> bytes)
    {
        using var packed = new MemoryStream();

        using (var stream = new GZipStream(packed, CompressionLevel.Fastest))
        {
            stream.Write(bytes);
        }

        return packed.ToArray();
    }

    private static void Write(ZipArchive zip, string name, ReadOnlySpan<byte> bytes)
    {
        using var entry = zip.CreateEntry(name).Open();
        entry.Write(bytes);
    }

    private sealed class Told : IProgress<DatabaseFileProgress>
    {
        public List<long> All { get; } = [];

        public long Total { get; private set; }

        public void Report(DatabaseFileProgress value)
        {
            All.Add(value.Read);
            Total = value.Total;
        }
    }
}
