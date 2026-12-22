using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Packages;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Packages;

/// <summary>What the user wrote in a configuration file survives DevServer rewriting it.</summary>
public sealed class UserSectionTests : IDisposable
{
    private const string Divider = "; ==== YOUR SETTINGS: DevServer keeps everything below this line ====\n";

    private readonly TemporaryDirectory _directory = new();

    public void Dispose() => _directory.Dispose();

    [Fact]
    public async Task A_repair_rewrites_its_own_part_and_keeps_the_users()
    {
        var root = Path.Combine(_directory.Path, "1.0");
        await Render(root, "memory = 1\n" + Divider + "; an example\n");

        var file = Path.Combine(root, "tool.ini");
        await File.WriteAllTextAsync(file, "memory = damaged\n" + Divider + "; an example\nmemory = 999\n");

        await Render(root, "memory = 2\n" + Divider + "; an example\n");

        Assert.Equal("memory = 2\n" + Divider + "; an example\nmemory = 999\n", await File.ReadAllTextAsync(file));
    }

    [Fact]
    public async Task What_the_user_wrote_is_kept_byte_for_byte_whatever_its_encoding()
    {
        var root = Path.Combine(_directory.Path, "1.0");
        Directory.CreateDirectory(root);

        // An Arabic folder name saved by an editor using the Windows-1256 code page: not UTF-8.
        byte[] theirs = [.. Encoding.ASCII.GetBytes("path = C:/"), 0xE3, 0xE4, 0xC7, 0x0D, 0x0A];
        var file = Path.Combine(root, "tool.ini");
        byte[] existing = [.. Encoding.ASCII.GetBytes("old\r\n" + Divider.TrimEnd('\n') + "\r\n"), .. theirs];
        await File.WriteAllBytesAsync(file, existing);

        await Render(root, "new\n" + Divider);

        byte[] expected = [.. Encoding.ASCII.GetBytes("new\n" + Divider), .. theirs];
        var written = await File.ReadAllBytesAsync(file);

        Assert.Equal(expected, written);
    }

    [Fact]
    public async Task An_update_takes_the_users_settings_from_the_version_it_replaces()
    {
        var before = Path.Combine(_directory.Path, "1.0");
        var after = Path.Combine(_directory.Path, "2.0");
        Directory.CreateDirectory(before);
        await File.WriteAllTextAsync(Path.Combine(before, "tool.ini"), "one\n" + Divider + "memory = 999\n");

        await Render(after, "two\n" + Divider + "; an example\n", previousRoot: before);

        Assert.Equal("two\n" + Divider + "memory = 999\n", await File.ReadAllTextAsync(Path.Combine(after, "tool.ini")));
    }

    [Fact]
    public async Task A_file_whose_dividing_line_was_deleted_is_kept_beside_the_new_one()
    {
        var root = Path.Combine(_directory.Path, "1.0");
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "tool.ini");
        await File.WriteAllTextAsync(file, "entirely theirs\n");

        await Render(root, "new\n" + Divider);

        Assert.Equal("new\n" + Divider, await File.ReadAllTextAsync(file));
        Assert.Equal("entirely theirs\n", await File.ReadAllTextAsync(file + ".old"));
    }

    [Fact]
    public async Task A_file_that_cannot_be_read_stops_the_rewrite_instead_of_losing_it()
    {
        var root = Path.Combine(_directory.Path, "1.0");
        Directory.CreateDirectory(root);
        var file = Path.Combine(root, "tool.ini");
        await File.WriteAllTextAsync(file, "old\n" + Divider + "memory = 999\n");

        OperationResult result;

        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = await Execute(root, "new\n" + Divider, null);
        }

        Assert.False(result.IsSuccess);
        Assert.Contains("memory = 999", await File.ReadAllTextAsync(file), StringComparison.Ordinal);
    }

    private async Task Render(string root, string template, string? previousRoot = null)
    {
        var result = await Execute(root, template, previousRoot);
        Assert.True(result.IsSuccess, string.Join("; ", result.Problems.Select(problem => $"{problem.Code} {problem.Detail}")));
    }

    private static Task<OperationResult> Execute(string root, string template, string? previousRoot)
    {
        var parameters = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["root"] = root,
            ["template"] = "tool.ini.template",
            ["target"] = Path.Combine(root, "tool.ini"),
        };

        if (previousRoot is not null)
        {
            parameters["previousRoot"] = previousRoot;
        }

        return new StepExecutor(new ShippedTemplates(("tool.ini.template", template)), NullLogger<StepExecutor>.Instance).ExecuteAsync(new ResolvedStep
        {
            Kind = "renderTemplate",
            Label = "0:renderTemplate",
            Parameters = parameters,
        });
    }

    private sealed class ShippedTemplates(params (string Name, string Content)[] templates) : IDeclarationSource
    {
        private readonly Dictionary<string, string> _templates =
            templates.ToDictionary(t => t.Name, t => t.Content, StringComparer.Ordinal);

        /// <inheritdoc />
        public Task<IReadOnlyDictionary<string, string>> ReadAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<string, string>>(
                new Dictionary<string, string>(StringComparer.Ordinal));

        /// <inheritdoc />
        public Task<string?> ReadProjectTypesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(null);

        public Task<string?> ReadTemplateAsync(string name, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(_templates.TryGetValue(name, out var content) ? content : null);
    }
}
