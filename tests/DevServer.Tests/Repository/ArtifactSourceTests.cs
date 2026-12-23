using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Repository;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Repository;

/// <summary>
/// The retrieval half of the trust chain (14-SOLUTION_ARCHITECTURE.md §12.5, §12.6).
/// </summary>
/// <remarks>
/// <para>
/// Nothing here touches the network. Every response comes from a stub
/// <see cref="HttpMessageHandler"/> and every file lives in a temporary directory: a test
/// that reaches a real distribution point is a test that fails when the build machine is
/// offline, that fails when a vendor moves a file, and that gets deleted the second time
/// it does either.
/// </para>
/// <para>
/// The assertions are mostly about what is <em>not</em> there afterwards. Every refusal
/// checks the cache as well as the result, because the failure this path exists to prevent
/// is not "the caller was told no" — it is "the caller was told no and the bytes stayed on
/// the machine, where the next run treats them as a cache hit".
/// </para>
/// </remarks>
public sealed class ArtifactSourceTests
{
    private const string Location = "https://dist.example.test/tool-1.0.zip";
    private const string FileName = "tool-1.0.zip";
    private const string Reference = "tool/1.0";
    private const string Version = "1.0";

    [Fact]
    public async Task Plain_http_location_is_refused_and_named()
    {
        // CR-6: refused, not upgraded. Silently rewriting the scheme would leave the
        // declaration saying http forever, and the next version added under the same
        // distribution point would inherit the mistake unnoticed.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var handler = new StubHandler(_ => Ok(Content));
        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(RequestFor("http://dist.example.test/tool-1.0.zip"));

        Assert.False(result.IsSuccess);

        var problem = Assert.Single(result.Problems);
        Assert.Equal(ProblemCodes.RepositoryLocationNotHttps, problem.Code);

        // The report names the offending location: the fix is an edit to one declaration,
        // and a report that does not say which one cannot be acted on.
        Assert.Contains("http://dist.example.test/tool-1.0.zip", problem.Detail, StringComparison.Ordinal);

        Assert.Equal(0, handler.Calls);
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task Each_file_is_asked_for_on_a_connection_of_its_own()
    {
        // Found 2026-12-23 by downloading two files in a row from xdebug.org: its server garbles
        // whatever is asked for next on a connection that has carried a file.
        using var directory = new TemporaryDirectory();
        bool? closes = null;

        var handler = new StubHandler(request =>
        {
            closes = request.Headers.ConnectionClose;
            return Ok(Content);
        });

        var source = CreateSource(new TestAppPaths(directory), StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        Assert.True((await source.RetrieveAsync(RequestFor())).IsSuccess);
        Assert.True(closes);
    }

    [Fact]
    public async Task Redirect_onto_an_unencrypted_transport_is_refused()
    {
        // The declaration was right and the server was not. Checked on the response as
        // well as the request, so the guarantee is one this class states rather than one
        // it inherits from whichever handler the composition root happened to build.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        var handler = new StubHandler(_ =>
        {
            var response = Ok(Content);
            response.RequestMessage = new HttpRequestMessage(
                HttpMethod.Get, "http://mirror.example.test/tool-1.0.zip");

            return response;
        });

        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(RequestFor());

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryTransportInsecure);
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task Bytes_that_do_not_match_the_index_are_refused_and_leave_nothing_behind()
    {
        // §12.5 rule 3. A rejected artifact kept anywhere under the cache root is a
        // poisoned cache: the next run finds it, and only its hash stands between it and
        // being extracted.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var handler = new StubHandler(_ => Ok(Encoding.UTF8.GetBytes("something else entirely")));
        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(RequestFor());

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryHashMismatch);
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task A_missing_index_entry_fails_rather_than_passes()
    {
        // "No hash recorded, so anything matches" is how a verified installer becomes an
        // unverified one. Nothing is even fetched: an artifact whose expected hash is
        // unavailable cannot become verified later.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var handler = new StubHandler(_ => Ok(Content));
        var source = CreateSource(paths, StubIntegrityIndex.Missing(), handler);

        var result = await source.RetrieveAsync(RequestFor());

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryIntegrityEntryMissing);
        Assert.Equal(0, handler.Calls);
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task An_algorithm_this_build_does_not_implement_is_refused_not_substituted()
    {
        // The entry carries a hash this build could compute under a different name. If the
        // algorithm were ignored and SHA-256 used anyway, this file would verify — against
        // a rule nobody wrote down and a digest nobody published.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var handler = new StubHandler(_ => Ok(Content));

        var integrity = new ArtifactIntegrity
        {
            Reference = Reference,
            Algorithm = "sha1",
            Hash = Sha256Hex(Content),
        };

        var source = CreateSource(paths, StubIntegrityIndex.Answering(integrity), handler);

        var result = await source.RetrieveAsync(RequestFor());

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryUnsupportedAlgorithm);
        Assert.Equal(0, handler.Calls);
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task A_cache_hit_is_verified_and_a_mismatching_cached_file_is_refused()
    {
        // The cache is a location, not a second trust root (§12.6). A cached file that is
        // served without verification makes the cache directory the cheapest way to get
        // arbitrary content extracted on the machine.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var cachePath = ExpectedCachePath(paths);

        Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
        await File.WriteAllBytesAsync(cachePath, Encoding.UTF8.GetBytes("planted"));

        var handler = new StubHandler(_ => Ok(Content));
        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(RequestFor());

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryHashMismatch);

        // Refused, not quietly replaced by a fresh download: a planted file under the
        // cache root is something the user has to be told about, not something to route
        // around.
        Assert.Equal(0, handler.Calls);
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task A_cache_hit_that_verifies_is_served_without_the_network()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var cachePath = ExpectedCachePath(paths);

        Directory.CreateDirectory(Path.GetDirectoryName(cachePath)!);
        await File.WriteAllBytesAsync(cachePath, Content);

        var handler = new StubHandler(_ => Ok(Content));
        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(RequestFor());

        Assert.True(result.IsSuccess);
        Assert.Equal(0, handler.Calls);
        Assert.True(result.Value!.FromCache);
        Assert.Equal(cachePath, result.Value.LocalPath);
        Assert.Equal(Sha256Hex(Content), result.Value.Hash);
    }

