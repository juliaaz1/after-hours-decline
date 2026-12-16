using AfterHoursDecline.Graph;

namespace AfterHoursDecline.Tests;

public sealed class FakeTokenProvider(Func<Uri, bool, string>? token = null) : IAccessTokenProvider
{
    public FakeTokenProvider(Func<Uri, string> token) : this((uri, _) => token(uri))
    {
    }

    public List<Uri> Calls { get; } = [];

    public List<bool> ForceRefreshes { get; } = [];

    public IReadOnlyCollection<string> AllowedHosts { get; } = ["graph.microsoft.com"];

    public Task<string> GetAuthorizationTokenAsync(Uri uri, bool forceRefresh, CancellationToken ct)
    {
        Calls.Add(uri);
        ForceRefreshes.Add(forceRefresh);
        return Task.FromResult(token?.Invoke(uri, forceRefresh) ?? "test-token");
    }
}
