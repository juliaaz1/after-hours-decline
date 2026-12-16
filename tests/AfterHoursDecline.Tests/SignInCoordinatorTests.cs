using AfterHoursDecline.Window;

namespace AfterHoursDecline.Tests;

public sealed class SignInCoordinatorTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 15, 30, 0, TimeSpan.Zero));
    private readonly FakeSignInService _service = new();

    private SignInCoordinator Coordinator() => new(_service, Timeout, _time);

    [Fact]
    public async Task SignIn_Completes()
    {
        var outcome = await Coordinator().SignInAsync(CancellationToken.None);

        Assert.Equal(SignInOutcome.SignedIn, outcome);
        Assert.Equal(1, _service.SignIns);
    }

    [Fact]
    public async Task SignIn_WhileAnotherIsOpen_IsBusy()
    {
        var coordinator = Coordinator();
        _service.Hold();
        var first = coordinator.SignInAsync(CancellationToken.None);
        await _service.Started;

        Assert.Equal(SignInOutcome.Busy, await coordinator.SignInAsync(CancellationToken.None));
        Assert.False(await coordinator.SignOutAsync());

        _service.Finish();
        Assert.Equal(SignInOutcome.SignedIn, await first);
        Assert.True(await coordinator.SignOutAsync());
        Assert.Equal(SignInOutcome.SignedIn, await coordinator.SignInAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Cancel_StopsTheOpenSignIn()
    {
        var coordinator = Coordinator();
        _service.Hold();
        var open = coordinator.SignInAsync(CancellationToken.None);
        await _service.Started;

        Assert.True(coordinator.Cancel());

        Assert.Equal(SignInOutcome.Cancelled, await open);
        Assert.False(coordinator.Cancel());
    }

    [Fact]
    public async Task Timeout_StopsTheOpenSignIn()
    {
        var coordinator = Coordinator();
        _service.Hold();
        var open = coordinator.SignInAsync(CancellationToken.None);
        await _service.Started;

        _time.Advance(Timeout);

        Assert.Equal(SignInOutcome.TimedOut, await open);
    }

    [Fact]
    public async Task WindowClosing_CancelsTheOpenSignIn()
    {
        var coordinator = Coordinator();
        using var closing = new CancellationTokenSource();
        _service.Hold();
        var open = coordinator.SignInAsync(closing.Token);
        await _service.Started;

        await closing.CancelAsync();

        Assert.Equal(SignInOutcome.Cancelled, await open);
    }

    [Fact]
    public async Task SignOut_RunsTheService()
    {
        Assert.True(await Coordinator().SignOutAsync());
        Assert.Equal(1, _service.SignOuts);
    }

    [Fact]
    public async Task SignIn_Fails_ReleasesTheCoordinator()
    {
        var coordinator = Coordinator();
        _service.Fail = new InvalidOperationException("no");

        await Assert.ThrowsAsync<InvalidOperationException>(() => coordinator.SignInAsync(CancellationToken.None));

        _service.Fail = null;
        Assert.Equal(SignInOutcome.SignedIn, await coordinator.SignInAsync(CancellationToken.None));
    }

    private sealed class FakeSignInService : ISignInService
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private TaskCompletionSource? _release;

        public Task Started => _started.Task;

        public int SignIns { get; private set; }

        public int SignOuts { get; private set; }

        public Exception? Fail { get; set; }

        public void Hold() => _release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Finish() => _release!.SetResult();

        public async Task SignInAsync(CancellationToken ct)
        {
            SignIns++;
            _started.TrySetResult();
            if (Fail is not null)
            {
                throw Fail;
            }
            if (_release is { } release)
            {
                await release.Task.WaitAsync(ct);
            }
        }

        public Task SignOutAsync()
        {
            SignOuts++;
            return Task.CompletedTask;
        }
    }
}
