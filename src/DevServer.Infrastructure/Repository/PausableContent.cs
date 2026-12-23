using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using DevServer.Core.Abstractions;

namespace DevServer.Infrastructure.Repository;

/// <summary>
/// The bytes of one download, in order and each of them once, however often it is paused (CR-87).
/// </summary>
/// <remarks>
/// A pause closes the connection: a server does not wait for minutes. Going on asks for the rest only. A server
/// that sends the whole file again is listened to, and what is here already is left out, so whoever reads never
/// has to begin again. What arrives is compared with its published digest afterwards like any other download.
/// </remarks>
internal sealed class PausableContent : IAsyncDisposable
{
    private readonly HttpClient _http;
    private readonly Func<HttpRequestMessage> _ask;
    private readonly IDownload _download;
    private readonly TimeSpan _stallLimit;
    private readonly long? _total;
    private readonly EntityTagHeaderValue? _tag;
    private readonly DateTimeOffset? _modified;

    private HttpResponseMessage? _response;
    private Stream? _source;
    private long _received;

    // Of a file sent from its beginning again: how much of it is here already.
    private long _known;

    private PausableContent(HttpClient http, Func<HttpRequestMessage> ask, HttpResponseMessage response, IDownload download, TimeSpan stallLimit)
    {
        _http = http;
        _ask = ask;
        _response = response;
        _download = download;
        _stallLimit = stallLimit;
        _total = response.Content.Headers.ContentLength;
        _tag = response.Headers.ETag;
        _modified = response.Content.Headers.LastModified;
    }

    /// <param name="ask">The same request as the first one.</param>
    /// <param name="response">The answer to the first one, which is this object's from here on.</param>
    /// <param name="stallLimit">How long a server may send nothing.</param>
    public static async Task<PausableContent> OpenAsync(
        HttpClient http,
        Func<HttpRequestMessage> ask,
        HttpResponseMessage response,
        IDownload download,
        TimeSpan stallLimit,
        CancellationToken cancellationToken)
    {
        var content = new PausableContent(http, ask, response, download, stallLimit);
        content._source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);

        return content;
    }

    /// <summary>The next bytes, or zero after the last. Waits for as long as the download is paused.</summary>
    /// <exception cref="OperationCanceledException">
    /// Cancelled by the caller, or, when the caller's token is not cancelled, the server sent nothing for too long.
    /// </exception>
    public async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        while (true)
        {
            var flowing = _download.Flowing;

            if (_source is null || flowing.IsCancellationRequested)
            {
                await CloseAsync().ConfigureAwait(false);
                await _download.ResumedAsync(cancellationToken).ConfigureAwait(false);

                if (_received == _total)
                {
                    return 0;
                }

                await ConnectAgainAsync(cancellationToken).ConfigureAwait(false);
                continue;
            }

            int read;

            try
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, flowing);
                limit.CancelAfter(_stallLimit);
                read = await _source.ReadAsync(buffer, limit.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException &&
                                       flowing.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
            {
                await CloseAsync().ConfigureAwait(false);
                continue;
            }

            if (read == 0)
            {
                return _known == 0 ? 0 : throw new IOException("The file became shorter while it was paused.");
            }

            _download.Received(read);

            if (_known >= read)
            {
                _known -= read;
                continue;
            }

            if (_known > 0)
            {
                buffer[(int)_known..read].CopyTo(buffer);
                read -= (int)_known;
                _known = 0;
            }

            _received += read;
            return read;
        }
    }

    public ValueTask DisposeAsync() => CloseAsync();

    private async Task ConnectAgainAsync(CancellationToken cancellationToken)
    {
        var flowing = _download.Flowing;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, flowing);
        limit.CancelAfter(_stallLimit);

        try
        {
            using var request = _ask();

            if (_received > 0)
            {
                request.Headers.Range = new RangeHeaderValue(_received, null);

                // The rest of this file only: when it was replaced meanwhile, the whole new one is sent.
                request.Headers.IfRange = _tag is { IsWeak: false } ? new RangeConditionHeaderValue(_tag)
                    : _modified is { } modified ? new RangeConditionHeaderValue(modified)
                    : null;
            }

            _response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);

            // Of this moment, and it may be over in the next one. What was received is worth another try.
            if ((int)_response.StatusCode >= 500 || _response.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.RequestTimeout)
            {
                await CloseAsync().ConfigureAwait(false);
                _download.NotReached();
                return;
            }

            var from = PositionOf(_response);
            _source = await _response.Content.ReadAsStreamAsync(limit.Token).ConfigureAwait(false);
            _known = _received - from;
            _download.GoesOnFrom(from);
        }
        catch (OperationCanceledException) when (flowing.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // Paused again before it was connected.
            await CloseAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException { StatusCode: null, HttpRequestError: not HttpRequestError.SecureConnectionError }
                                       or IOException or OperationCanceledException && !cancellationToken.IsCancellationRequested)
        {
            await CloseAsync().ConfigureAwait(false);
            _download.NotReached();
        }
    }

    /// <summary>Where the answer begins, once it is certain that it is about the same file.</summary>
    private long PositionOf(HttpResponseMessage response)
    {
        // The status is given with each of these, which is what tells them from a server that is not reached.
        if (response.RequestMessage?.RequestUri is { } served && served.Scheme != Uri.UriSchemeHttps)
        {
            throw new HttpRequestException("The provider answered over an insecure connection.", null, response.StatusCode);
        }

        response.EnsureSuccessStatusCode();

        if (response.StatusCode == HttpStatusCode.PartialContent)
        {
            var range = response.Content.Headers.ContentRange;

            return range?.From == _received && (range.Length is null || _total is null || range.Length == _total)
                ? _received
                : throw new HttpRequestException("The provider sent another part than the one asked for.", null, response.StatusCode);
        }

        return response.Content.Headers.ContentLength == _total && Equals(response.Headers.ETag, _tag)
            ? 0
            : throw new HttpRequestException("The file was replaced while it was paused.", null, response.StatusCode);
    }

    private async ValueTask CloseAsync()
    {
        if (_source is { } source)
        {
            _source = null;
            await source.DisposeAsync().ConfigureAwait(false);
        }

        _response?.Dispose();
        _response = null;
    }
}
