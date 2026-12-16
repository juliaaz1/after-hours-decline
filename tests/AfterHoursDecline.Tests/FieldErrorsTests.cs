using AfterHoursDecline.Window;

namespace AfterHoursDecline.Tests;

public sealed class FieldErrorsTests
{
    [Theory]
    [InlineData("horizonDays is 99 but must be between 1 and 14.", "horizonDays")]
    [InlineData("message is 2000 characters but must be at most 1000.", "message")]
    [InlineData("allow.organizers has an empty entry.", "allow.organizers")]
    [InlineData("allow.domains entry 'a@b.example' must be a domain without '@'. Put email addresses in allow.organizers.", "allow.domains")]
    [InlineData("action 'maybe' is not one of: Decline, Tentative.", "action")]
    [InlineData("Cannot parse settings.yaml at line 2, column 3: bad", "")]
    public void From_PairsEachErrorWithItsSetting(string error, string path)
    {
        var field = Assert.Single(FieldErrors.From([error]));

        Assert.Equal(path, field.Path);
        Assert.Equal(error, field.Message);
    }
}
