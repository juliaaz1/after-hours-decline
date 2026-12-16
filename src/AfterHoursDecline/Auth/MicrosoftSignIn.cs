using System.Security.Cryptography;
using AfterHoursDecline.Graph;
using AfterHoursDecline.Running;
using AfterHoursDecline.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Client;

namespace AfterHoursDecline.Auth;

// Username is the account that signed in. FirstRunReset is true when the first-run time was reset.
public sealed record SignInResult(string Username, bool FirstRunReset);

public sealed class MicrosoftSignIn
{
    internal static readonly string[] Scopes = [Constants.CalendarsScope, Constants.MailboxSettingsScope];

    internal const string TokenItemName = Constants.TokenFilePrefix + Constants.AccountKey;

    private const string FirstRunResetMessage =
        "The first-run time was reset because the account changed or there was no saved sign-in. "
        + "The next real run records a new one.";

    private readonly ILogger<MicrosoftSignIn> _logger;
    private readonly Func<string, string?> _getEnv;
    private readonly TokenStoreFactory _stores;
    private readonly Lazy<IPublicClientApplication> _app;

    public MicrosoftSignIn(ILogger<MicrosoftSignIn> logger, Func<string, string?> getEnv, TokenStoreFactory stores)
    {
        _logger = logger;
        _getEnv = getEnv;
        _stores = stores;
        _app = new Lazy<IPublicClientApplication>(() => BuildApp(getEnv, stores, logger));
    }

    public IReadOnlyList<string> CheckEnvironment() => CheckEnvironment($"Environment variable {Constants.MsClientIdEnv} is not set.");

