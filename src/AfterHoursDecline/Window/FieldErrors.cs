using System.Text.RegularExpressions;

namespace AfterHoursDecline.Window;

// Pairs each settings error with the setting it names, such as allow.domains. Errors that name no setting get an empty path.
internal static partial class FieldErrors
{
    public static List<FieldError> From(IReadOnlyList<string> errors) =>
        errors.Select(error => new FieldError(PathOf(error), error)).ToList();

    private static string PathOf(string error)
    {
        var field = FieldPath().Match(error);
        return field.Success ? field.Groups[BridgeConstants.PathGroup].Value : string.Empty;
    }

    [GeneratedRegex(BridgeConstants.FieldPathPattern)]
    private static partial Regex FieldPath();
}
