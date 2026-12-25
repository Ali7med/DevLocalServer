using DevServer.Core.Domain;
using Xunit;

namespace DevServer.Tests.Domain;

/// <summary>The search path a program is started with.</summary>
public sealed class SearchPathTests
{
    [Theory]
    [InlineData(@"C:\tools\php\8.6")]
    [InlineData(@"c:\TOOLS\php\8.6\")]
    [InlineData(@"""C:\tools\php\8.6\ext""")]
    public void Another_version_s_folder_is_left_out_however_it_is_written(string entry) =>
        Assert.Equal(
            @"C:\tools\php\8.5;C:\Windows;;D:\bin\",
            SearchPath.Compose([@"C:\tools\php\8.5"], $@"C:\Windows;{entry};;D:\bin\", [@"C:\tools\php\8.6"]));

    [Fact]
    public void What_only_begins_the_same_stays_and_so_does_what_is_asked_for() =>
        Assert.Equal(
            @"C:\tools\php\8.6;C:\tools\php\8.60;relative;%UNKNOWN%\bin",
            SearchPath.Compose([@"C:\tools\php\8.6"], @"C:\tools\php\8.60;relative;%UNKNOWN%\bin", [@"C:\tools\php\8.6"]));

    [Fact]
    public void Nothing_inherited_is_nothing_more() =>
        Assert.Equal(@"C:\a;", SearchPath.Compose([@"C:\a"], null, []));
}
