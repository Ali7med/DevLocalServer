using System.Text.Json;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using DevServer.Infrastructure.Repository;
using DevServer.Tests.Support;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DevServer.Tests.Repository;

/// <summary>
/// The trust root (14-SOLUTION_ARCHITECTURE.md §12.6, C45).
/// </summary>
/// <remarks>
/// Every test here is a variation on one question: can this index ever answer "nothing is
/// recorded, so anything matches"? Each failure mode — no file, no entry, an entry nobody
/// filled in, a hash that is not a hash — is checked to fail closed, because each of them
/// is a way a verified installer quietly becomes an unverified one.
/// </remarks>
public sealed class IntegrityIndexTests
{
    private const string Reference = "tool/1.0";

    /// <summary>A digest of the right shape, used where the value itself does not matter.</summary>
    private const string Digest = "9f86d081884c7d659a2feaa0c55ad015a3bf4f1b2b0b822cd15d6c15b0f00a08";

    [Fact]
    public async Task A_missing_index_is_a_failure_not_an_empty_index()
    {
        // An installation that proceeds because the trust root is absent is an unverified
        // installation, and it looks exactly like a working one.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var index = new ShippedIntegrityIndex(paths, NullLogger<ShippedIntegrityIndex>.Instance);

        var result = await index.LookupAsync(Reference);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryIntegrityIndexMissing);
    }

    [Fact]
    public async Task A_published_entry_answers_with_what_the_artifact_must_be()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        var index = await IndexOver(paths, $$"""
            {
              "schema": "devserver.integrity/1",
              "entries": [
                {
                  "reference": "tool/1.0",
                  "algorithm": "sha256",
                  "status": "published",
                  "hash": "{{Digest.ToUpperInvariant()}}",
                  "sizeInBytes": 4096
                }
              ]
            }
            """);

        var result = await index.LookupAsync(Reference);

        Assert.True(result.IsSuccess);
        Assert.Equal(Reference, result.Value!.Reference);
        Assert.Equal("sha256", result.Value.Algorithm);
        Assert.Equal<long?>(4096, result.Value.SizeInBytes);

        // Lowercased on the way out, so the comparison downstream is over one
        // representation rather than over whichever case the entry happened to be typed in.
        Assert.Equal(Digest, result.Value.Hash);
    }

    [Fact]
    public async Task A_version_its_provider_published_since_is_answered_with_the_providers_digest()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var releases = new FakeProviderReleases();
        releases.Published[Reference] = new ProviderIntegrity(new string('b', 64), null, null, null);
        releases.Published["tool/2.0"] = new ProviderIntegrity(Digest, null, null, null);

        await IndexOver(paths, $$"""
            {
              "schema": "devserver.integrity/1",
              "entries": [
                { "reference": "tool/1.0", "algorithm": "sha256", "status": "published", "hash": "{{Digest}}" }
              ]
            }
            """);
        var index = new ShippedIntegrityIndex(paths, NullLogger<ShippedIntegrityIndex>.Instance, releases);

        Assert.Equal(Digest, (await index.LookupAsync("tool/2.0")).Value!.Hash);

        // What was shipped stands, whatever a provider's page says today.
        Assert.Equal(Digest, (await index.LookupAsync(Reference)).Value!.Hash);
    }

    [Fact]
    public async Task A_provider_that_only_signs_is_answered_with_its_signature_and_the_shipped_key()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var releases = new FakeProviderReleases();
        releases.Published["tool/2.0"] = new ProviderIntegrity(null, "SIGNATURE", "vendor.asc", "FINGERPRINT");

        await IndexOver(paths, $$"""
            {
              "schema": "devserver.integrity/1",
              "entries": [
                { "reference": "tool/1.0", "algorithm": "sha256", "status": "published", "hash": "{{Digest}}" }
              ]
            }
            """);
        await File.WriteAllTextAsync(
            Path.Combine(paths.InstallationContentDirectory, "Integrity", "vendor.asc"), "KEY");
        var index = new ShippedIntegrityIndex(paths, NullLogger<ShippedIntegrityIndex>.Instance, releases);

        var answer = (await index.LookupAsync("tool/2.0")).Value!;

        Assert.Null(answer.Hash);
        Assert.Equal(("SIGNATURE", "KEY", "FINGERPRINT"),
            (answer.Signature!.Value, answer.Signature.PublicKey, answer.Signature.Fingerprint));
    }

    [Fact]
    public async Task A_reference_the_index_does_not_hold_is_a_failure()
    {
        // The failure that appears the moment a version is added to a declaration and the
        // index is forgotten.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var index = await IndexOver(paths, PublishedIndex);

        var result = await index.LookupAsync("tool/2.0");

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryIntegrityEntryMissing);
    }

    [Fact]
    public async Task References_are_matched_exactly()
    {
        // A reference that differs by case is a different reference. Matching loosely
        // would verify one version against another version's hash, which is precisely the
        // mistake this whole path exists to make impossible.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var index = await IndexOver(paths, PublishedIndex);

        var result = await index.LookupAsync("Tool/1.0");

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryIntegrityEntryMissing);
    }

    [Fact]
    public async Task A_placeholder_entry_is_refused_and_reported_as_one()
    {
        // The state the shipped index is in today. It has to fail, and it has to fail with
        // a code that says "nobody has filled this in" rather than "the vendor's file is
        // wrong" — the two have completely different fixes.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        var index = await IndexOver(paths, """
            {
              "schema": "devserver.integrity/1",
              "entries": [
                {
                  "reference": "tool/1.0",
                  "algorithm": "sha256",
                  "status": "placeholder",
                  "hash": "PLACEHOLDER-NOT-A-VENDOR-HASH",
                  "sizeInBytes": null
                }
              ]
            }
            """);

        var result = await index.LookupAsync(Reference);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryIntegrityEntryPlaceholder);
    }

    [Fact]
    public async Task An_entry_marked_published_with_a_hash_that_is_not_hexadecimal_is_refused()
    {
        // Marking a placeholder as published is a one-word edit. The hash is checked too,
        // so that edit cannot on its own turn a placeholder into something the source will
        // compare an artifact against.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        var index = await IndexOver(paths, """
            {
              "schema": "devserver.integrity/1",
              "entries": [
                {
                  "reference": "tool/1.0",
                  "algorithm": "sha256",
                  "status": "published",
                  "hash": "PLACEHOLDER-NOT-A-VENDOR-HASH"
                }
              ]
            }
            """);

        var result = await index.LookupAsync(Reference);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryIntegrityEntryInvalid);
    }

    [Fact]
    public async Task An_index_in_a_schema_this_build_does_not_read_is_refused()
    {
        // A later format whose fields mean something else must be refused by an older
        // build, not read with the older meaning.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        var index = await IndexOver(paths, """
            {
              "schema": "devserver.integrity/9",
              "entries": [
                { "reference": "tool/1.0", "algorithm": "sha256", "status": "published", "hash": "aa" }
              ]
            }
            """);

        var result = await index.LookupAsync(Reference);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryIntegrityIndexCorrupt);
    }

    [Fact]
    public async Task A_duplicated_reference_refuses_the_whole_index()
    {
        // Two answers to "what must this hash to", and which one wins would depend on the
        // order the file happens to be written in. There is no safe way to pick.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);

        var index = await IndexOver(paths, $$"""
            {
              "schema": "devserver.integrity/1",
              "entries": [
                { "reference": "tool/1.0", "algorithm": "sha256", "status": "published", "hash": "{{Digest}}" },
                { "reference": "tool/1.0", "algorithm": "sha256", "status": "published", "hash": "{{Digest}}" }
              ]
            }
            """);

        var result = await index.LookupAsync(Reference);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryIntegrityIndexCorrupt);
    }

    [Fact]
    public async Task An_unparseable_index_is_refused_rather_than_treated_as_empty()
    {
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var index = await IndexOver(paths, "{ this is not json");

        var result = await index.LookupAsync(Reference);

        Assert.False(result.IsSuccess);
        Assert.Contains(result.Problems, p => p.Code == ProblemCodes.RepositoryIntegrityIndexCorrupt);
    }

    [Fact]
    public async Task The_shipped_index_answers_for_every_reference_the_shipped_declarations_name()
    {
        // The one check that catches the defect nobody notices: a version added to a
        // declaration whose reference was never added to the index.
        //
        // What counts as passing is "the index has an answer", not "the index refuses".
        // It used to be the latter, because every shipped entry was a placeholder — and
        // rightly so at the time. Some entries now carry a digest read from the vendor's
        // own published checksum, so the two acceptable answers are a hash or a refusal
        // that names the entry as a placeholder. The one unacceptable answer is
        // RepositoryIntegrityEntryMissing, which means the reference is simply absent:
        // that is the defect, and it survives publishing.
        using var directory = new TemporaryDirectory();
        var paths = new TestAppPaths(directory);
        var shipped = ShippedContentDirectory();

        var folder = Path.Combine(paths.InstallationContentDirectory, "Integrity");
        Directory.CreateDirectory(folder);

        // Everything in it: an entry that names a signing key is unusable without the key.
        foreach (var file in Directory.EnumerateFiles(Path.Combine(shipped, "Integrity")))
        {
            File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
        }

        var index = new ShippedIntegrityIndex(paths, NullLogger<ShippedIntegrityIndex>.Instance);
        var references = DeclaredReferences(Path.Combine(shipped, "Declarations"));

        Assert.NotEmpty(references);

        foreach (var reference in references)
        {
            var result = await index.LookupAsync(reference);

            if (result.IsSuccess)
            {
                // Published. The digest has to be usable, not merely present: an entry
                // whose hash is the wrong length would pass a "has an entry" check and
                // then fail every download with a mismatch the user would read as a
                // corrupt vendor file.
                Assert.Equal(result.Value!.Algorithm == "sha512" ? 128 : 64, result.Value.Hash!.Length);
                continue;
            }

            Assert.True(
                result.Problems.Any(p => p.Code == ProblemCodes.RepositoryIntegrityEntryPlaceholder),
                $"The shipped index has no entry at all for '{reference}': the lookup " +
                $"reported {string.Join(", ", result.Problems.Select(p => p.Code))} rather than " +
                "naming it as a placeholder.");
        }
    }

    /// <summary>An index holding one usable entry, for the tests that vary the lookup.</summary>
    private static string PublishedIndex => $$"""
        {
          "schema": "devserver.integrity/1",
          "entries": [
            { "reference": "tool/1.0", "algorithm": "sha256", "status": "published", "hash": "{{Digest}}" }
          ]
        }
        """;

    /// <summary>Writes an index into the temporary content directory and reads it back.</summary>
    private static async Task<ShippedIntegrityIndex> IndexOver(TestAppPaths paths, string json)
    {
        var folder = Path.Combine(paths.InstallationContentDirectory, "Integrity");
        Directory.CreateDirectory(folder);

        await File.WriteAllTextAsync(Path.Combine(folder, "index.json"), json);

        return new ShippedIntegrityIndex(paths, NullLogger<ShippedIntegrityIndex>.Instance);
    }

    /// <summary>Every <c>versions[].reference</c> in the shipped declarations.</summary>
    private static string[] DeclaredReferences(string declarations)
    {
        var references = new List<string>();

        foreach (var file in Directory.EnumerateFiles(declarations, "*.json", SearchOption.TopDirectoryOnly))
        {
            using var document = JsonDocument.Parse(File.ReadAllText(file));

            if (!document.RootElement.TryGetProperty("versions", out var versions))
            {
                continue;
            }

            foreach (var version in versions.EnumerateArray())
            {
                if (version.TryGetProperty("reference", out var reference) &&
                    reference.GetString() is { Length: > 0 } value)
                {
                    references.Add(value);
                }
            }
        }

        return [.. references];
    }

    /// <summary>
    /// The shipped content directory: beside the test binaries, or in the source tree.
    /// </summary>
    /// <remarks>
    /// Located rather than written down. An absolute path in a test file is a path that is
    /// correct on exactly one machine, and this repository is worked on from several.
    /// </remarks>
    private static string ShippedContentDirectory()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "Content");

        if (Directory.Exists(Path.Combine(beside, "Integrity")))
        {
            return beside;
        }

        var current = new DirectoryInfo(AppContext.BaseDirectory);

        while (current is not null)
        {
            var candidate = Path.Combine(current.FullName, "src", "DevServer.App", "Content");

            if (Directory.Exists(Path.Combine(candidate, "Integrity")))
            {
                return candidate;
            }

            current = current.Parent;
        }

        throw new DirectoryNotFoundException(
            "The shipped content directory was found neither beside the test binaries nor in the source tree.");
    }
}
