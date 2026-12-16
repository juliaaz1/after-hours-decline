using System.Net;
using AfterHoursDecline.Graph;

namespace AfterHoursDecline.Tests;

public sealed class GraphClientTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 7, 17, 0, 0, TimeSpan.Zero);

    private const string EmptyPage = """{ "value": [] }""";
    private const string Unavailable = """{ "error": { "code": "ServiceUnavailable", "message": "Try later." } }""";

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed record ClientUnderTest(GraphClient Client, FakeHttpHandler Handler, List<TimeSpan> Delays);

    private static ClientUnderTest Create(Func<int, FakeResponse> respond, IAccessTokenProvider? tokens = null)
    {
        var count = 0;
        var handler = new FakeHttpHandler((_, _) => respond(++count));
        var delays = new List<TimeSpan>();
        var http = GraphClient.CreateHttpClient(
            tokens ?? new FakeTokenProvider(),
            handler,
            new FixedTime(Now),
            (wait, _) =>
            {
                delays.Add(wait);
                return Task.CompletedTask;
            });
        return new ClientUnderTest(new GraphClient(http), handler, delays);
    }

    private static Task<GraphResponse<EventCollectionResponse>> ReadPage(GraphClient client, string url = "me/calendarView") =>
        client.GetInUtcAsync(url, GraphJsonContext.Default.EventCollectionResponse, CancellationToken.None);

    private static string Header(RecordedRequest request, string name) => string.Join(",", request.Headers[name]);

    [Fact]
    public async Task Get_SendsJsonAcceptNoCacheRequestIdAndBearerToken()
    {
        var (client, handler, _) = Create(_ => FakeResponse.Ok(EmptyPage));

        await ReadPage(client);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(new Uri("https://graph.microsoft.com/v1.0/me/calendarView"), request.Url);
        Assert.Equal("application/json", Header(request, "Accept"));
        Assert.Contains("no-store", Header(request, "Cache-Control"));
        Assert.Contains("no-cache", Header(request, "Cache-Control"));
        Assert.True(Guid.TryParse(Header(request, "client-request-id"), out _));
        Assert.Equal("after-hours-decline", Header(request, "User-Agent"));
        Assert.Equal("Bearer test-token", Header(request, "Authorization"));
        Assert.Equal("outlook.timezone=\"UTC\"", Header(request, "Prefer"));
    }

    [Fact]
    public async Task Get_WithoutUtc_SendsNoPreferHeader()
    {
        var (client, handler, _) = Create(_ => FakeResponse.Ok("{}"));

        await client.GetAsync("me/mailboxSettings/workingHours", GraphJsonContext.Default.MailboxWorkingHours, CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal(new Uri("https://graph.microsoft.com/v1.0/me/mailboxSettings/workingHours"), request.Url);
        Assert.False(request.Headers.ContainsKey("Prefer"));
    }

    [Fact]
    public async Task Get_AbsoluteLink_IsUsedAsGiven()
    {
        var (client, handler, _) = Create(_ => FakeResponse.Ok(EmptyPage));

        await ReadPage(client, "https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p2");

        Assert.Equal("https://graph.microsoft.com/v1.0/me/calendarView?$skiptoken=p2", Assert.Single(handler.Requests).Url.ToString());
    }

    [Fact]
    public async Task Get_EmptyToken_SendsNoAuthorizationHeader()
    {
        var (client, handler, _) = Create(_ => FakeResponse.Ok(EmptyPage), new FakeTokenProvider(_ => string.Empty));

        await ReadPage(client);

        Assert.False(Assert.Single(handler.Requests).Headers.ContainsKey("Authorization"));
    }

    [Fact]
    public async Task Get_TokenFails_ThrowsThatErrorAndSendsNothing()
    {
        var (client, handler, _) = Create(
            _ => FakeResponse.Ok(EmptyPage),
            new FakeTokenProvider(_ => throw new DeclineConfigurationException("Run: sign-in")));

        var ex = await Assert.ThrowsAsync<DeclineConfigurationException>(() => ReadPage(client));

        Assert.Equal("Run: sign-in", ex.Message);
        Assert.Empty(handler.Requests);
    }

    [Fact]
    public async Task Get_EmptyBody_ReturnsNoValue()
    {
        var (client, _, _) = Create(_ => new FakeResponse(HttpStatusCode.NoContent, null));

        var response = await ReadPage(client);

        Assert.Null(response.Value);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    public async Task Get_RetryableStatus_WaitsRetryAfterSecondsThenSendsAgain(HttpStatusCode status)
    {
        var (client, handler, delays) = Create(n => n == 1
            ? new FakeResponse(status, Unavailable, RetryAfter: "2")
            : FakeResponse.Ok(EmptyPage));

        var response = await ReadPage(client);

        Assert.NotNull(response.Value);
        Assert.Equal([TimeSpan.FromSeconds(2)], delays);
        Assert.Equal(2, handler.Requests.Count);
        Assert.False(handler.Requests[0].Headers.ContainsKey("Retry-Attempt"));
        Assert.Equal("1", Header(handler.Requests[1], "Retry-Attempt"));
        Assert.Equal(Header(handler.Requests[0], "client-request-id"), Header(handler.Requests[1], "client-request-id"));
        Assert.Equal(handler.Requests[0].Url, handler.Requests[1].Url);
    }

    [Fact]
    public async Task Get_StillUnavailableWithoutRetryAfter_RetriesThreeTimesWithDoublingWaitsThenThrows()
    {
        var (client, handler, delays) = Create(_ => new FakeResponse(HttpStatusCode.ServiceUnavailable, Unavailable));

        var ex = await Assert.ThrowsAsync<ODataError>(() => ReadPage(client));

        Assert.Equal(503, ex.ResponseStatusCode);
        Assert.Equal("ServiceUnavailable", ex.Error?.Code);
        Assert.Equal([TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6), TimeSpan.FromSeconds(12)], delays);
        Assert.Equal(4, handler.Requests.Count);
        Assert.Equal(["1", "2", "3"], handler.Requests.Skip(1).Select(r => Header(r, "Retry-Attempt")));
    }

    [Theory]
    [InlineData("Mon, 07 Dec 2026 17:00:30 GMT", 30)]
    [InlineData("Mon, 07 Dec 2026 16:59:00 GMT", 0)]
    [InlineData("1000", 180)]
    [InlineData("0", 0)]
    [InlineData("soon", 3)]
    public async Task Get_RetryAfterDateOrLargeOrUnreadable_WaitsWithinLimits(string retryAfter, int seconds)
    {
        var (client, _, delays) = Create(n => n == 1
            ? new FakeResponse(HttpStatusCode.TooManyRequests, Unavailable, RetryAfter: retryAfter)
            : FakeResponse.Ok(EmptyPage));

        await ReadPage(client);

        Assert.Equal([TimeSpan.FromSeconds(seconds)], delays);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    public async Task Get_OtherErrorStatus_IsNotRetried(HttpStatusCode status)
    {
        var (client, handler, delays) = Create(_ => new FakeResponse(status, Unavailable));

        var ex = await Assert.ThrowsAsync<ODataError>(() => ReadPage(client));

        Assert.Equal((int)status, ex.ResponseStatusCode);
        Assert.Single(handler.Requests);
        Assert.Empty(delays);
    }

    [Fact]
    public async Task Post_RetryableStatus_SendsTheSameBodyAgain()
    {
        var (client, handler, _) = Create(n => n == 1
            ? new FakeResponse(HttpStatusCode.ServiceUnavailable, Unavailable, RetryAfter: "0")
            : FakeResponse.Accepted());

        await client.PostAsync(
            "me/events/evt-1/decline",
            new AnswerBody { Comment = "Outside my hours.", SendResponse = true },
            GraphJsonContext.Default.AnswerBody,
            CancellationToken.None);

        Assert.Equal(2, handler.Requests.Count);
        Assert.All(handler.Requests, r =>
        {
            Assert.Equal(HttpMethod.Post, r.Method);
            Assert.Equal("""{"Comment":"Outside my hours.","SendResponse":true}""", r.Body);
        });
    }

    private static Task PostDecline(GraphClient client) =>
        client.PostAsync(
            "me/events/evt-1/decline",
            new AnswerBody { SendResponse = true },
            GraphJsonContext.Default.AnswerBody,
            CancellationToken.None);

    [Theory]
    [InlineData(null)]
    [InlineData("1")]
    public async Task Post_TooManyRequests_IsSentAgain(string? retryAfter)
    {
        var (client, handler, _) = Create(n => n == 1
            ? new FakeResponse(HttpStatusCode.TooManyRequests, Unavailable, RetryAfter: retryAfter)
            : FakeResponse.Accepted());

        await PostDecline(client);

        Assert.Equal(2, handler.Requests.Count(r => r.Method == HttpMethod.Post));
    }

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable, null)]
    [InlineData(HttpStatusCode.GatewayTimeout, null)]
    [InlineData(HttpStatusCode.GatewayTimeout, "0")]
    public async Task Post_UnavailableWithoutRetryAfterOrGatewayTimeout_IsSentOnceAndThrows(HttpStatusCode status, string? retryAfter)
    {
        var (client, handler, delays) = Create(n => n == 1
            ? new FakeResponse(status, Unavailable, RetryAfter: retryAfter)
            : FakeResponse.Accepted());

        var ex = await Assert.ThrowsAsync<ODataError>(() => PostDecline(client));

        Assert.Equal((int)status, ex.ResponseStatusCode);
        Assert.Equal(1, handler.Requests.Count(r => r.Method == HttpMethod.Post));
        Assert.Empty(delays);
    }

    [Fact]
    public async Task Get_GatewayTimeoutWithoutRetryAfter_IsSentAgain()
    {
        var (client, handler, delays) = Create(n => n == 1
            ? new FakeResponse(HttpStatusCode.GatewayTimeout, Unavailable)
            : FakeResponse.Ok(EmptyPage));

        await ReadPage(client);

        Assert.Equal(2, handler.Requests.Count);
        Assert.Equal([TimeSpan.FromSeconds(3)], delays);
    }

    [Fact]
    public async Task Post_WritesPascalCaseBodyAsPlainJsonAndOmitsEmptyComment()
    {
        string? contentType = null;
        var handler = new FakeHttpHandler((request, _) =>
        {
            contentType = request.Content?.Headers.ContentType?.ToString();
            return FakeResponse.Accepted();
        });
        var client = new GraphClient(new HttpClient(handler));

        await client.PostAsync(
            "me/events/evt-1/tentativelyAccept",
            new AnswerBody { SendResponse = true },
            GraphJsonContext.Default.AnswerBody,
            CancellationToken.None);

        var request = Assert.Single(handler.Requests);
        Assert.Equal("https://graph.microsoft.com/v1.0/me/events/evt-1/tentativelyAccept", request.Url.ToString());
        Assert.Equal("""{"SendResponse":true}""", request.Body);
        Assert.Equal("application/json", contentType);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("<html>Bad gateway</html>")]
    [InlineData("{}")]
    public async Task Get_ErrorWithoutReadableBody_ThrowsODataErrorWithStatusOnly(string? body)
    {
        var (client, _, _) = Create(_ => new FakeResponse(HttpStatusCode.InternalServerError, body));

        var ex = await Assert.ThrowsAsync<ODataError>(() => ReadPage(client));

        Assert.Equal(500, ex.ResponseStatusCode);
        Assert.Null(ex.Error);
        Assert.Equal("ODataError 500", ErrorText.Describe(ex));
    }

    [Fact]
    public async Task Get_ErrorBody_GivesCodeAndMessage()
    {
        var (client, _, _) = Create(_ => new FakeResponse(
            HttpStatusCode.NotFound, """{ "error": { "code": "ErrorItemNotFound", "message": "Not found." } }"""));

        var ex = await Assert.ThrowsAsync<ODataError>(() => ReadPage(client));

        Assert.Equal(404, ex.ResponseStatusCode);
        Assert.Equal("ErrorItemNotFound", ex.Error?.Code);
        Assert.Equal("Not found.", ex.Error?.Message);
        Assert.DoesNotContain("Not found.", ex.Message);
    }

    private sealed class HangingHandler(int hangingAttempts) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls++;
            if (Calls <= hangingAttempts)
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(EmptyPage) };
        }
    }

    private static GraphClient CreateTimed(
        HttpMessageHandler handler, TimeSpan attemptTimeout, Func<TimeSpan, CancellationToken, Task>? delay = null) =>
        new(GraphClient.CreateHttpClient(
            new FakeTokenProvider(), handler, new FixedTime(Now), delay ?? ((_, _) => Task.CompletedTask), attemptTimeout));

    [Fact]
    public void CreateHttpClient_HasNoOverallTimeout()
    {
        using var http = GraphClient.CreateHttpClient(new FakeTokenProvider());

        Assert.Equal(Timeout.InfiniteTimeSpan, http.Timeout);
        Assert.Equal(100, Constants.GraphAttemptTimeoutSeconds);
    }

    [Fact]
    public async Task Get_AttemptThatHangs_TimesOutAfterTheAttemptTimeout()
    {
        var handler = new HangingHandler(hangingAttempts: 1);
        var client = CreateTimed(handler, TimeSpan.FromMilliseconds(100));

        var ex = await Assert.ThrowsAsync<TaskCanceledException>(() => ReadPage(client));

        Assert.IsType<TimeoutException>(ex.InnerException);
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Get_RetryWaitLongerThanTheAttemptTimeout_StillSucceeds()
    {
        var count = 0;
        var handler = new FakeHttpHandler((_, _) => ++count == 1
            ? new FakeResponse(HttpStatusCode.TooManyRequests, Unavailable, RetryAfter: "1")
            : FakeResponse.Ok(EmptyPage));
        var client = CreateTimed(
            handler, TimeSpan.FromMilliseconds(150), (_, ct) => Task.Delay(TimeSpan.FromMilliseconds(400), ct));

        var response = await ReadPage(client);

        Assert.NotNull(response.Value);
        Assert.Equal(2, handler.Requests.Count);
    }

    [Fact]
    public async Task Get_CallerCancelsDuringAnAttempt_IsCancelledNotTimedOut()
    {
        var handler = new HangingHandler(hangingAttempts: 1);
        var client = CreateTimed(handler, TimeSpan.FromMinutes(5));
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        var ex = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetInUtcAsync("me/calendarView", GraphJsonContext.Default.EventCollectionResponse, cts.Token));

        Assert.IsNotType<TimeoutException>(ex.InnerException);
        Assert.True(cts.IsCancellationRequested);
    }

    [Fact]
    public async Task Get_CallerCancelsDuringARetryWait_IsCancelled()
    {
        var handler = new FakeHttpHandler((_, _) => new FakeResponse(HttpStatusCode.ServiceUnavailable, Unavailable, RetryAfter: "60"));
        var client = CreateTimed(handler, TimeSpan.FromMinutes(5), Task.Delay);
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(100));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            client.GetInUtcAsync("me/calendarView", GraphJsonContext.Default.EventCollectionResponse, cts.Token));

        Assert.Single(handler.Requests);
    }

    private sealed class FixedLengthContent(long length) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) => Task.CompletedTask;

        protected override bool TryComputeLength(out long computed)
        {
            computed = length;
            return true;
        }
    }

    private sealed class EndlessStream : Stream
    {
        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            buffer.Fill((byte)'X');
            return buffer.Length;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            ValueTask.FromResult(Read(buffer.Span));

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class ContentHandler(Func<HttpContent> content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = content() });
    }

    private static GraphClient CreateWith(HttpMessageHandler handler, TimeProvider time) =>
        new(GraphClient.CreateHttpClient(
            new FakeTokenProvider(),
            handler,
            time,
            (_, _) => Task.CompletedTask,
            TimeSpan.FromSeconds(Constants.GraphAttemptTimeoutSeconds)));

    [Fact]
    public async Task Reply_LargerThanLimit_ByContentLength_Throws()
    {
        var client = CreateWith(
            new ContentHandler(() => new FixedLengthContent(Constants.MaxGraphResponseBytes + 1)), new FixedTime(Now));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => ReadPage(client));

        Assert.Contains("20 MB", error.Message);
    }

    [Fact]
    public async Task Reply_LargerThanLimit_WithoutContentLength_Throws()
    {
        var client = CreateWith(new ContentHandler(() => new StreamContent(new EndlessStream())), new FixedTime(Now));

        var error = await Assert.ThrowsAsync<InvalidDataException>(() => ReadPage(client));

        Assert.Contains("20 MB", error.Message);
    }

    private sealed class SilentHandler(Action onSend) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            onSend();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    [Fact]
    public async Task AttemptTimeout_UsesTimeProvider()
    {
        var time = new FakeTimeProvider(Now);
        var attemptTimeout = TimeSpan.FromSeconds(Constants.GraphAttemptTimeoutSeconds);
        var client = CreateWith(new SilentHandler(() => time.Advance(attemptTimeout)), time);

        var ex = await Assert.ThrowsAsync<TaskCanceledException>(() => ReadPage(client));

        Assert.IsType<TimeoutException>(ex.InnerException);
    }
}
