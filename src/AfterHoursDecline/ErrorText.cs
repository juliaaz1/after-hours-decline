using System.Security.Cryptography;
using System.Text.RegularExpressions;
using AfterHoursDecline.Graph;
using Microsoft.Identity.Client;

namespace AfterHoursDecline;

public static partial class ErrorText
{
    public static string Describe(Exception ex) => ex switch
    {
        DeclineConfigurationException or InvalidDataException => ex.Message,
        ODataError graph => string.IsNullOrWhiteSpace(graph.Error?.Code)
            ? $"{nameof(ODataError)} {graph.ResponseStatusCode}"
            : $"{nameof(ODataError)} {graph.ResponseStatusCode} {graph.Error.Code}",
        HttpRequestException { StatusCode: { } status } => $"{nameof(HttpRequestException)} {(int)status}",
        CryptographicException => Constants.SecureStorageFailedMessage,
        MsalException msal => DescribeMsal(msal),
        _ => ex.GetType().Name
    };

    private static string DescribeMsal(MsalException msal)
    {
        var aadsts = AadstsCode().Match(msal.Message);
        string?[] parts = [msal.GetType().Name, msal.ErrorCode, aadsts.Success ? aadsts.Value : null];
        return string.Join(' ', parts.Where(p => !string.IsNullOrWhiteSpace(p)));
    }

    [GeneratedRegex(Constants.AadstsCodePattern)]
    private static partial Regex AadstsCode();
}
