using AfterHoursDecline.Auth;
using AfterHoursDecline.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Client;

namespace AfterHoursDecline.Window;

// Signs the one account in and out for the window. The service is stopped and the run lock held while the saved sign-in
// changes, and the service starts again afterwards when this stopped it. checkEnvironment lists what stops a sign-in
// before it starts. signInLocked signs in while the run lock is held.
internal sealed class WindowSignIn(
    IServiceControl service,
    Func<IReadOnlyList<string>> checkEnvironment,
    Func<CancellationToken, Task<SignInResult>> signInLocked,
    Func<ITokenStore> openStore,
    ILogger<WindowSignIn> logger) : ISignInService
{
    private readonly ILogger<WindowSignIn> _logger = logger;

    public async Task SignInAsync(CancellationToken ct)
    {
        if (checkEnvironment() is { Count: > 0 } problems)
        {
            throw new DeclineConfigurationException(string.Join(' ', problems));
        }
        await WithServiceStoppedAsync(() => SignInHoldingLockAsync(ct));
    }

    public Task SignOutAsync() =>
        WithServiceStoppedAsync(() =>
        {
            openStore().Delete();
            return Task.CompletedTask;
        });

    private async Task SignInHoldingLockAsync(CancellationToken ct)
    {
        try
        {
            await signInLocked(ct);
        }
        catch (MsalException ex) when (!ct.IsCancellationRequested)
        {
            throw new DeclineConfigurationException(string.Format(BridgeConstants.SignInFailed, ErrorText.Describe(ex)), ex);
        }
    }

    private async Task WithServiceStoppedAsync(Func<Task> work)
    {
        var stopped = false;
        try
        {
            if (service.IsRunning())
            {
                if (!service.TryStop())
                {
                    throw new DeclineConfigurationException(BridgeConstants.StillRunning);
                }
                stopped = true;
            }
            using var held = service.TryHoldRunLock() ?? throw new DeclineConfigurationException(BridgeConstants.StillRunning);
            await work();
        }
        finally
        {
            if (stopped)
            {
                StartAgain();
            }
        }
    }

    private void StartAgain()
    {
        try
        {
            service.Start()?.Dispose();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(BridgeConstants.ServiceNotStartedAgain, ErrorText.Describe(ex));
        }
    }
}
