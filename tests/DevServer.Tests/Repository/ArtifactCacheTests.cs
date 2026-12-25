using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Capabilities;
using DevServer.Core.Domain;
using DevServer.Core.Results;
using DevServer.Infrastructure.Repository;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Repository;

/// <summary>
/// The one type that decides the cache layout (14-SOLUTION_ARCHITECTURE.md §12.6).
/// </summary>
/// <remarks>
/// <para>
/// The test that matters most in this file is the one that retrieves an artifact for real
/// and then asks the cache where it should be. Two pieces of code composing the same path
/// is the defect the split exists to prevent, and "both classes were written carefully" is
/// not a thing a build can check — the agreement has to be pinned by an assertion, or it
/// survives exactly until someone changes one of them.
/// </para>
/// <para>
/// Nothing here touches the network. Every response comes from a stub
/// <see cref="HttpMessageHandler"/> and every file lives in a temporary directory obtained
/// at run time: a path written into a test is a path that exists on one machine.
/// </para>
/// </remarks>
public sealed class ArtifactCacheTests
{
    private const string Location = "https://dist.example.test/tool-1.0.zip";
    private const string Reference = "tool/1.0";
    private const string Version = "1.0";

    [Fact]
    public async Task Presence_is_false_for_an_absent_artifact_and_true_for_a_present_one()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var cache = new FileArtifactCache(paths);

        Assert.False(await cache.ContainsAsync(Tool, Version, Location));

