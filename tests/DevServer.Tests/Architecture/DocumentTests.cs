using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace DevServer.Tests.Architecture;

/// <summary>
/// The documents point at each other and the code points at them. A file that is moved or renamed
/// leaves those pointers behind, and nothing else notices.
/// </summary>
public sealed partial class DocumentTests
{
    private static readonly string Root = FindRoot();

    [Fact]
    public void Every_relative_link_in_the_documents_leads_somewhere()
    {
        var checkedLinks = 0;
        var broken = new List<string>();

        foreach (var document in Files("*.md"))
        {
            // Code is shown and not followed. Links around code, [`14`](...), keep their address.
            var text = Code().Replace(File.ReadAllText(document), string.Empty);

            broken.AddRange(Unfinished().Matches(text).Select(match => $"{Name(document)}: {match.Value} (the bracket is never closed)"));

            foreach (var link in Link().Matches(text).Select(match => match.Groups[1].Value))
            {
                if (Uri.TryCreate(link, UriKind.Absolute, out _))
                {
                    continue;
                }

                checkedLinks++;

                var parts = link.Split('#', 2);
                var target = parts[0].Length == 0
                    ? document
                    : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(document)!, Uri.UnescapeDataString(parts[0])));

                if (!ExistsAsWritten(target))
                {
                    broken.Add($"{Name(document)}: {link} (no such file)");
                }
                else if (parts.Length == 2 && !Anchors(target).Contains(parts[1]))
                {
                    broken.Add($"{Name(document)}: {link} (no such place in the file)");
                }
            }
        }

        // Finding nothing to check is not the same as finding nothing wrong.
        Assert.True(checkedLinks > 100, $"Only {checkedLinks} links were found.");
        Assert.True(broken.Count == 0, string.Join(Environment.NewLine, broken));
    }

    [Fact]
    public void Every_document_named_by_the_code_is_where_the_code_says()
    {
        string[] kinds = ["*.cs", "*.xaml", "*.csproj", "*.props", "*.json", "*.resx", "*.template", "*.manifest", "*.ps1", "*.iss", "*.yml"];
        var history = Path.Combine(Root, "docs", "history");

        // The history names the documents as they were called when it was written.
        var named = kinds.SelectMany(Files)
            .Concat(Files("*.md").Where(file => !file.StartsWith(history, StringComparison.OrdinalIgnoreCase)))
            .SelectMany(file => DocumentName().Matches(File.ReadAllText(file)).Select(match => (file, document: match.Value)))
            .ToArray();

        Assert.True(named.Length > 100, $"Only {named.Length} names were found.");

        var missing = named
            .Where(use => !ExistsAsWritten(Path.GetFullPath(Path.Combine(Root, use.document))))
            .Select(use => $"{Name(use.file)}: {use.document}")
            .Distinct()
            .ToArray();

        Assert.True(missing.Length == 0, string.Join(Environment.NewLine, missing));
    }

    [Fact]
    public void Every_recorded_decision_is_in_the_index()
    {
        var text = File.ReadAllText(Path.Combine(Root, "14-SOLUTION_ARCHITECTURE.md"));

        var recorded = Decision().Matches(text).Select(match => int.Parse(match.Groups["n"].Value)).Distinct().Order().ToArray();
        var listed = Listed().Matches(text).Select(match => int.Parse(match.Groups[1].Value)).ToArray();

        // In order and once each, so that the last row says which number is next.
        Assert.Equal(recorded, listed);
    }

    /// <summary>What a link can lead to inside a document: its headings, as GitHub names them, and its own marks.</summary>
    private static HashSet<string> Anchors(string document)
    {
        var text = File.ReadAllText(document);
        var anchors = Mark().Matches(text).Select(match => match.Groups[1].Value).ToHashSet(StringComparer.Ordinal);

        foreach (var heading in Heading().Matches(Fence().Replace(text, string.Empty)).Select(match => match.Groups[1].Value))
        {
            var name = new StringBuilder();

            foreach (var letter in heading.Trim().ToLowerInvariant())
            {
                if (char.IsLetterOrDigit(letter) || letter is '-' or '_')
                {
                    name.Append(letter);
                }
                else if (letter == ' ')
                {
                    name.Append('-');
                }
            }

            var anchor = name.ToString();

            for (var again = 1; !anchors.Add(anchor); again++)
            {
                anchor = $"{name}-{again}";
            }
        }

        return anchors;
    }

    /// <summary>With the same capital letters too: Windows does not mind, and GitHub does.</summary>
    private static bool ExistsAsWritten(string path)
    {
        if (!Path.Exists(path))
        {
            return false;
        }

        for (var part = path.TrimEnd(Path.DirectorySeparatorChar); part.Length > Root.Length; part = Path.GetDirectoryName(part)!)
        {
            if (!Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(part)!, Path.GetFileName(part))
                    .Contains(part, StringComparer.Ordinal))
            {
                return false;
            }
        }

        return true;
    }

    private static string Name(string file) => Path.GetRelativePath(Root, file);

    /// <summary>The files of the repository, without what a build puts beside them.</summary>
    private static IEnumerable<string> Files(string pattern) =>
        Directory.EnumerateFiles(Root, pattern)
            .Concat(new[] { "docs", "src", "tests", "installer", ".github" }
                .Select(folder => Path.Combine(Root, folder))
                .Where(Directory.Exists)
                .SelectMany(folder => Directory.EnumerateFiles(folder, pattern, SearchOption.AllDirectories)))
            .Where(file => !Name(file).Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"));

    internal static string FindRoot()
    {
        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null && !File.Exists(Path.Combine(current.FullName, "DevServer.slnx")))
        {
            current = current.Parent;
        }

        return current?.FullName ?? throw new DirectoryNotFoundException($"No DevServer.slnx above {AppContext.BaseDirectory}.");
    }

    [GeneratedRegex(@"^```.*?^```|`[^`\r\n]*`", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex Code();

    [GeneratedRegex(@"^```.*?^```", RegexOptions.Singleline | RegexOptions.Multiline)]
    private static partial Regex Fence();

    [GeneratedRegex(@"\]\(<?([^)>\s]+)>?\)")]
    private static partial Regex Link();

    /// <summary>GitHub shows such a link as plain text, and the pattern above does not see it.</summary>
    [GeneratedRegex(@"\]\([^)\s]+\.md(?=\s)")]
    private static partial Regex Unfinished();

    [GeneratedRegex(@"<a id=""([^""]+)""></a>")]
    private static partial Regex Mark();

    [GeneratedRegex(@"^#{1,6} ([^\r\n]+)", RegexOptions.Multiline)]
    private static partial Regex Heading();

    [GeneratedRegex(@"(?:docs/history/)?\b\d\d-[A-Z][A-Z_]+\.md")]
    private static partial Regex DocumentName();

    /// <summary>A decision has a heading of its own, a paragraph that begins with its number, or a row in the register.</summary>
    [GeneratedRegex(@"^(?:## CR-(?<n>\d+)\b|\*\*(?:\W+ )?CR-(?<n>\d+) —|\| (?:<a id=""[^""]+""></a>)?\*\*CR-(?<n>\d+)\b)", RegexOptions.Multiline)]
    private static partial Regex Decision();

    [GeneratedRegex(@"^\| \[CR-(\d+)\]\(#cr-\1\) \|", RegexOptions.Multiline)]
    private static partial Regex Listed();
}