    // Lists missingClientId when no app ID is set, then the problems of the saved sign-in's store.
    public IReadOnlyList<string> CheckEnvironment(string missingClientId)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(_getEnv(Constants.MsClientIdEnv)))
        {
            errors.Add(missingClientId);
        }
        errors.AddRange(_stores.CheckEnvironment());
        return errors;
    }

    public async Task SignInAsync(bool deviceCode, CancellationToken ct)
    {
        using var runLock = RunLock.AcquireForSignIn(EnvironmentPaths.DataDir(_getEnv));
        await SignInLockedAsync(deviceCode, Console.Out, ct);
    }

    // Signs in while the caller holds the run lock. Prints to output what the command line prints.
    public async Task<SignInResult> SignInLockedAsync(bool deviceCode, TextWriter output, CancellationToken ct)
    {
        var app = BuildApp(_getEnv, _stores, _logger);
        var cachedBefore = (await app.GetAccountsAsync()).ToList();
        AuthenticationResult result;
        if (deviceCode)
        {
            result = await app.AcquireTokenWithDeviceCode(Scopes, callback =>
            {
                output.WriteLine(callback.Message);
                return Task.CompletedTask;
            }).ExecuteAsync(ct);
        }
        else
        {
            result = await app.AcquireTokenInteractive(Scopes).ExecuteAsync(ct);
        }
        await RemoveOtherAccountsAsync(app, result.Account);
        var marker = new FirstRunMarker(EnvironmentPaths.DataDir(_getEnv));
        var reset = ResetFirstRunIfAccountChanged(cachedBefore, result.Account, marker);
        if (reset)
        {
            _logger.LogInformation(FirstRunResetMessage);
            output.WriteLine(FirstRunResetMessage);
        }
        _logger.LogInformation("Signed in");
        output.WriteLine($"Signed in as {result.Account.Username}.");
        return new SignInResult(result.Account.Username, reset);
    }

    public static bool ResetFirstRunIfAccountChanged(
        IEnumerable<IAccount> cachedBefore, IAccount signedIn, FirstRunMarker marker)
    {
        var before = cachedBefore.ToList();
        var sameAccount = signedIn.HomeAccountId?.Identifier is { } id
            && before.Count > 0
            && before.All(a => a.HomeAccountId?.Identifier == id);
        return !sameAccount && marker.Delete();
    }

    public static async Task RemoveOtherAccountsAsync(IClientApplicationBase app, IAccount kept)
    {
        foreach (var account in await app.GetAccountsAsync())
        {
            if (account.HomeAccountId.Identifier != kept.HomeAccountId.Identifier)
            {
                await app.RemoveAsync(account);
            }
        }
    }

    public IAccessTokenProvider CreateTokenProvider() => new MsalAccessTokenProvider(_app, Scopes, SavedSignInFits);

    // False only when the saved sign-in was made for another app ID or tenant than the ones in use now.
    private bool SavedSignInFits()
    {
        try
        {
            var data = _stores.Open(TokenItemName).Read();
            return SavedMicrosoftSignIn.Parse(data) is not { } saved
                || saved.Fits(_getEnv(Constants.MsClientIdEnv), ResolveTenant(_getEnv));
        }
        catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException or DeclineConfigurationException)
        {
            return true;
        }
    }

    public async Task<string> ReadAccountIdAsync()
    {
        var account = await CachedAccountAsync(_app.Value);
        return account.HomeAccountId.Identifier;
    }

    private static async Task<IAccount> CachedAccountAsync(IClientApplicationBase app) =>
        (await app.GetAccountsAsync()).FirstOrDefault()
        ?? throw new DeclineConfigurationException(Constants.NoSavedSignInMessage, SignInFailure.Missing);

    public static string ResolveTenant(Func<string, string?> getEnv)
    {
        var tenant = getEnv(Constants.MsTenantEnv);
        return string.IsNullOrWhiteSpace(tenant) ? Constants.DefaultMsTenant : tenant.Trim();
    }

    internal static IPublicClientApplication BuildApp(Func<string, string?> getEnv, TokenStoreFactory stores, ILogger logger)
    {
        var clientId = getEnv(Constants.MsClientIdEnv);
        if (string.IsNullOrWhiteSpace(clientId))
        {
            throw new DeclineConfigurationException($"Environment variable {Constants.MsClientIdEnv} is not set.");
        }
        var app = PublicClientApplicationBuilder.Create(clientId)
            .WithAuthority(Constants.MsAuthorityBase + ResolveTenant(getEnv))
            .WithRedirectUri(Constants.LoopbackRedirectUri)
            .Build();

        MsalCacheBinder.Bind(app.UserTokenCache, stores.Open(TokenItemName), logger);
        return app;
    }

    private sealed class MsalAccessTokenProvider(
        Lazy<IPublicClientApplication> lazyApp, string[] scopes, Func<bool> savedSignInFits)
        : IAccessTokenProvider
    {
        public IReadOnlyCollection<string> AllowedHosts { get; } = [Constants.GraphHost];

        public async Task<string> GetAuthorizationTokenAsync(Uri uri, bool forceRefresh, CancellationToken ct)
        {
            if (uri.Scheme != Uri.UriSchemeHttps
                || !AllowedHosts.Contains(uri.Host, StringComparer.OrdinalIgnoreCase))
            {
                return string.Empty;
            }
            var app = lazyApp.Value;
            IAccount account;
            try
            {
                account = await CachedAccountAsync(app);
            }
            catch (DeclineConfigurationException ex)
            {
                throw Unusable(SignInFailure.Missing, ex);
            }
            try
            {
                var result = await app.AcquireTokenSilent(scopes, account).WithForceRefresh(forceRefresh).ExecuteAsync(ct);
                return result.AccessToken;
            }
            catch (MsalUiRequiredException ex)
            {
                throw Unusable(SignInFailure.Expired, ex);
            }
        }

        // The error for a saved sign-in that can't be used. One made for another app ID or tenant says so.
        private DeclineConfigurationException Unusable(SignInFailure failure, Exception? inner)
        {
            if (!savedSignInFits())
            {
                failure = SignInFailure.Mismatch;
            }
            var message = failure switch
            {
                SignInFailure.Mismatch => Constants.SignInMismatchMessage,
                SignInFailure.Expired => Constants.SignInExpiredMessage,
                _ => Constants.NoSavedSignInMessage
            };
            return new DeclineConfigurationException(message, failure, inner);
        }
    }
}
