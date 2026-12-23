using System.Runtime.InteropServices;
using DevServer.Infrastructure.Packages.Steps;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>An extension made for a later release is found out before it is turned on (CR-71).</summary>
public sealed class LibraryImportsTests : IDisposable
{
    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    /// <summary>A real library, and what stands beside it as the one it calls.</summary>
    private string Place(string? beside)
    {
        var file = Path.Combine(_directory.Path, "addition.dll");
        File.Copy(Path.Combine(RuntimeEnvironment.GetRuntimeDirectory(), "clrjit.dll"), file, overwrite: true);

        if (beside is not null)
        {
            File.Copy(Path.Combine(System.Environment.SystemDirectory, beside), Path.Combine(_directory.Path, "KERNEL32.dll"), overwrite: true);
        }

        return file;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("kernel32.dll")]
    public void Nothing_is_missing_when_the_library_beside_it_has_everything(string? beside) =>
        Assert.Null(LibraryImports.Missing(Place(beside), _directory.Path));

    [Fact]
    public void One_that_lacks_a_function_is_named_with_it() =>
        Assert.StartsWith("KERNEL32.dll: ", LibraryImports.Missing(Place("version.dll"), _directory.Path), StringComparison.OrdinalIgnoreCase);

    [Theory]
    [InlineData("<?php echo 1;")]
    [InlineData("")]
    [InlineData("MZ")]
    public void What_is_not_a_library_is_left_alone(string content)
    {
        var file = Path.Combine(_directory.Path, "composer.phar");
        File.WriteAllText(file, content);

        Assert.Null(LibraryImports.Missing(file, _directory.Path));
    }
}
