using System.Globalization;

namespace AfterHoursDecline.Graph;

// Sends the request again after a 429, 503 or 504, up to GraphMaxRetries times. The wait is the Retry-After header
// (seconds or a date), or GraphRetryDelaySeconds doubled on each attempt, capped at GraphMaxRetryDelaySeconds.
public sealed class GraphRetryHandler(TimeProvider time, Func<TimeSpan, CancellationToken, Task> delay) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var response = await base.SendAsync(request, ct);
        for (var attempt = 1; attempt <= Constants.GraphMaxRetries && ShouldRetry(response); attempt++)
        {
            var wait = RetryDelay(response, attempt);
            response.Dispose();
            await delay(wait, ct);
            request.Headers.Remove(Constants.GraphRetryAttemptHeader);
            request.Headers.Add(Constants.GraphRetryAttemptHeader, attempt.ToString(CultureInfo.InvariantCulture));
            response = await base.SendAsync(request, ct);
        }
        return response;
    }

    private static bool ShouldRetry(HttpResponseMessage response) =>
        Constants.GraphRetryStatuses.Contains((int)response.StatusCode);

    private TimeSpan RetryDelay(HttpResponseMessage response, int attempt)
    {
        double seconds;
        if (response.Headers.TryGetValues(Constants.GraphRetryAfterHeader, out var values))
        {
            var value = values.FirstOrDefault();
            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var after))
            {
                seconds = after;
            }
            else if (DateTimeOffset.TryParseExact(
                value,
                CultureInfo.InvariantCulture.DateTimeFormat.RFC1123Pattern,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var at))
            {
                seconds = (at - time.GetUtcNow()).TotalSeconds;
            }
            else
            {
                seconds = Constants.GraphRetryDelaySeconds;
            }
        }
        else
        {
            seconds = Constants.GraphRetryDelaySeconds * Math.Pow(2, attempt - 1);
        }
        return TimeSpan.FromSeconds(Math.Clamp(seconds, 0, Constants.GraphMaxRetryDelaySeconds));
    }
}
