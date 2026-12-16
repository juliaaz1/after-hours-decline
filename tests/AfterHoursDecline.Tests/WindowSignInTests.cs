using AfterHoursDecline.Auth;
using AfterHoursDecline.Security;
using AfterHoursDecline.Window;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Identity.Client;

namespace AfterHoursDecline.Tests;

public sealed class WindowSignInTests
{
    private const string StillRunning =
        "The service is still running, so you can't sign in now. Stop it on the General page and try again.";

    private static readonly TimeSpan Timeout = TimeSpan.FromMinutes(5);

    private readonly List<string> _log = [];
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 15, 30, 0, TimeSpan.Zero));
    private readonly FakeServiceControl _service;
    private readonly LoggingStore _store;
    private readonly TaskCompletionSource _signInStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private IReadOnlyList<string> _environmentProblems = [];
    private Func<CancellationToken, Task<SignInResult>> _signIn;

    public WindowSignInTests()
    {
        _service = new FakeServiceControl(_log);
        _store = new LoggingStore(_log) { Data = [1, 2, 3] };
        _signIn = _ =>
        {
            _log.Add("signin");
            return Task.FromResult(new SignInResult("someone@example.com", false));
        };
    }

    private SignInCoordinator Coordinator() =>
        new(
            new WindowSignIn(_service, () => _environmentProblems, ct => _signIn(ct), () => _store, NullLogger<WindowSignIn>.Instance),
            Timeout,
            _time);

    // A sign-in that waits for its token to be cancelled.
    private void WaitForCancel() =>
        _signIn = async ct =>
        {
            _log.Add("signin");
            _signInStarted.SetResult();
            await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            return new SignInResult("someone@example.com", false);
        };

    [Fact]
    public async Task SignIn_WhileRunning_StopsHoldsLockAndRestarts()
    {
        _service.Running = true;

        var outcome = await Coordinator().SignInAsync(CancellationToken.None);

        Assert.Equal(SignInOutcome.SignedIn, outcome);
        Assert.Equal(["stop", "lock", "signin", "unlock", "start"], _log);
    }

    [Fact]
    public async Task SignIn_Cancelled_RestartsAndLeavesOldSignIn()
    {
        _service.Running = true;
        WaitForCancel();
        var coordinator = Coordinator();
        var open = coordinator.SignInAsync(CancellationToken.None);
        await _signInStarted.Task;

        coordinator.Cancel();

        Assert.Equal(SignInOutcome.Cancelled, await open);
        Assert.Equal(["stop", "lock", "signin", "unlock", "start"], _log);
        Assert.Equal([1, 2, 3], _store.Data);
    }

    [Fact]
    public async Task SignIn_TimedOut_RestartsAndLeavesOldSignIn()
    {
        _service.Running = true;
        WaitForCancel();
        var open = Coordinator().SignInAsync(CancellationToken.None);
        await _signInStarted.Task;

        _time.Advance(Timeout);

        Assert.Equal(SignInOutcome.TimedOut, await open);
        Assert.Equal(["stop", "lock", "signin", "unlock", "start"], _log);
        Assert.Equal([1, 2, 3], _store.Data);
    }

    [Fact]
    public async Task SignIn_ServiceWontStop_IsRefused_NothingChanged()
    {
        _service.Running = true;
        _service.CanStop = false;

        var error = await Assert.ThrowsAsync<DeclineConfigurationException>(() => Coordinator().SignInAsync(CancellationToken.None));

        Assert.Equal(StillRunning, error.Message);
        Assert.Equal(["stop"], _log);
        Assert.Equal([1, 2, 3], _store.Data);
    }

    [Fact]
    public async Task SignIn_LockHeldElsewhere_IsRefused()
    {
        _service.LockHeldElsewhere = true;

        var error = await Assert.ThrowsAsync<DeclineConfigurationException>(() => Coordinator().SignInAsync(CancellationToken.None));

        Assert.Equal(StillRunning, error.Message);
        Assert.Empty(_log);
    }

    [Fact]
    public async Task SignIn_LockHeldElsewhereAfterAStop_StartsTheServiceAgain()
    {
        _service.Running = true;
        _service.LockHeldElsewhere = true;

        await Assert.ThrowsAsync<DeclineConfigurationException>(() => Coordinator().SignInAsync(CancellationToken.None));

        Assert.Equal(["stop", "start"], _log);
    }

    [Fact]
    public async Task SignIn_NotRunningBefore_IsNotStarted()
    {
        await Coordinator().SignInAsync(CancellationToken.None);

        Assert.Equal(["lock", "signin", "unlock"], _log);
        Assert.Equal(0, _service.Starts);
    }

    [Fact]
    public async Task SignIn_EnvironmentProblem_IsRefusedBeforeStopping()
    {
        _service.Running = true;
        _environmentProblems = ["Environment variable AHD_MS_CLIENT_ID is not set."];

        var error = await Assert.ThrowsAsync<DeclineConfigurationException>(() => Coordinator().SignInAsync(CancellationToken.None));

        Assert.Equal("Environment variable AHD_MS_CLIENT_ID is not set.", error.Message);
        Assert.Empty(_log);
    }

    [Fact]
    public async Task SignIn_MicrosoftRefuses_RestartsAndGivesPlainError()
    {
        _service.Running = true;
        _signIn = _ => throw new MsalClientException("authentication_failed", "Detail with someone@example.com in it.");

        var error = await Assert.ThrowsAsync<DeclineConfigurationException>(() => Coordinator().SignInAsync(CancellationToken.None));

        Assert.Equal("Sign-in failed: MsalClientException authentication_failed", error.Message);
        Assert.Equal(["stop", "lock", "unlock", "start"], _log);
    }

    [Fact]
    public async Task SignOut_DeletesStoreItem_UnderLock()
    {
        _service.Running = true;

        Assert.True(await Coordinator().SignOutAsync());

        Assert.Equal(["stop", "lock", "delete", "unlock", "start"], _log);
        Assert.Null(_store.Data);
    }

    [Fact]
    public async Task SignOut_ServiceWontStop_IsRefused_KeepsTheSignIn()
    {
        _service.Running = true;
        _service.CanStop = false;

        var error = await Assert.ThrowsAsync<DeclineConfigurationException>(() => Coordinator().SignOutAsync());

        Assert.Contains("still running", error.Message);
        Assert.Equal([1, 2, 3], _store.Data);
    }

    private sealed class LoggingStore(List<string> log) : ITokenStore
    {
        public string Name => "tokens-owner";

        public string Protection => "test protection";

        public byte[]? Data { get; set; }

        public byte[]? Read() => Data;

        public void Write(byte[] data) => Data = data;

        public void Delete()
        {
            log.Add("delete");
            Data = null;
        }
    }
}
