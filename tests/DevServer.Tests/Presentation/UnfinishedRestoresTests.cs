using DevServer.App.Presentation;
using DevServer.App.Services;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Presentation;

/// <summary>What the next start says about a restore that was cut off.</summary>
public sealed class UnfinishedRestoresTests
{
    private static readonly PackageId Acme = PackageId.TryCreate("acme", out var id) ? id.Value : default;

    private readonly FakeDatabaseBackups _backups = new();
    private readonly FakeDatabases _databases = new();
    private readonly FakeSuppliedServiceControl _services = new();
    private readonly FakeDialogService _dialogs = new();

    private Task OfferAsync() =>
        new UnfinishedRestores(_backups, _databases, _services, _dialogs, NullLogger<UnfinishedRestores>.Instance).OfferAsync();

    [Fact]
    public async Task Without_one_nothing_is_said()
    {
        await OfferAsync();

        Assert.Empty(_dialogs.Choices);
        Assert.Empty(_backups.Operations);
    }

    [Fact]
    public async Task It_names_the_database_and_puts_the_copy_back_once_the_user_agrees()
    {
        _databases.Add(Acme, "1", running: false);
        _backups.Unfinished.Add(new UnfinishedRestore(Acme, "1", "shop", "saved.sql.gz"));
        _dialogs.Chosen = () => DialogAnswer.Confirmed;

        await OfferAsync();

        Assert.Contains("shop", Assert.Single(_dialogs.Choices).Message, StringComparison.Ordinal);
        Assert.Equal(["acme"], _services.Started);
        Assert.Equal(["put saved.sql.gz back into 1"], _backups.Operations);
        Assert.Contains("shop", Assert.Single(_dialogs.Messages).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Left_as_it_is_it_is_not_asked_about_again()
    {
        _backups.Unfinished.Add(new UnfinishedRestore(Acme, "1", "shop", "saved.sql.gz"));

        await OfferAsync();

        Assert.Equal(["forget shop"], _backups.Operations);
        Assert.Empty(_services.Started);
    }

    [Fact]
    public async Task Closed_without_an_answer_it_is_asked_again_at_the_next_start()
    {
        _backups.Unfinished.Add(new UnfinishedRestore(Acme, "1", "shop", "saved.sql.gz"));
        _dialogs.Chosen = () => DialogAnswer.None;

        await OfferAsync();

        Assert.Empty(_backups.Operations);
    }

    [Fact]
    public async Task Without_a_copy_the_user_still_hears_which_database_it_was()
    {
        _backups.Unfinished.Add(new UnfinishedRestore(Acme, "1", "shop", null));

        await OfferAsync();

        Assert.Empty(_dialogs.Choices);
        Assert.Contains("shop", Assert.Single(_dialogs.Errors).Message, StringComparison.Ordinal);
        Assert.Equal(["forget shop"], _backups.Operations);
    }

    [Fact]
    public async Task What_cannot_be_put_back_is_not_forgotten()
    {
        _databases.Add(Acme, "1", running: true);
        _backups.Unfinished.Add(new UnfinishedRestore(Acme, "1", "shop", "saved.sql.gz"));
        _backups.Unfinished.Add(new UnfinishedRestore(Acme, "gone", "blog", "other.sql.gz"));
        _backups.Refusal = Problem.Error(ProblemCodes.DatabaseCommandFailed);
        _dialogs.Chosen = () => DialogAnswer.Confirmed;

        await OfferAsync();

        Assert.Equal(["put saved.sql.gz back into 1"], _backups.Operations);
        Assert.Equal(2, _dialogs.Errors.Count);
    }
}
