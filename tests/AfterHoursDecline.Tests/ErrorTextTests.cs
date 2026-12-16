using System.Security.Cryptography;
using AfterHoursDecline.Graph;
using Microsoft.Identity.Client;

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
    public void Describe_MsalServiceError_GivesTypeCodeAndAadstsNumberOnly()
    {
        var ex = new MsalServiceException(
            "invalid_grant",
            "AADSTS50173: The provided grant has expired for owner@example.com. Trace ID: secret-trace");

        Assert.Equal("MsalServiceException invalid_grant AADSTS50173", ErrorText.Describe(ex));
    }

    [Fact]
    public void Describe_MsalUiRequiredError_GivesTypeCodeAndAadstsNumber()
    {
        var ex = new MsalUiRequiredException("invalid_grant", "AADSTS700082: The refresh token has expired. AADSTS50000: later");

        Assert.Equal("MsalUiRequiredException invalid_grant AADSTS700082", ErrorText.Describe(ex));
    }

    [Fact]
    public void Describe_MsalErrorWithoutAadsts_GivesTypeAndCodeOnly()
    {
        var ex = new MsalClientException("authentication_canceled", "User canceled for owner@example.com");

        Assert.Equal("MsalClientException authentication_canceled", ErrorText.Describe(ex));
    }

    [Fact]
    public void Describe_OtherError_GivesTypeOnly()
    {
        Assert.Equal(nameof(InvalidOperationException), ErrorText.Describe(new InvalidOperationException("secret Dentist")));
    }

    [Fact]
    public void Describe_HttpRequestException_GivesStatus()
    {
        Assert.Equal(
            "HttpRequestException 502",
            ErrorText.Describe(new HttpRequestException("secret Dentist", null, System.Net.HttpStatusCode.BadGateway)));
    }

    [Fact]
    public void Describe_CryptographicException_GivesSecureStorageSentence()
    {
        Assert.Equal(Constants.SecureStorageFailedMessage, ErrorText.Describe(new CryptographicException("secret Dentist")));
    }
}
