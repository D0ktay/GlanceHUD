using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text;

namespace GlanceCore;

public interface IResponseStreaming
{
    /// <summary>
    /// Streams the answer for one screenshot. Cancelling <paramref name="cancellationToken"/> or disposing the
    /// enumerator ends the HTTP request.
    /// </summary>
    IAsyncEnumerable<StreamEvent> StreamAsync(byte[] imageJpeg, AppConfig config, string apiKey,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// Streams the answer from the provider named in <c>config.Provider</c> over HttpClient. The provider's
/// <see cref="IChatApi"/> builds the request and decodes the stream; this type only moves bytes and turns failures
/// into <see cref="GlanceException"/>s. A cancellation by the consumer comes out as
/// <see cref="OperationCanceledException"/>.
/// </summary>
public sealed class ApiClient : IResponseStreaming
{
    /// <summary>The Swift request's <c>timeoutInterval</c>: the longest wait for the response or for more of it.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(120);

    /// <summary>Error bodies are read up to this size for the message.</summary>
    internal const int MaxErrorBodyBytes = 65_536;

    private static readonly HttpClient SharedClient = new(new SocketsHttpHandler
    {
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
    })
    {
        // The per-request deadline below covers every phase; HttpClient's own timeout would only end at the headers.
        Timeout = System.Threading.Timeout.InfiniteTimeSpan,
    };

    private readonly HttpClient _http;
    private readonly TimeSpan _timeout;

    /// <param name="httpClient">Injected by tests; the app uses one shared client.</param>
    /// <param name="timeout">
    /// Longest wait for the response headers, and then for each further line of the stream — the meaning of
    /// URLRequest.timeoutInterval (120 s) in the Mac app. A stream that stalls for that long fails as timed out.
    /// </param>
    public ApiClient(HttpClient? httpClient = null, TimeSpan? timeout = null)
    {
        _http = httpClient ?? SharedClient;
        _timeout = timeout ?? DefaultTimeout;
    }

    public IAsyncEnumerable<StreamEvent> StreamAsync(byte[] imageJpeg, AppConfig config, string apiKey,
        CancellationToken cancellationToken = default) =>
        Iterate(imageJpeg, config, apiKey, cancellationToken);

    private async IAsyncEnumerable<StreamEvent> Iterate(byte[] imageJpeg, AppConfig config, string apiKey,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Linked to the consumer's token and re-armed before each wait, so it fires only on silence.
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var api = config.Provider.Api();
        using var request = api.MakeRequest(imageJpeg, config, apiKey);

        HttpResponseMessage response;
        try
        {
            deadline.CancelAfter(_timeout);
            response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
                .ConfigureAwait(false);
        }
        catch (Exception e)
        {
            throw Translate(e, cancellationToken, deadline);
        }

        using (response)
        {
            var status = (int)response.StatusCode;
            StreamReader reader;
            try
            {
                if (status != 200)
                {
                    var body = await ReadPrefixAsync(response, MaxErrorBodyBytes, deadline.Token).ConfigureAwait(false);
                    throw new GlanceException(GlanceError.FromHttp(status, body), config.Provider);
                }
                var stream = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
                reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false);
            }
            catch (Exception e)
            {
                throw Translate(e, cancellationToken, deadline);
            }

            var decoder = api.NewDecoder();
            using (reader)
            {
                while (true)
                {
                    string? line;
                    try
                    {
                        deadline.CancelAfter(_timeout);
                        line = await reader.ReadLineAsync(deadline.Token).ConfigureAwait(false);
                        // The clock stops while the consumer handles the event.
                        deadline.CancelAfter(System.Threading.Timeout.InfiniteTimeSpan);
                    }
                    catch (Exception e)
                    {
                        throw Translate(e, cancellationToken, deadline);
                    }

                    if (line is null) yield break;
                    foreach (var streamEvent in decoder.Decode(line)) yield return streamEvent;
                }
            }
        }
    }

    /// <summary>
    /// Cancellation by the consumer stays a cancellation (callers ignore it); the deadline firing becomes a
    /// "timed out" network error; everything else goes through <see cref="GlanceError.Wrap"/>. The consumer's
    /// token is checked first because a cancelled read can also surface as an IOException or ObjectDisposedException.
    /// </summary>
    private static Exception Translate(Exception error, CancellationToken consumer, CancellationTokenSource deadline)
    {
        if (error is GlanceException) return error;
        if (consumer.IsCancellationRequested) return new OperationCanceledException(consumer);
        if (deadline.IsCancellationRequested)
            return new GlanceException(new GlanceError.Network(NetworkFailure.TimedOut, error.Message));
        return GlanceError.Wrap(error);
    }

    private static async Task<byte[]> ReadPrefixAsync(HttpResponseMessage response, int limit, CancellationToken token)
    {
        var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var buffer = new byte[limit];
        var total = 0;
        while (total < limit)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(total, limit - total), token).ConfigureAwait(false);
            if (read == 0) break;
            total += read;
        }
        return buffer[..total];
    }
}
