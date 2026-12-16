using System.Globalization;

namespace AfterHoursDecline.Graph;

public static class ResponseLimit
{
    public static InvalidDataException TooLarge(long maxBytes) =>
        new(string.Format(
            CultureInfo.InvariantCulture, Constants.ResponseTooLargeFormat, maxBytes / Constants.BytesPerMegabyte));
}