        var path = cache.ResolvePath(Tool, Version, Location);
        Assert.NotNull(path);

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, Content);

        Assert.True(await cache.ContainsAsync(Tool, Version, Location));
    }

    [Fact]
    public async Task What_is_kept_is_listed_by_version_and_goes_one_by_one()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var cache = new FileArtifactCache(paths);
        Assert.Empty(await cache.ListAsync());

        foreach (var (file, size) in new[] { (@"one\1.0\a.zip", 10), (@"one\1.0\part\b.zip", 5), (@"one\2.0\a.zip", 40), (@"two\1.0\c.zip", 1) })
        {
            var path = Path.Combine(paths.DefaultDownloadDirectory, file);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllBytesAsync(path, new byte[size]);
        }

        Assert.Equal(
            [new KeptDownload("one", "2.0", 40), new KeptDownload("one", "1.0", 15), new KeptDownload("two", "1.0", 1)], await cache.ListAsync());

        // A name that leads out of the folder is not one of those that are listed.
        Assert.Equal(16, await cache.RemoveAsync([new KeptDownload("one", "1.0", 15), new KeptDownload("two", "1.0", 1), new KeptDownload("..", "x", 1)]));

        Assert.Equal([new KeptDownload("one", "2.0", 40)], await cache.ListAsync());
        Assert.False(Directory.Exists(Path.Combine(paths.DefaultDownloadDirectory, "two")));
    }

    [Fact]
    public async Task Presence_is_all_it_reports()
    {
        // §12.6. The file planted here is not the artifact and could never verify, and the
        // cache says it is present anyway — because presence is the only question it is
        // able to answer. A cache that could pronounce something verified would be a second
        // trust root, and putting a file in a folder would be the cheapest way to install
        // arbitrary content (C45).
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var cache = new FileArtifactCache(paths);

        var path = cache.ResolvePath(Tool, Version, Location)!;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, Encoding.UTF8.GetBytes("planted"));

        Assert.True(await cache.ContainsAsync(Tool, Version, Location));

        // And the retrieval that follows still refuses it. "Present" never became "usable".
        var handler = new StubHandler(Content);
        var source = CreateSource(paths, handler);

        var result = await source.RetrieveAsync(Request());

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, problem => problem.Code == ProblemCodes.RepositoryHashMismatch);
    }

    [Fact]
    public void An_identity_that_would_escape_the_cache_root_resolves_to_null()
    {
        // The identifier, the version and the file name all originate outside this process.
        // Sanitized instead of refused, this version would decide where a downloaded file
        // lands, and nothing would report that anything had produced it.
        using var directory = new TemporaryDirectory();
        var cache = new FileArtifactCache(new TestAppPaths(directory));

        Assert.Null(cache.ResolvePath(Tool, "../../escape", Location));
    }

    [Fact]
    public async Task An_escaping_identity_is_never_reported_as_present()
    {
        // The file exists; the path to it is still refused. Answering from a path outside
        // the root would let anything on the machine be reported as a cached artifact.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var cache = new FileArtifactCache(paths);

        var planted = Path.Combine(directory.Path, "escape", "tool", "tool-1.0.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(planted)!);
        await File.WriteAllBytesAsync(planted, Content);

        Assert.False(await cache.ContainsAsync(Tool, "../../escape/tool", Location));
    }

    [Fact]
    public void A_location_that_ends_in_no_usable_file_name_resolves_to_null()
    {
        using var directory = new TemporaryDirectory();
        var cache = new FileArtifactCache(new TestAppPaths(directory));

        Assert.Null(cache.ResolvePath(Tool, Version, "https://dist.example.test/"));

        // A name the file system cannot hold is refused rather than rewritten into one it
        // can: a rewritten name is a second layout, and the next lookup composes the first.
        Assert.Null(cache.ResolvePath(Tool, Version, "tool<1.0>.zip"));
    }

    [Fact]
    public async Task Resolve_path_agrees_with_where_the_source_actually_writes()
    {
        // The whole reason the layout was split out. Availability reporting asks the cache
        // where an artifact would be; retrieval writes it. If those two answers are
        // composed independently they agree here and disagree on the machine of whoever
        // changed their download directory — every artifact fetched again, no fault
        // reported, nothing to point at.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var cache = new FileArtifactCache(paths);

        Assert.False(await cache.ContainsAsync(Tool, Version, Location));

        var source = CreateSource(paths, new StubHandler(Content));

        var result = await source.RetrieveAsync(Request());

        Assert.True(result.IsSuccess);
        Assert.Equal(cache.ResolvePath(Tool, Version, Location), result.Value!.LocalPath);

        // And what the source wrote is what the cache now reports, without opening it.
        Assert.True(await cache.ContainsAsync(Tool, Version, Location));
    }

    [Fact]
    public async Task A_cache_path_the_source_cannot_form_is_reported_rather_than_repaired()
    {
        // The refusal still travels as a reported condition with its own code, exactly as
        // it did when the source composed the path itself. A refusal that turned into a
        // silent download to somewhere else would be the sanitizing this contract forbids.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var handler = new StubHandler(Content);
        var source = CreateSource(paths, handler);

        var result = await source.RetrieveAsync(Request("https://dist.example.test/"));

        Assert.False(result.IsSuccess);

        var problem = Assert.Single(result.Problems);
        Assert.Equal(ProblemCodes.RepositoryCachePathRejected, problem.Code);

        Assert.Equal(0, handler.Calls);
        Assert.False(Directory.Exists(paths.DefaultDownloadDirectory));
    }

    [Fact]
    public async Task The_cache_root_is_the_application_download_directory_and_no_other_folder()
    {
        // CR-6 defines the Local Cache Repository as the application's own download
        // directory, so that is the one root this type composes from — and a definition in
        // repositories.json naming somewhere else is refused by the definitions store
        // rather than quietly honoured or quietly dropped (see
        // RepositoryDefinitionStoreTests). This pins the half that lives here: an artifact
        // sitting in another folder is not the cached artifact, however plausible the
        // folder's name.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var cache = new FileArtifactCache(paths);

        var elsewhere = Path.Combine(directory.Path, "elsewhere", "tool", Version, "tool-1.0.zip");
        Directory.CreateDirectory(Path.GetDirectoryName(elsewhere)!);
        await File.WriteAllBytesAsync(elsewhere, Content);

        // The same identity, the same version, the same file name — in a different folder.
        // Reported as present, it would mean the cache answered from a directory the
        // retrieval never writes to, which is the drift the single layout exists to stop.
        Assert.False(await cache.ContainsAsync(Tool, Version, Location));

        var resolved = cache.ResolvePath(Tool, Version, Location);
        Assert.NotNull(resolved);
        Assert.StartsWith(
            paths.DefaultDownloadDirectory + Path.DirectorySeparatorChar,
            resolved,
            StringComparison.OrdinalIgnoreCase);

        // And the artifact under the application's own directory is the one it finds.
        Directory.CreateDirectory(Path.GetDirectoryName(resolved)!);
        await File.WriteAllBytesAsync(resolved, Content);

        Assert.True(await cache.ContainsAsync(Tool, Version, Location));
    }

    [Fact]
    public async Task A_download_is_shown_while_it_runs_and_a_file_from_the_cache_is_none()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var downloads = new Downloads();
        var seen = new List<DownloadState>();
        var changes = 0;
        downloads.Changed += (_, _) => changes++;
        var source = CreateSource(paths, new StubHandler(Content), downloads);

        // Reported from inside the transfer.
        await source.RetrieveAsync(Request(), new Now(() => seen.AddRange(downloads.Current)));

        Assert.Equal((Tool, Version, new Uri(Location)), (seen[0].Subject.Package!.Value, seen[0].Subject.Version, seen[0].Address));
        Assert.Equal((Content.Length, false), (seen[0].BytesReceived, seen[0].IsChecking));
        Assert.True(seen[^1].IsChecking);
        Assert.Empty(downloads.Current);
        Assert.Equal(2, changes);

        Assert.True((await source.RetrieveAsync(Request())).Value!.FromCache);
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task A_download_stopped_on_its_page_is_no_failure_and_leaves_nothing()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var downloads = new Downloads();
        var source = CreateSource(paths, new Waiting(() => downloads.Stop(downloads.Current[0].Id)), downloads);

        var result = await source.RetrieveAsync(Request());

        Assert.True(result.IsCancelled);
        Assert.Empty(downloads.Current);
        Assert.False(await new FileArtifactCache(paths).ContainsAsync(Tool, Version, Location));
    }

    /// <summary>A server that does not answer.</summary>
    private sealed class Waiting(Action asked) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            asked();
            await Task.Delay(Timeout.Infinite, cancellationToken);
            throw new InvalidOperationException();
        }
    }

    private sealed class Now(Action report) : IProgress<RetrievalProgress>
    {
        public void Report(RetrievalProgress value) => report();
    }

    /// <summary>The bytes these tests treat as the vendor's file.</summary>
    private static byte[] Content { get; } = Encoding.UTF8.GetBytes("the vendor's archive");

    /// <summary>The one identity these tests use.</summary>
    private static PackageId Tool =>
        PackageId.TryCreate("tool", out var id)
            ? id.Value
            : throw new InvalidOperationException("The test used an identifier its own type rejects.");

    /// <summary>A request for the one artifact these tests use.</summary>
    private static ArtifactRequest Request(string location = Location) => new()
    {
        PackageId = Tool,
        Version = Version,
        Location = location,
        IntegrityReference = Reference,
    };

    /// <summary>A source over a stub transport and an index that expects <see cref="Content"/>.</summary>
    private static HttpArtifactSource CreateSource(IAppPaths paths, HttpMessageHandler handler, IDownloads? downloads = null) =>
        new(new HttpClient(handler), new StubIntegrityIndex(), paths, NullLogger<HttpArtifactSource>.Instance, downloads: downloads);

    /// <summary>The digest the index records for these bytes.</summary>
    private static string Sha256Hex(byte[] content) =>
        Convert.ToHexString(SHA256.HashData(content)).ToLowerInvariant();

    /// <summary>A transport that answers from memory and counts what it was asked for.</summary>
    /// <remarks>
    /// The call count is what proves a refusal happened before anything was sent. A
    /// refusal reported after the request was already on the wire is not a refusal.
    /// </remarks>
    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly byte[] _content;

        public StubHandler(byte[] content) => _content = content;

        /// <summary>How many requests reached the transport.</summary>
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(_content),
                RequestMessage = request,
            };

            return Task.FromResult(response);
        }
    }

    /// <summary>A trust root holding the digest of <see cref="Content"/>.</summary>
    private sealed class StubIntegrityIndex : IIntegrityIndex
    {
        public Task<OperationResult<ArtifactIntegrity>> LookupAsync(
            string reference,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(OperationResult<ArtifactIntegrity>.Success(new ArtifactIntegrity
            {
                Reference = reference,
                Algorithm = "sha256",
                Hash = Sha256Hex(Content),
            }));
    }
}
