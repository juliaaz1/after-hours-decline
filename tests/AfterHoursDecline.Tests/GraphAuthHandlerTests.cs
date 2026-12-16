using System.Net;
using System.Net.Http.Headers;
using AfterHoursDecline.Graph;

namespace AfterHoursDecline.Tests;

public sealed class GraphAuthHandlerTests
{
    private sealed class RecordingHandler(Func<int, HttpStatusCode> status) : HttpMessageHandler
    {
        public List<string?> Authorizations { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Authorizations.Add(request.Headers.Authorization?.ToString());
            return Task.FromResult(new HttpResponseMessage(status(Authorizations.Count)));
        }
    }

    private static HttpClient Create(FakeTokenProvider tokens, RecordingHandler inner) =>
        new(new GraphAuthHandler(tokens) { InnerHandler = inner });

    private static Task<HttpResponseMessage> Get(HttpClient http, string? authorization = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "https://graph.microsoft.com/v1.0/me");
        if (authorization is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", authorization);
        }
        return http.SendAsync(request);
    }

    [Fact]
    public async Task Unauthorized_IsSentOnceMoreWithAFreshToken()
    {
        var tokens = new FakeTokenProvider((_, force) => force ? "fresh" : "cached");
        var inner = new RecordingHandler(count => count == 1 ? HttpStatusCode.Unauthorized : HttpStatusCode.OK);

        using var response = await Get(Create(tokens, inner));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal([false, true], tokens.ForceRefreshes);
        Assert.Equal(["Bearer cached", "Bearer fresh"], inner.Authorizations);
    }

    [Fact]
    public async Task Unauthorized_Twice_ReturnsTheSecond401()
    {
        var tokens = new FakeTokenProvider();
        var inner = new RecordingHandler(_ => HttpStatusCode.Unauthorized);

        using var response = await Get(Create(tokens, inner));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(2, inner.Authorizations.Count);
        Assert.Equal([false, true], tokens.ForceRefreshes);
    }

    [Fact]
    public async Task ExistingAuthorization_IsLeftAlone()
    {
        var tokens = new FakeTokenProvider();
        var inner = new RecordingHandler(_ => HttpStatusCode.Unauthorized);

        using var response = await Get(Create(tokens, inner), "mine");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(["Bearer mine"], inner.Authorizations);
        Assert.Empty(tokens.Calls);
    }

    [Fact]
    public async Task Unauthorized_WithoutAToken_IsNotSentAgain()
    {
        var tokens = new FakeTokenProvider(_ => string.Empty);
        var inner = new RecordingHandler(_ => HttpStatusCode.Unauthorized);

        using var response = await Get(Create(tokens, inner));

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Single(inner.Authorizations);
    }
}
