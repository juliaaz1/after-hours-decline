using AfterHoursDecline.Graph;

namespace AfterHoursDecline.Tests;

public sealed class FakeTokenProvider(Func<Uri, string>? token = null) : IAccessTokenProvider
{
    public List<Uri> Calls { get; } = [];

    public IReadOnlyCollection<string> AllowedHosts { get; } = ["graph.microsoft.com"];

    public Task<string> GetAuthorizationTokenAsync(Uri uri, CancellationToken ct = default)
    {
        Calls.Add(uri);
        return Task.FromResult(token?.Invoke(uri) ?? "test-token");
    }
}
