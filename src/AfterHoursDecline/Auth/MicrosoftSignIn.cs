using AfterHoursDecline.Running;
using AfterHoursDecline.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Client;
using Microsoft.Kiota.Abstractions.Authentication;

namespace AfterHoursDecline.Auth;

public sealed class MicrosoftSignIn
{
    internal static readonly string[] Scopes = [Constants.CalendarsScope, Constants.MailboxSettingsScope];

    private const string FirstRunResetMessage =
        "The first-run time was reset because the account changed or there was no saved sign-in. "
        + "The next real run records a new one.";

    private readonly ILogger<MicrosoftSignIn> _logger;
    private readonly Func<string, string?> _getEnv;
    private readonly Lazy<IPublicClientApplication> _app;

    public MicrosoftSignIn(ILogger<MicrosoftSignIn> logger, Func<string, string?> getEnv)
    {
        _logger = logger;
        _getEnv = getEnv;
        _app = new Lazy<IPublicClientApplication>(() => BuildApp(getEnv, logger));
    }

    public static IReadOnlyList<string> CheckEnvironment(Func<string, string?> getEnv)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(getEnv(Constants.MsClientIdEnv)))
        {
            errors.Add($"Environment variable {Constants.MsClientIdEnv} is not set.");
        }
        try
        {
            EncryptionKeyReader.Read(getEnv);
        }
        catch (DeclineConfigurationException ex)
        {
            errors.Add(ex.Message);
        }
        return errors;
    }

    public async Task SignInAsync(bool deviceCode, CancellationToken ct)
    {
        using var runLock = RunLock.AcquireForSignIn(EnvironmentPaths.DataDir(_getEnv));
        var app = BuildApp(_getEnv, _logger);
        var cachedBefore = (await app.GetAccountsAsync()).ToList();
        AuthenticationResult result;
        if (deviceCode)
        {
            result = await app.AcquireTokenWithDeviceCode(Scopes, callback =>
            {
                Console.WriteLine(callback.Message);
                return Task.CompletedTask;
            }).ExecuteAsync(ct);
        }
        else
        {
            result = await app.AcquireTokenInteractive(Scopes).ExecuteAsync(ct);
        }
        await RemoveOtherAccountsAsync(app, result.Account);
        var marker = new FirstRunMarker(EnvironmentPaths.DataDir(_getEnv));
        if (ResetFirstRunIfAccountChanged(cachedBefore, result.Account, marker))
        {
            _logger.LogInformation(FirstRunResetMessage);
            Console.WriteLine(FirstRunResetMessage);
        }
        _logger.LogInformation("Signed in");
        Console.WriteLine($"Signed in as {result.Account.Username}.");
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

    public IAuthenticationProvider CreateAuthProvider() =>
        new BaseBearerTokenAuthenticationProvider(new MsalAccessTokenProvider(_app, Scopes));

    public async Task<string> ReadAccountIdAsync()
    {
        var account = await CachedAccountAsync(_app.Value);
        return account.HomeAccountId.Identifier;
    }

    private static async Task<IAccount> CachedAccountAsync(IClientApplicationBase app) =>
        (await app.GetAccountsAsync()).FirstOrDefault()
        ?? throw new DeclineConfigurationException($"No cached sign-in. Run: {Constants.CommandSignIn}");

    public static string ResolveTenant(Func<string, string?> getEnv)
    {
        var tenant = getEnv(Constants.MsTenantEnv);
        return string.IsNullOrWhiteSpace(tenant) ? Constants.DefaultMsTenant : tenant.Trim();
    }

    internal static IPublicClientApplication BuildApp(Func<string, string?> getEnv, ILogger logger)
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

        var dataDir = EnvironmentPaths.DataDir(getEnv);
        var path = Path.Combine(dataDir, Constants.TokenFilePrefix + Constants.AccountKey + Constants.TokenFileExtension);
        MsalCacheBinder.Bind(app.UserTokenCache, new EncryptedFileStore(path, EncryptionKeyReader.Read(getEnv)), logger);
        return app;
    }

    private sealed class MsalAccessTokenProvider(Lazy<IPublicClientApplication> lazyApp, string[] scopes)
        : IAccessTokenProvider
    {
        public AllowedHostsValidator AllowedHostsValidator { get; } = new([Constants.GraphHost]);

        public async Task<string> GetAuthorizationTokenAsync(
            Uri uri,
            Dictionary<string, object>? additionalAuthenticationContext = null,
            CancellationToken cancellationToken = default)
        {
            if (uri.Scheme != Uri.UriSchemeHttps || !AllowedHostsValidator.IsUrlHostValid(uri))
            {
                return string.Empty;
            }
            var app = lazyApp.Value;
            var account = await CachedAccountAsync(app);
            try
            {
                var result = await app.AcquireTokenSilent(scopes, account).ExecuteAsync(cancellationToken);
                return result.AccessToken;
            }
            catch (MsalUiRequiredException ex)
            {
                throw new DeclineConfigurationException(
                    $"The sign-in has expired. Run: {Constants.CommandSignIn}", ex);
            }
        }
    }
}
