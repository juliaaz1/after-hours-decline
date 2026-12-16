using System.Globalization;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Client.Extensions.Msal;

namespace AfterHoursDecline.Security;

public sealed class TokenStoreFactory
{
    private readonly Func<string, string?> _getEnv;
    private readonly ILogger _logger;
    private readonly Action<string> _verifyProtection;
    private readonly Func<string, string, ITokenStore> _openProtected;
    private readonly Lazy<StoreChoice> _choice;

    public TokenStoreFactory(Func<string, string?> getEnv, ILogger logger)
        : this(getEnv, logger, ProtectedTokenStore.Verify, (directory, fileName) => new ProtectedTokenStore(directory, fileName))
    {
    }

    internal TokenStoreFactory(
        Func<string, string?> getEnv,
        ILogger logger,
        Action<string> verifyProtection,
        Func<string, string, ITokenStore> openProtected)
    {
        _getEnv = getEnv;
        _logger = logger;
        _verifyProtection = verifyProtection;
        _openProtected = openProtected;
        _choice = new Lazy<StoreChoice>(Choose, LazyThreadSafetyMode.PublicationOnly);
        Directory = EnvironmentPaths.DataDir(getEnv);
    }

    public string Directory { get; }

    public string Protection => _choice.Value.Protected ? ProtectedTokenStore.SystemProtection : Constants.KeyProtectionName;

    public void EnsureAvailable() => _ = _choice.Value;

    public IReadOnlyList<string> CheckEnvironment()
    {
        try
        {
            EnsureAvailable();
            return [];
        }
        catch (DeclineConfigurationException ex)
        {
            return [ex.Message];
        }
    }

    // The error when protection names what can't protect saved sign-ins and no encryption key is set.
    internal static string ProtectionUnavailableText(string protection) =>
        string.Format(CultureInfo.InvariantCulture, Constants.ProtectionUnavailableFormat, protection, Constants.EncryptionKeyEnv);

    public ITokenStore Open(string itemName)
    {
        var choice = _choice.Value;
        var keyFilePath = Path.Combine(Directory, itemName + Constants.TokenFileExtension);
        if (!choice.Protected)
        {
            return new EncryptedFileStore(keyFilePath, choice.Key!);
        }
        return new MigratingTokenStore(
            _openProtected(Directory, itemName + Constants.ProtectedTokenFileExtension), keyFilePath, choice.Key, _logger);
    }

    private StoreChoice Choose()
    {
        if (KeyModeForced())
        {
            var forcedKey = EncryptionKeyReader.Read(_getEnv);
            _logger.LogInformation(
                "Saved sign-ins are protected with {Variable} because {ModeVariable} is {Mode}.",
                Constants.EncryptionKeyEnv,
                Constants.TokenProtectionEnv,
                Constants.TokenProtectionKey);
            return new StoreChoice(false, forcedKey);
        }

        Exception? unavailable = null;
        try
        {
            _verifyProtection(Directory);
        }
        catch (Exception ex) when (ex is MsalCachePersistenceException or PlatformNotSupportedException)
        {
            unavailable = ex;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new DeclineConfigurationException(
                $"The data folder {Directory} can't be used for saved sign-ins: {ex.Message} Check that it exists and that this user can write to it, or set {Constants.DataDirEnv} to another folder.",
                ex);
        }
        if (unavailable is null)
        {
            _logger.LogInformation("Saved sign-ins are protected with {Protection}.", ProtectedTokenStore.SystemProtection);
            return new StoreChoice(true, KeyIfValid());
        }

        _logger.LogInformation(
            "{Protection} isn't available for saved sign-ins: {Reason}",
            ProtectedTokenStore.SystemProtection,
            unavailable.GetBaseException().Message);
        if (string.IsNullOrWhiteSpace(_getEnv(Constants.EncryptionKeyEnv)))
        {
            throw new DeclineConfigurationException(ProtectionUnavailableText(ProtectedTokenStore.SystemProtection));
        }
        var key = EncryptionKeyReader.Read(_getEnv);
        _logger.LogInformation("Saved sign-ins are protected with {Variable}.", Constants.EncryptionKeyEnv);
        return new StoreChoice(false, key);
    }

    private bool KeyModeForced()
    {
        var mode = _getEnv(Constants.TokenProtectionEnv)?.Trim();
        if (string.IsNullOrEmpty(mode) || mode.Equals(Constants.TokenProtectionAuto, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }
        if (mode.Equals(Constants.TokenProtectionKey, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
        throw new DeclineConfigurationException(
            $"Environment variable {Constants.TokenProtectionEnv} must be {Constants.TokenProtectionAuto} or {Constants.TokenProtectionKey}.");
    }

    private byte[]? KeyIfValid()
    {
        try
        {
            return EncryptionKeyReader.Read(_getEnv);
        }
        catch (DeclineConfigurationException)
        {
            return null;
        }
    }

    private sealed record StoreChoice(bool Protected, byte[]? Key);
}
