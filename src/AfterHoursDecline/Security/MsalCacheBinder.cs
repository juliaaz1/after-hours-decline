using System.Security.Cryptography;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Client;

namespace AfterHoursDecline.Security;

public static class MsalCacheBinder
{
    public static void Bind(ITokenCache cache, EncryptedFileStore store, ILogger logger)
    {
        cache.SetBeforeAccess(args =>
        {
            byte[]? data;
            try
            {
                data = store.Read();
            }
            catch (CryptographicException)
            {
                logger.LogWarning(
                    "The token cache {File} could not be decrypted with {Variable}; treating it as empty. Run sign-in to replace it.",
                    Path.GetFileName(store.Path),
                    Constants.EncryptionKeyEnv);
                return;
            }
            if (data is not null)
            {
                args.TokenCache.DeserializeMsalV3(data);
            }
        });
        cache.SetAfterAccess(args =>
        {
            if (args.HasStateChanged)
            {
                store.Write(args.TokenCache.SerializeMsalV3());
            }
        });
    }
}
