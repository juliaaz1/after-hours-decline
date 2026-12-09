using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace AfterHoursDecline.Graph;

public sealed record GraphResponse<T>(T? Value, string? Date) where T : class;

// Sends Microsoft Graph v1.0 requests. Paths are relative to GraphBaseUrl; absolute URLs (next page links) are used as given.
public sealed class GraphClient(HttpClient http)
{
    private static readonly Uri BaseUri = new(Constants.GraphBaseUrl);

    public static HttpClient CreateHttpClient(IAccessTokenProvider tokens) =>
        CreateHttpClient(
            tokens,
            new SocketsHttpHandler
            {
                AutomaticDecompression = DecompressionMethods.All,
                MaxAutomaticRedirections = Constants.GraphMaxRedirects,
                PooledConnectionLifetime = TimeSpan.FromMinutes(Constants.GraphConnectionLifetimeMinutes)
            },
            TimeProvider.System,
            Task.Delay);

    // The client has no overall timeout. GraphRetryHandler limits each attempt.
    internal static HttpClient CreateHttpClient(
        IAccessTokenProvider tokens,
        HttpMessageHandler innerHandler,
        TimeProvider time,
        Func<TimeSpan, CancellationToken, Task> delay,
        TimeSpan? attemptTimeout = null) =>
        new(new GraphAuthHandler(tokens)
        {
            InnerHandler = new GraphRetryHandler(
                time, delay, attemptTimeout ?? TimeSpan.FromSeconds(Constants.GraphAttemptTimeoutSeconds))
            {
                InnerHandler = innerHandler
            }
        })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };

    public Task<GraphResponse<T>> GetAsync<T>(string url, JsonTypeInfo<T> type, CancellationToken ct) where T : class =>
        SendGetAsync(NewRequest(HttpMethod.Get, url), type, ct);

    public Task<GraphResponse<T>> GetInUtcAsync<T>(string url, JsonTypeInfo<T> type, CancellationToken ct) where T : class
    {
        var request = NewRequest(HttpMethod.Get, url);
        request.Headers.Add(Constants.GraphPreferHeader, Constants.GraphPreferUtc);
        return SendGetAsync(request, type, ct);
    }

    public async Task PostAsync<T>(string url, T body, JsonTypeInfo<T> type, CancellationToken ct)
    {
        using var request = NewRequest(HttpMethod.Post, url);
        request.Content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(body, type));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue(Constants.GraphJsonContentType);
        using var response = await http.SendAsync(request, ct);
        await ThrowIfFailedAsync(response, ct);
    }

    private async Task<GraphResponse<T>> SendGetAsync<T>(HttpRequestMessage request, JsonTypeInfo<T> type, CancellationToken ct)
        where T : class
    {
        using (request)
        {
            using var response = await http.SendAsync(request, ct);
            await ThrowIfFailedAsync(response, ct);
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            var value = bytes.Length == 0 ? null : JsonSerializer.Deserialize(bytes, type);
            var date = response.Headers.TryGetValues(Constants.GraphDateHeader, out var dates) ? dates.FirstOrDefault() : null;
            return new GraphResponse<T>(value, date);
        }
    }

    private static HttpRequestMessage NewRequest(HttpMethod method, string url)
    {
        var request = new HttpRequestMessage(method, new Uri(BaseUri, url));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(Constants.GraphJsonContentType));
        request.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true, NoCache = true };
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue(new ProductHeaderValue(Constants.GraphUserAgent)));
        request.Headers.Add(Constants.GraphClientRequestIdHeader, Guid.NewGuid().ToString());
        return request;
    }

    private static async Task ThrowIfFailedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode)
        {
            return;
        }
        MainError? error = null;
        try
        {
            var bytes = await response.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length > 0)
            {
                error = JsonSerializer.Deserialize(bytes, GraphJsonContext.Default.ODataErrorBody)?.Error;
            }
        }
        catch (JsonException)
        {
        }
        throw new ODataError { ResponseStatusCode = (int)response.StatusCode, Error = error };
    }
}