    [Fact]
    public async Task A_recorded_size_is_checked_before_the_hash_is_computed()
    {
        // The common accident is a truncated transfer or an error page saved under an
        // archive's name. Reported as what it is, instead of as a digest mismatch that
        // says nothing about why the bytes differ.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var handler = new StubHandler(_ => Ok(Content));

        var integrity = new ArtifactIntegrity
        {
            Reference = Reference,
            Algorithm = "sha256",
            Hash = Sha256Hex(Content),
            SizeInBytes = Content.Length + 4096,
        };

        var source = CreateSource(paths, StubIntegrityIndex.Answering(integrity), handler);

        var result = await source.RetrieveAsync(RequestFor());

        Assert.False(result.IsSuccess);

        var problem = Assert.Single(result.Problems);
        Assert.Equal(ProblemCodes.RepositorySizeMismatch, problem.Code);
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task A_verified_download_is_cached_and_reported_as_not_from_cache()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var handler = new StubHandler(_ => Ok(Content));

        var integrity = new ArtifactIntegrity
        {
            Reference = Reference,
            Algorithm = "sha256",
            Hash = Sha256Hex(Content),
            SizeInBytes = Content.Length,
        };

        var source = CreateSource(paths, StubIntegrityIndex.Answering(integrity), handler);

        var result = await source.RetrieveAsync(RequestFor());

        Assert.True(result.IsSuccess);
        Assert.False(result.Value!.FromCache);
        Assert.Equal(ExpectedCachePath(paths), result.Value.LocalPath);
        Assert.Equal(Content, await File.ReadAllBytesAsync(result.Value.LocalPath));

        // Exactly one file: the artifact. A leftover partial file beside it would be
        // indistinguishable from a second artifact to anyone reading the directory.
        Assert.Equal(new[] { ExpectedCachePath(paths) }, CachedFiles(paths));
    }

