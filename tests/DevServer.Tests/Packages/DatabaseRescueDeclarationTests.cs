using System.Text.RegularExpressions;
using DevServer.Infrastructure.Databases;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>What the shipped servers say when their files are damaged (CR-108), as they said it.</summary>
public sealed class DatabaseRescueDeclarationTests
{
    [Theory]
    [InlineData("mysql", "2026-12-24T22:45:23Z 1 [ERROR] [MY-011906] [InnoDB] Database page corruption on disk or a failed file read of page [page id: space=0, page number=5].", true)]
    [InlineData("mysql", "2026-12-24T22:45:24Z 1 [ERROR] [MY-013089] [InnoDB] Invalid redo log header checksum.", true)]
    [InlineData("mysql", "2026-12-24T22:45:23Z 1 [ERROR] [MY-013862] [InnoDB] Neither found #innodb_redo subdirectory, nor ib_logfile* files in .\\", true)]
    [InlineData("mysql", "2026-12-24T22:45:32Z 1 [ERROR] [MY-013039] [InnoDB] Can't create UNDO tablespace innodb_undo_001  since '.\\undo_001' already exists.", true)]
    [InlineData("mysql", "2026-12-24T22:45:32Z 0 [ERROR] [MY-010020] [Server] Data Dictionary initialization failed.", false)]
    [InlineData("mysql", "2026-12-24T04:00:00Z 0 [ERROR] [MY-000067] [Server] unknown variable 'max_conections=200'.", false)]
    [InlineData("mariadb", "2026-12-25  1:46:01 0 [ERROR] mariadbd.exe: Got error 'Missing valid id at start of file. File is not a valid aria control file' when trying to use aria control file", true)]
    [InlineData("mariadb", "2026-12-25  1:46:11 0 [ERROR] Fatal error: Can't open and lock privilege tables: Incorrect file format 'db'", true)]
    [InlineData("mariadb", "2026-12-25  1:45:54 0 [ERROR] InnoDB: File ./ib_logfile0 was not found", true)]
    [InlineData("mariadb", "2026-12-25  1:46:14 0 [ERROR] InnoDB: undo tablespace './/undo001' exists. Creating system tablespace with existing undo tablespaces is not supported.", true)]
    [InlineData("mariadb", "2026-12-25  1:46:14 0 [ERROR] Can't start server: Bind on TCP/IP port. Got error: 10048", false)]
    public void Damage_is_told_from_every_other_reason(string package, string line, bool isDamage)
    {
        var rescue = ShippedDeclarations.Catalog.Declarations.Single(declaration => declaration.Id.Value == package).Databases!.Rescue!;

        bool Says(IReadOnlyList<string> patterns) => patterns.Any(pattern => Regex.IsMatch(line, pattern, RegexOptions.IgnoreCase));

        Assert.Equal(isDamage, Says(rescue.Signs) && !Says(rescue.OtherReasons));
    }

    [Theory]
    [InlineData("shop", "shop")]
    [InlineData("my@002dshop", "my-shop")]
    [InlineData("a@0020b", "a b")]
    public void The_name_of_a_folder_is_read_as_the_server_wrote_it(string folder, string name) => Assert.Equal(name, RescueFiles.NameOf(folder));
}
