using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Databases;
using DevServer.Infrastructure.Projects;
using DevServer.Packages.Declarations;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Projects;

/// <summary>Finding what other tools have, as the shipped list describes them (CR-67).</summary>
public sealed class OtherToolReaderTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();
    private readonly OtherToolReader _reader;

    public OtherToolReaderTests()
    {
        _reader = new OtherToolReader(
            new TestAppPaths(_directory), new DatabaseCommands(NullLogger<DatabaseCommands>.Instance), NullLogger<OtherToolReader>.Instance);
    }

    public void Dispose() => _directory.Dispose();

    private static IReadOnlyList<OtherTool> Shipped() =>
        DeclaredOtherTools.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Content", "ProjectTypes.json")))!;

    private string Tool(string name, params string[] files)
    {
        var root = Path.Combine(_directory.Path, name);

        foreach (var file in files)
        {
            var path = Path.Combine(root, file.Split('=')[0]);

            if (file.EndsWith('/'))
            {
                Directory.CreateDirectory(path);
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, file.Contains('=') ? file[(file.IndexOf('=') + 1)..].Replace("ROOT", root.Replace('\\', '/')) : string.Empty);
        }

        return root;
    }

    [Fact]
    public async Task Xampp_is_read_without_its_own_pages_and_databases()
    {
        var root = Tool("my xampp", "xampp-control.exe", "htdocs/dashboard/", "htdocs/shop/", "htdocs/.git/", "htdocs/index.php",
            "mysql/bin/mysqld.exe", "mysql/bin/mysqldump.exe", "mysql/bin/mysql.exe", "mysql/bin/my.ini=[mysqld]\r\ndatadir = \"/xampp/mysql/data\"\r\n",
            "mysql/data/shop@002ddb/", "mysql/data/blog/", "mysql/data/mysql/", "mysql/data/phpmyadmin/", "mysql/data/ibdata1");

        var found = (await _reader.LookAsync(root, Shipped()))!;

        Assert.Equal("XAMPP", found.Name);
        Assert.Equal([Path.Combine(root, "htdocs", "shop")], found.Sites);
        var databases = Assert.Single(found.Databases);
        Assert.Equal(["blog", "shop-db"], databases.Names);
        Assert.Equal(Path.Combine(root, "mysql", "data"), databases.Data);
        Assert.Equal("mariadb", databases.Into[0].Value);
    }

    [Fact]
    public async Task Laragon_is_read_with_the_data_its_settings_name()
    {
        var root = Tool("laragon", "laragon.exe", "www/shop/", "www/blog/",
            "bin/mysql/mysql-8.4.3-winx64/bin/mysqld.exe", "bin/mysql/mysql-8.4.3-winx64/bin/mysqldump.exe", "bin/mysql/mysql-8.4.3-winx64/bin/mysql.exe",
            "bin/mysql/mysql-8.4.3-winx64/my.ini=[mysqld]\n# datadir=C:/wrong\ndatadir=\"ROOT/data/mysql-8.4\"\nlower_case_table_names=2\n",
            "bin/mysql/mariadb-11/bin/mariadbd.exe", "bin/mysql/mariadb-11/bin/mariadb-dump.exe", "bin/mysql/mariadb-11/bin/mariadb.exe",
            "bin/mysql/mariadb-11/my.ini=datadir=ROOT/data/gone\n",
            "data/mysql-8.4/shop/", "data/mysql-8.4/#innodb_redo/", "data/mysql-8.4/sys/");

        var found = (await _reader.LookAsync(root, Shipped()))!;

        Assert.Equal("Laragon", found.Name);
        Assert.Equal(2, found.Sites.Count);
        var databases = Assert.Single(found.Databases);
        Assert.Equal(["shop"], databases.Names);
        Assert.Equal("2", databases.LowerCaseNames);
        Assert.Equal("mysql", databases.Into[0].Value);
    }

    [Fact]
    public async Task Another_folder_is_no_tool()
    {
        Assert.Null(await _reader.LookAsync(Tool("web", "htdocs/", "www/"), Shipped()));
        Assert.Null(await _reader.LookAsync(Path.Combine(_directory.Path, "missing"), Shipped()));
    }

    [Fact]
    public async Task Data_that_is_open_for_writing_is_refused_and_a_server_that_fails_leaves_no_copy()
    {
        var root = Tool("xampp", "xampp-control.exe", "htdocs/", "mysql/bin/mysqld.exe", "mysql/bin/mysqldump.exe", "mysql/bin/mysql.exe",
            "mysql/data/blog/", "mysql/data/ibdata1=data");
        var databases = (await _reader.LookAsync(root, Shipped()))!.Databases[0];

        using (new FileStream(Path.Combine(databases.Data, "ibdata1"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
        {
            Assert.Equal(ProblemCodes.ImportToolRunning, Assert.Single((await _reader.OpenAsync(databases)).Problems).Code);
        }

        // An empty file is no program.
        Assert.Equal(ProblemCodes.ImportNotReadable, Assert.Single((await _reader.OpenAsync(databases)).Problems).Code);
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_directory.Path, "data", "import")));
        Assert.Equal("data", File.ReadAllText(Path.Combine(databases.Data, "ibdata1")));
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("""{ "tools": [ { "name": "X", "sites": "www" } ] }""")]
    [InlineData("""{ "tools": [ { "name": "X", "marks": ["a"], "sites": "../www" } ] }""")]
    [InlineData("""{ "tools": [ { "name": "X", "marks": ["a"], "sites": "www", "databases": [ { "programs": "bin", "settings": "my.ini" } ] } ] }""")]
    public void A_wrong_list_is_refused(string content) => Assert.Null(DeclaredOtherTools.Parse(content));
}
