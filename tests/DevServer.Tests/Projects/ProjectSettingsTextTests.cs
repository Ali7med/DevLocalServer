using DevServer.Core.Abstractions;
using DevServer.Infrastructure.Projects;
using Xunit;

namespace DevServer.Tests.Projects;

/// <summary>Changing values inside a Project's own settings file (CR-65).</summary>
public sealed class ProjectSettingsTextTests
{
    private static string Env(string text, string name, string value) =>
        ProjectSettingsText.Write(text, ProjectSettingsFormat.Env, new Dictionary<string, string> { [name] = value });

    private static string Defines(string text, string name, string value) =>
        ProjectSettingsText.Write(text, ProjectSettingsFormat.Defines, new Dictionary<string, string> { [name] = value });

    [Fact]
    public void A_value_that_is_there_is_replaced_and_the_rest_stays()
    {
        Assert.Equal(
            "# mine\r\nDB_HOST=127.0.0.1\r\nOTHER=1\r\n",
            Env("# mine\r\nDB_HOST=localhost\r\nOTHER=1\r\n", "DB_HOST", "127.0.0.1"));
    }

    [Fact]
    public void A_line_that_is_commented_out_is_used_only_when_there_is_no_other()
    {
        Assert.Equal("DB_PORT=3308\n", Env("# DB_PORT=3306\n", "DB_PORT", "3308"));
        Assert.Equal("# DB_PORT=1\nDB_PORT=3308\n", Env("# DB_PORT=1\nDB_PORT=2\n", "DB_PORT", "3308"));
    }

    [Fact]
    public void A_name_is_not_taken_for_one_that_starts_or_ends_alike()
    {
        Assert.Equal("DB_HOST_READ=a\nMY_DB_HOST=b\nDB_HOST=c\n", Env("DB_HOST_READ=a\nMY_DB_HOST=b", "DB_HOST", "c"));
    }

    [Theory]
    [InlineData("Shop", "NAME=Shop\n")]
    [InlineData("", "NAME=\n")]
    [InlineData("Ali's Shop", "NAME=\"Ali's Shop\"\n")]
    [InlineData("a $b \"c\" \\d # e", "NAME=\"a \\$b \\\"c\\\" \\\\d # e\"\n")]
    [InlineData("متجر", "NAME=\"متجر\"\n")]
    public void A_value_is_quoted_when_it_has_to_be(string value, string expected) =>
        Assert.Equal(expected, Env("", "NAME", value));

    [Fact]
    public void A_line_break_cannot_start_another_setting() =>
        Assert.Equal("NAME=\"aEVIL=1\"\n", Env("", "NAME", "a\nEVIL=1"));

    [Theory]
    [InlineData("define( 'DB_NAME', 'database_name_here' );", "define( 'DB_NAME', 'shop' );")]
    [InlineData("define('DB_NAME','x');", "define('DB_NAME','shop');")]
    [InlineData("define(\"DB_NAME\", \"it's\");", "define(\"DB_NAME\", 'shop');")]
    [InlineData("define('DB_NAME', getenv_or('A') );", "define('DB_NAME', getenv_or('A') );\ndefine( 'DB_NAME', 'shop' );\n")]
    public void A_constant_is_replaced_where_it_is_plain(string text, string expected) =>
        Assert.Equal(expected, Defines(text, "DB_NAME", "shop"));

    [Fact]
    public void A_missing_constant_is_never_written_behind_the_end_of_the_code()
    {
        Assert.Equal("<?php\n$a = 1;\ndefine( 'DB_NAME', 'shop' );\n?>\n", Defines("<?php\n$a = 1;\n?>\n", "DB_NAME", "shop"));
    }

    [Theory]
    [InlineData(ProjectSettingsFormat.Env, "NAME=a{0}b")]
    [InlineData(ProjectSettingsFormat.Env, "NAME={0}")]
    [InlineData(ProjectSettingsFormat.Defines, "define('NAME', a{0}b")]
    [InlineData(ProjectSettingsFormat.Defines, "define('NAME', {0}b")]
    public void A_line_made_to_keep_the_search_busy_does_not(ProjectSettingsFormat format, string text)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();

        ProjectSettingsText.Read(string.Format(System.Globalization.CultureInfo.InvariantCulture, text, new string(' ', 400_000)), format, ["NAME"]);

        Assert.InRange(clock.ElapsedMilliseconds, 0, 5_000);
    }

    [Fact]
    public void A_missing_constant_goes_before_the_file_starts_its_work()
    {
        Assert.Equal(
            "<?php\ndefine( 'DB_HOST', '127.0.0.1:3308' );\nrequire_once ABSPATH . 'wp-settings.php';\n",
            Defines("<?php\nrequire_once ABSPATH . 'wp-settings.php';\n", "DB_HOST", "127.0.0.1:3308"));
    }

    [Fact]
    public void Values_are_read_back_as_they_are_meant()
    {
        Assert.Equal(
            new Dictionary<string, string> { ["A"] = "shop", ["B"] = "a b", ["C"] = "it's" },
            ProjectSettingsText.Read("A=shop \r\n#D=no\r\nB=\"a b\"\r\nC='it\\'s'\r\n", ProjectSettingsFormat.Env, ["A", "B", "C", "D", "E"]));
        Assert.Equal(
            new Dictionary<string, string> { ["DB_NAME"] = "it's", ["DB_HOST"] = "localhost" },
            ProjectSettingsText.Read("define( 'DB_NAME', 'it\\'s' );\n// define('X','y');\ndefine(\"DB_HOST\",\"localhost\");", ProjectSettingsFormat.Defines, ["DB_NAME", "DB_HOST", "X"]));
    }

    [Fact]
    public void A_quote_in_a_constant_cannot_end_it() =>
        Assert.Equal("define( 'A', 'it\\'s \\\\ $1' );", Defines("define( 'A', '' );", "A", "it's \\ $1"));
}
