using Microsoft.Graph.Models.ODataErrors;

namespace AfterHoursDecline.Tests;

public sealed class ErrorTextTests
{
    private static ODataError GraphError() => new()
    {
        ResponseStatusCode = 403,
        Error = new MainError { Code = "ErrorAccessDenied", Message = "secret body Dentist" }
    };

    [Fact]
    public void Describe_ODataError_GivesStatusAndCodeOnly()
    {
        var text = ErrorText.Describe(GraphError());

        Assert.Contains("403", text);
        Assert.Contains("ErrorAccessDenied", text);
        Assert.DoesNotContain("Dentist", text);
    }

    [Fact]
    public void Describe_ODataErrorWithoutCode_GivesStatus()
    {
        Assert.Equal("ODataError 500", ErrorText.Describe(new ODataError { ResponseStatusCode = 500 }));
    }

    [Fact]
    public void Describe_ConfigurationError_GivesMessage()
    {
        Assert.Equal("Run: sign-in", ErrorText.Describe(new DeclineConfigurationException("Run: sign-in")));
    }

    [Fact]
    public void Describe_InvalidData_GivesItsMessage()
    {
        Assert.Equal(
            "The calendar has more than 50 pages.",
            ErrorText.Describe(new InvalidDataException("The calendar has more than 50 pages.")));
    }

    [Fact]
    public void Describe_OtherError_GivesTypeOnly()
    {
        Assert.Equal(nameof(InvalidOperationException), ErrorText.Describe(new InvalidOperationException("secret Dentist")));
    }
}
