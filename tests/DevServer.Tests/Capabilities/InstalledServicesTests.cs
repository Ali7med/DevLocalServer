using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Xunit;

namespace DevServer.Tests.Capabilities;

/// <summary>The one answer to what is installed, with its settings.</summary>
public sealed class InstalledServicesTests
{
    private static readonly PackageId Web = Id("web");
    private static readonly PackageId Runtime = Id("runtime");
    private static readonly PackageId Gone = Id("gone");

    private readonly FakePackageConfigurationStore _configuration = new();
    private readonly FakeVersionManager _versions = new()
    {
        Installed = new Dictionary<PackageId, IReadOnlyList<InstallationRecord>>
        {
            [Gone] = [FakeVersionManager.Record(Gone, "1")],
            [Runtime] = [FakeVersionManager.Record(Runtime, "2"), FakeVersionManager.Record(Runtime, "1")],
            [Web] = [FakeVersionManager.Record(Web, "3")],
        },
    };

    private static PackageId Id(string value) => PackageId.TryCreate(value, out var id) ? id.Value : default;

    private InstalledServices Installed() => new(
        new FakePackageIndexSource
        {
            Packages = [FakePackageIndexSource.Summary("web") with { Name = "Web server" }, FakePackageIndexSource.Summary("runtime") with { Name = "Runtime" }],
        },
        _versions,
        _configuration);

    [Fact]
    public async Task Everything_is_named_and_in_the_order_of_the_catalog_and_costs_one_question()
    {
        var all = await Installed().ListAsync();

        Assert.Equal(["Web server 3", "Runtime 2", "Runtime 1", "gone 1"], all.Select(entry => entry.Title));
        Assert.Null(all[^1].Package);
        Assert.Equal(1, _versions.AllAsked);
        Assert.Empty(_versions.Queries);
    }

    [Fact]
    public async Task The_settings_of_each_version_come_with_it_and_one_without_them_is_still_there()
    {
        var record = _versions.Installed[Runtime][0];
        _configuration.With(
            new PackageConfiguration
            {
                PackageId = Runtime, Version = "2", DeclarationRevision = "1", Values = new Dictionary<string, string> { ["port"] = "9000" },
            },
            record.InstallRoot);

        var versions = await Installed().OfAsync(Runtime);

        Assert.Equal("9000", versions[0].Subject.ConfigurationValues["port"]);
        Assert.Same(record, versions[0].Record);
        Assert.Empty(versions[1].Subject.ConfigurationValues);
        Assert.Equal(ProblemCodes.PackageConfigurationMissing, Assert.Single(versions[1].Settings.Problems).Code);
    }

    [Fact]
    public async Task A_reading_that_was_stopped_is_no_answer()
    {
        // The settings store answers a stopped reading with a result, which looked like an installation without settings.
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Installed().ListAsync(stop.Token));
    }
}
