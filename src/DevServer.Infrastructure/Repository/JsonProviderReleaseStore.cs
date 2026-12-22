using System.IO;
using DevServer.Core.Abstractions;
using DevServer.Core.Domain;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Repository;

/// <summary>Keeps the versions the last check found, in one file beside the application's data.</summary>
internal sealed class JsonProviderReleaseStore : IProviderReleaseStore
{
    private readonly IJsonFileStore _files;
    private readonly ILogger<JsonProviderReleaseStore> _log;
    private readonly string _path;

    public JsonProviderReleaseStore(IJsonFileStore files, IAppPaths paths, ILogger<JsonProviderReleaseStore> log)
    {
        ArgumentNullException.ThrowIfNull(paths);

        _files = files;
        _log = log;
        _path = Path.Combine(paths.DataDirectory, "provider-releases.json");
    }

    public async Task<StoredReleases> ReadAsync(CancellationToken cancellationToken = default)
    {
        var read = await _files.ReadAsync<Document>(_path, cancellationToken).ConfigureAwait(false);

        // Absent or unreadable is the same answer: the shipped versions alone, until the next check.
        if (read.Value is not { } document)
        {
            return StoredReleases.None;
        }

        var releases = new List<ProviderRelease>();

        foreach (var entry in document.Releases ?? [])
        {
            if (PackageId.TryCreate(entry.Package, out var id) && entry is { Version: { } version, Source: { } source })
            {
                releases.Add(new ProviderRelease
                {
                    PackageId = id.Value,
                    Version = version,
                    Source = source,
                    Alternatives = entry.Alternatives ?? [],
                    Hash = entry.Hash,
                    Signature = entry.Signature,
                });
            }
        }

        return new StoredReleases(document.CheckedAt, releases);
    }

    public async Task WriteAsync(StoredReleases releases, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(releases);

        var written = await _files.WriteAsync(
            _path,
            new Document
            {
                CheckedAt = releases.CheckedAt,
                Releases =
                [
                    .. releases.Releases.Select(release => new Entry
                    {
                        Package = release.PackageId.Value,
                        Version = release.Version,
                        Source = release.Source,
                        Alternatives = release.Alternatives,
                        Hash = release.Hash,
                        Signature = release.Signature,
                    }),
                ],
            },
            cancellationToken).ConfigureAwait(false);

        if (!written.IsSuccess)
        {
            _log.LogWarning("The versions found at the providers could not be saved; they are asked for again next time");
        }
    }

    internal sealed record Document
    {
        public DateTimeOffset? CheckedAt { get; init; }

        public IReadOnlyList<Entry>? Releases { get; init; }
    }

    internal sealed record Entry
    {
        public string? Package { get; init; }

        public string? Version { get; init; }

        public string? Source { get; init; }

        public IReadOnlyList<string>? Alternatives { get; init; }

        public string? Hash { get; init; }

        public string? Signature { get; init; }
    }
}
