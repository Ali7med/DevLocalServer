using System.Text.RegularExpressions;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Updates;

/// <summary>What the installer says of its own, in every language it can be shown in.</summary>
public sealed partial class InstallerLanguageTests
{
    private static readonly string Script = File.ReadAllText(RepositoryFiles.Path("installer", "DevServer.iss"));

    [Fact]
    public void The_installer_speaks_what_DevServer_speaks() =>
        Assert.Equal(["arabic", "english"], Languages().Order(StringComparer.Ordinal));

    [Fact]
    public void Its_own_messages_are_there_in_each_of_them_and_none_is_written_into_the_code()
    {
        var used = Used().Matches(Script).Select(match => match.Groups["name"].Value).Distinct().ToArray();
        Assert.NotEmpty(used);

        foreach (var language in Languages())
        {
            Assert.All(used, name => Assert.Matches($@"(?m)^{language}\.{name}=\S", Script));
        }

        // A sentence between quotes in the code would be English for everybody.
        var code = Script[Script.IndexOf("[Code]", StringComparison.Ordinal)..];
        Assert.DoesNotMatch(@"(?m)^(?!\s*//).*'[A-Z]\w+ \w+ \w+", code);
    }

    private static IEnumerable<string> Languages() => Declared().Matches(Script).Select(match => match.Groups["name"].Value);

    [GeneratedRegex(@"(?m)^Name: ""(?<name>\w+)""; MessagesFile:")]
    private static partial Regex Declared();

    [GeneratedRegex(@"CustomMessage\('(?<name>\w+)'\)")]
    private static partial Regex Used();
}
