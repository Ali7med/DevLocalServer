using System.IO;
using System.Net.Http;
using System.Text;
using DevServer.Core.Abstractions;
using DevServer.Core.Results;
using Microsoft.Extensions.Logging;

namespace DevServer.Infrastructure.Repository;

/// <summary>Reads a provider's version list, checksum or signature.</summary>
/// <remarks>
/// Bounded in size and in time: this runs by itself, and a server that never finishes answering
/// must not leave the check running for the rest of the session.
/// </remarks>
internal sealed class HttpProviderDocumentSource : IProviderDocumentSource
{
    private const int LargestDocument = 8 * 1024 * 1024;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(30);

    private readonly HttpClient _http;
    private readonly ILogger<HttpProviderDocumentSource> _log;

    public HttpProviderDocumentSource(HttpClient http, ILogger<HttpProviderDocumentSource> log)
    {
        _http = http;
        _log = log;
    }

    public async Task<OperationResult<string>> ReadAsync(
        string location,
        CancellationToken cancellationToken = default)
    {
        if (!Uri.TryCreate(location, UriKind.Absolute, out var address) || address.Scheme != Uri.UriSchemeHttps)
        {
            return Failed(location, "Only an HTTPS address is read.");
        }

        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(Limit);

            using var request = new HttpRequestMessage(HttpMethod.Get, address);

            // GitHub refuses a request that does not name its client.
            request.Headers.UserAgent.ParseAdd("DevServer");

            using var response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token)
                .ConfigureAwait(false);

            if (response.RequestMessage?.RequestUri is { } served && served.Scheme != Uri.UriSchemeHttps)
            {
                return Failed(location, $"The answer came over '{served.Scheme}'.");
            }

            if (!response.IsSuccessStatusCode)
            {
                return Failed(location, $"HTTP {(int)response.StatusCode}.");
            }

            await using var body = await response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            using var text = new MemoryStream();
            var buffer = new byte[81920];
            int read;

            while ((read = await body.ReadAsync(buffer, limit.Token).ConfigureAwait(false)) > 0)
            {
                if (text.Length + read > LargestDocument)
                {
                    return Failed(location, "The document is too large to be a version list.");
                }

                text.Write(buffer, 0, read);
            }

            return OperationResult<string>.Success(Encoding.UTF8.GetString(text.GetBuffer(), 0, (int)text.Length));
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return OperationResult<string>.Cancelled();
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
        {
            // Being offline is ordinary. The next check asks again.
            return Failed(location, ex.Message);
        }
    }

    private OperationResult<string> Failed(string location, string reason)
    {
        _log.LogInformation("{Location} could not be read: {Reason}", location, reason);

        return OperationResult<string>.Failure(Problem.Warning(
            ProblemCodes.RepositoryRetrievalFailed, component: location, detail: reason));
    }
}