    [Fact]
    public async Task A_non_success_status_is_reported_and_nothing_is_cached()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(RequestFor());

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryRetrievalFailed);
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task A_signed_file_is_accepted_when_its_vendor_signed_it()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var signed = OpenPgpSignatureTests.Signed;
        var integrity = IntegrityFor(signed) with { Signature = OpenPgpSignatureTests.Signature };
        var source = CreateSource(paths, StubIntegrityIndex.Answering(integrity), new StubHandler(_ => Ok(signed)));

        Assert.True((await source.RetrieveAsync(RequestFor())).IsSuccess);
    }

    [Fact]
    public async Task A_vendor_that_publishes_only_a_signature_is_verified_by_it_alone()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var signed = OpenPgpSignatureTests.Signed;
        var integrity = IntegrityFor(signed) with { Hash = null, SizeInBytes = null, Signature = OpenPgpSignatureTests.Signature };
        var other = Encoding.UTF8.GetBytes("a file the vendor never signed");

        Assert.True((await CreateSource(paths, StubIntegrityIndex.Answering(integrity), new StubHandler(_ => Ok(signed)))
            .RetrieveAsync(RequestFor())).IsSuccess);

        using var second = new TemporaryDirectory();
        var refused = await CreateSource(
            new TestAppPaths(second), StubIntegrityIndex.Answering(integrity), new StubHandler(_ => Ok(other)))
            .RetrieveAsync(RequestFor());

        Assert.Equal(ProblemCodes.RepositorySignatureInvalid, Assert.Single(refused.Problems).Code);
    }

    [Fact]
    public async Task An_entry_with_neither_a_digest_nor_a_signature_verifies_nothing()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var file = OpenPgpSignatureTests.Signed;
        var integrity = IntegrityFor(file) with { Hash = null };
        var source = CreateSource(paths, StubIntegrityIndex.Answering(integrity), new StubHandler(_ => Ok(file)));

        var result = await source.RetrieveAsync(RequestFor());

        Assert.Equal(ProblemCodes.RepositoryIntegrityEntryInvalid, Assert.Single(result.Problems).Code);
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task A_matching_hash_does_not_excuse_a_signature_that_does_not_verify()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var other = Encoding.UTF8.GetBytes("a file the vendor never signed");
        var integrity = IntegrityFor(other) with { Signature = OpenPgpSignatureTests.Signature };
        var source = CreateSource(paths, StubIntegrityIndex.Answering(integrity), new StubHandler(_ => Ok(other)));

        var result = await source.RetrieveAsync(RequestFor());

        Assert.Equal(ProblemCodes.RepositorySignatureInvalid, Assert.Single(result.Problems).Code);
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task Progress_is_reported_and_verification_is_its_own_phase()
    {
        // Hashing a large archive is separately slow. A transfer that appears finished
        // while the application is still working looks like a hang, and the user's next
        // action is to kill it half way through an installation.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var payload = Payload(256 * 1024);
        var handler = new StubHandler(_ => Ok(payload));
        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(payload)), handler);

        var progress = new ProgressRecorder();

        var result = await source.RetrieveAsync(RequestFor(), progress);

        Assert.True(result.IsSuccess);

        var transfer = progress.Reports.Where(r => !r.Verifying).ToArray();
        Assert.NotEmpty(transfer);
        Assert.Equal<long>(payload.Length, transfer[^1].BytesReceived);
        Assert.Equal<long?>(payload.Length, transfer[^1].TotalBytes);

        Assert.Contains(progress.Reports, r => r.Verifying);
    }

    [Fact]
    public async Task Cancelling_part_way_leaves_nothing_a_later_run_would_treat_as_a_cache_hit()
    {
        // The file a cancelled transfer wrote is a truncated one. Under the cache path it
        // would be found by the next run, hashed, and reported as a mismatch against a
        // vendor whose file was never wrong — with no way to tell that story apart from a
        // genuinely corrupted download.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var payload = Payload(256 * 1024);
        var handler = new StubHandler(_ => Ok(payload));
        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(payload)), handler);

        using var cancellation = new CancellationTokenSource();
        var progress = new ProgressRecorder(_ => cancellation.Cancel());

        var result = await source.RetrieveAsync(RequestFor(), progress, cancellation.Token);

        Assert.True(result.IsCancelled);
        Assert.False(File.Exists(ExpectedCachePath(paths)));

        // Not merely "no file under the final name": no file at all. A partial left under
        // any name is a file nobody knows about until it fills the disk.
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task What_a_killed_download_left_is_cleared_and_a_running_one_is_not_touched()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var file = ExpectedCachePath(paths);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);

        var abandoned = file + ".partial-old";
        var running = file + ".partial-new";
        await File.WriteAllTextAsync(abandoned, "half");
        await File.WriteAllTextAsync(running, "half");
        File.SetLastWriteTimeUtc(abandoned, DateTime.UtcNow.AddHours(-2));

        var result = await CreateSource(
            paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), new StubHandler(_ => Ok(Content)))
            .RetrieveAsync(RequestFor());

        Assert.True(result.IsSuccess);
        Assert.False(File.Exists(abandoned));
        Assert.True(File.Exists(running));
    }

    [Fact]
    public async Task A_server_that_goes_silent_is_given_up_and_the_next_address_is_used()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var asked = new List<string>();
        var handler = AnswerFirstWith(
            () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new SilentAfterStart()) },
            asked);
        var source = CreateSource(
            paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler, TimeSpan.FromMilliseconds(200));

        var result = await source.RetrieveAsync(RequestWithAlternative()).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.True(result.IsSuccess);
        Assert.Equal([Location, Alternative], asked);
        Assert.Single(CachedFiles(paths));
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Gone)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    public async Task An_address_that_no_longer_has_the_file_gives_way_to_the_next(HttpStatusCode status)
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var asked = new List<string>();
        var handler = AnswerFirstWith(() => new HttpResponseMessage(status), asked);
        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(RequestWithAlternative());

        Assert.True(result.IsSuccess);
        Assert.Equal([Location, Alternative], asked);
        Assert.Equal(Sha256Hex(Content), result.Value!.Hash);

        // Cached under the name of the first address, which is where the next run looks.
        Assert.Equal(new[] { ExpectedCachePath(paths) }, CachedFiles(paths));
    }

    [Fact]
    public async Task An_unreachable_host_gives_way_to_the_next_address()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var asked = new List<string>();
        var handler = AnswerFirstWith(() => throw new HttpRequestException("No such host is known."), asked);
        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(RequestWithAlternative());

        Assert.True(result.IsSuccess);
        Assert.Equal([Location, Alternative], asked);
    }

    [Fact]
    public async Task A_connection_that_drops_part_way_gives_way_to_the_next_address()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var asked = new List<string>();
        var handler = AnswerFirstWith(
            () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new DroppedStream()) },
            asked);
        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(RequestWithAlternative());

        Assert.True(result.IsSuccess);
        Assert.Equal([Location, Alternative], asked);
        Assert.Equal(new[] { ExpectedCachePath(paths) }, CachedFiles(paths));
    }

    [Fact]
    public async Task Wrong_bytes_are_discarded_and_the_next_address_is_tried()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var asked = new List<string>();
        var handler = AnswerFirstWith(() => Ok(Encoding.UTF8.GetBytes("something else entirely")), asked);
        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(RequestWithAlternative());

        Assert.True(result.IsSuccess);
        Assert.Equal([Location, Alternative], asked);
        Assert.Equal(Content, await File.ReadAllBytesAsync(result.Value!.LocalPath));
        Assert.Equal(new[] { ExpectedCachePath(paths) }, CachedFiles(paths));
    }

    [Fact]
    public async Task A_web_page_or_a_wrong_announced_size_is_refused_before_its_body_is_read()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        var handler = new StubHandler(request =>
        {
            var page = request.RequestUri!.AbsoluteUri == Location;
            var response = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new DroppedStream()) };

            response.Content.Headers.ContentType = new(page ? "text/html" : "application/zip");
            response.Content.Headers.ContentLength = page ? null : Content.Length + 1;

            return response;
        });

        var integrity = IntegrityFor(Content) with { SizeInBytes = Content.Length };
        var source = CreateSource(paths, StubIntegrityIndex.Answering(integrity), handler);

        var result = await source.RetrieveAsync(RequestWithAlternative());

        // Reading either body would have thrown and been reported as an interrupted transfer.
        Assert.Contains(result.Problems, p => p.Detail!.StartsWith("A web page", StringComparison.Ordinal));
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositorySizeMismatch);
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task When_every_address_fails_the_report_says_so_and_names_each()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.NotFound));
        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(RequestWithAlternative());

        Assert.False(result.IsSuccess);
        Assert.Equal(2, handler.Calls);

        // First, because the first problem is the one the screens describe.
        Assert.Equal(ProblemCodes.RepositoryAllLocationsFailed, result.Problems[0].Code);
        Assert.Contains(Location, result.Problems[0].Detail, StringComparison.Ordinal);
        Assert.Contains(Alternative, result.Problems[0].Detail, StringComparison.Ordinal);
        Assert.Equal(2, result.Problems.Count(p => p.Code == ProblemCodes.RepositoryRetrievalFailed));
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task When_every_address_fails_a_wrong_digest_is_still_what_the_user_reads()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var handler = new StubHandler(request => request.RequestUri!.AbsoluteUri == Location
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : Ok(Encoding.UTF8.GetBytes("something else entirely")));
        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(RequestWithAlternative());

        Assert.Equal(ProblemCodes.RepositoryHashMismatch, result.Problems[0].Code);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryAllLocationsFailed);
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task Cancelling_does_not_move_on_to_the_next_address()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        using var cancellation = new CancellationTokenSource();

        var handler = new StubHandler(_ =>
        {
            cancellation.Cancel();

            throw new OperationCanceledException(cancellation.Token);
        });

        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(RequestWithAlternative(), null, cancellation.Token);

        Assert.True(result.IsCancelled);
        Assert.Equal(1, handler.Calls);
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task A_cancelled_transfer_that_ends_as_a_dropped_connection_is_still_a_cancellation()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        using var cancellation = new CancellationTokenSource();

        var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new DroppedStream(cancellation.Cancel)),
        });

        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(RequestWithAlternative(), null, cancellation.Token);

        Assert.True(result.IsCancelled);
        Assert.Equal(1, handler.Calls);
        Assert.Empty(CachedFiles(paths));
    }

    [Fact]
    public async Task An_unencrypted_alternative_is_refused_before_anything_is_fetched()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var handler = new StubHandler(_ => Ok(Content));
        var source = CreateSource(paths, StubIntegrityIndex.Answering(IntegrityFor(Content)), handler);

        var result = await source.RetrieveAsync(
            RequestFor() with { AlternativeLocations = ["http://mirror.example.test/tool-1.0.zip"] });

        Assert.Equal(ProblemCodes.RepositoryLocationNotHttps, Assert.Single(result.Problems).Code);
        Assert.Equal(0, handler.Calls);
    }

    private const string Alternative = "https://mirror.example.test/other-name.zip";

    /// <summary>The usual request, with a second address to fall back to.</summary>
    private static ArtifactRequest RequestWithAlternative() =>
        RequestFor() with { AlternativeLocations = [Alternative] };

    /// <summary>A transport whose first address misbehaves and whose second has the file.</summary>
    private static StubHandler AnswerFirstWith(Func<HttpResponseMessage> first, List<string> asked) =>
        new(request =>
        {
            asked.Add(request.RequestUri!.AbsoluteUri);

            return asked.Count == 1 ? first() : Ok(Content);
        });

    /// <summary>A response body whose connection is lost on the first read.</summary>
    private sealed class DroppedStream(Action? onRead = null) : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            onRead?.Invoke();

            throw new IOException("The connection was reset.");
        }
    }

    /// <summary>The bytes most tests treat as the vendor's file.</summary>
    private static byte[] Content { get; } = Encoding.UTF8.GetBytes("the vendor's archive");

    /// <summary>Builds a source over a stub transport and a stub trust root.</summary>
    private static HttpArtifactSource CreateSource(
        IAppPaths paths,
        IIntegrityIndex index,
        HttpMessageHandler handler,
        TimeSpan? stallLimit = null) =>
        new(new HttpClient(handler), index, paths, NullLogger<HttpArtifactSource>.Instance, stallLimit);

    /// <summary>A request for the one artifact these tests use.</summary>
    private static ArtifactRequest RequestFor(string location = Location) => new()
    {
        PackageId = PackageId.TryCreate("tool", out var id)
            ? id.Value
            : throw new InvalidOperationException("The test used an identifier its own type rejects."),
        Version = Version,
        Location = location,
        IntegrityReference = Reference,
    };

    /// <summary>The index entry that matches <paramref name="content"/>.</summary>
    private static ArtifactIntegrity IntegrityFor(byte[] content) => new()
    {
        Reference = Reference,
        Algorithm = "sha256",
        Hash = Sha256Hex(content),
    };

    /// <summary>Where the source is expected to put this artifact.</summary>
    private static string ExpectedCachePath(TestAppPaths paths) =>
        Path.Combine(paths.DefaultDownloadDirectory, "tool", Version, FileName);

    /// <summary>Every file anywhere under the cache root, including partial ones.</summary>
    private static string[] CachedFiles(TestAppPaths paths) =>
        Directory.Exists(paths.DefaultDownloadDirectory)
            ? Directory.GetFiles(paths.DefaultDownloadDirectory, "*", SearchOption.AllDirectories)
            : [];

    /// <summary>A response carrying <paramref name="content"/> and its length.</summary>
    private static HttpResponseMessage Ok(byte[] content) =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(content) };

    /// <summary>Content large enough to be transferred in several reads.</summary>
    private static byte[] Payload(int size)
    {
        var bytes = new byte[size];

        for (var index = 0; index < size; index++)
        {
            bytes[index] = (byte)(index % 251);
        }

        return bytes;
    }

    /// <summary>The digest the index would record for these bytes.</summary>
    private static string Sha256Hex(byte[] content) =>
        Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    /// <summary>A transport that answers from memory and counts what it was asked for.</summary>
    /// <remarks>
    /// The call count is what proves the cache was consulted first: "verified from the
    /// cache" and "downloaded again and verified" produce the same result object and
    /// differ only in whether anything was sent.
    /// </remarks>
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _respond;

        public StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) => _respond = respond;

        /// <summary>How many requests reached the transport.</summary>
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;

            var response = _respond(request);
            response.RequestMessage ??= request;

            return Task.FromResult(response);
        }
    }

    /// <summary>A server that sends the start of a file and then says nothing more.</summary>
    private sealed class SilentAfterStart : Stream
    {
        private bool _started;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (_started)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            _started = true;
            return 1;
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>A trust root with one prepared answer.</summary>
    private sealed class StubIntegrityIndex : IIntegrityIndex
    {
        private readonly OperationResult<ArtifactIntegrity> _answer;

        private StubIntegrityIndex(OperationResult<ArtifactIntegrity> answer) => _answer = answer;

        /// <summary>An index that holds the given entry.</summary>
        public static StubIntegrityIndex Answering(ArtifactIntegrity integrity) =>
            new(OperationResult<ArtifactIntegrity>.Success(integrity));

        /// <summary>An index that holds nothing for the reference asked about.</summary>
        public static StubIntegrityIndex Missing() =>
            new(OperationResult<ArtifactIntegrity>.Failure(
                Problem.Error(ProblemCodes.RepositoryIntegrityEntryMissing, component: Reference)));

        public Task<OperationResult<ArtifactIntegrity>> LookupAsync(
            string reference,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(_answer);
    }

    /// <summary>Records progress reports, and can act on each one as it arrives.</summary>
    /// <remarks>
    /// Not <c>Progress&lt;T&gt;</c>: that type posts to a synchronization context, so the
    /// reports would arrive after the assertions and the cancellation test would never
    /// cancel anything.
    /// </remarks>
    private sealed class ProgressRecorder : IProgress<RetrievalProgress>
    {
        private readonly Action<RetrievalProgress>? _onReport;

        public ProgressRecorder(Action<RetrievalProgress>? onReport = null) => _onReport = onReport;

        /// <summary>Every report, in order.</summary>
        public List<RetrievalProgress> Reports { get; } = [];

        public void Report(RetrievalProgress value)
        {
            Reports.Add(value);
            _onReport?.Invoke(value);
        }
    }
}
