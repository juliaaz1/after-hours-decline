using AfterHoursDecline.Auth;
using AfterHoursDecline.Settings;
using Microsoft.Extensions.Logging.Abstractions;

namespace AfterHoursDecline.Tests;

public sealed class EffectiveEnvironmentTests
{
    private const string FileClientId = "11111111-1111-1111-1111-111111111111";
    private const string FileTenant = "22222222-2222-2222-2222-222222222222";
    private const string EnvClientId = "33333333-3333-3333-3333-333333333333";

    private static readonly ConnectionSettings Connection = new(FileClientId, FileTenant);

    [Fact]
    public void EnvWins_WhenSet()
    {
        var env = EffectiveEnvironment.Create(
            name => name == Constants.MsClientIdEnv ? EnvClientId : null, Connection);

        Assert.Equal(EnvClientId, env(Constants.MsClientIdEnv));
        Assert.Equal(FileTenant, env(Constants.MsTenantEnv));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ConnectionUsed_WhenEnvBlank(string? blank)
    {
        var env = EffectiveEnvironment.Create(_ => blank, Connection);

        Assert.Equal(FileClientId, env(Constants.MsClientIdEnv));
        Assert.Equal(FileTenant, env(Constants.MsTenantEnv));
    }

    [Fact]
    public void NoConnection_GivesTheProcessValue()
    {
        var env = EffectiveEnvironment.Create(_ => null, null);

        Assert.Null(env(Constants.MsClientIdEnv));
    }

    [Fact]
    public void OtherNames_PassThrough()
    {
        var env = EffectiveEnvironment.Create(
            name => name == Constants.DataDirEnv ? "data" : null, Connection);

        Assert.Equal("data", env(Constants.DataDirEnv));
        Assert.Null(env("SOMETHING_ELSE"));
    }

    [Fact]
    public void SignIn_UsesConnectionClientId_WhenNoEnv()
    {
        var dataDir = Path.Combine(Path.GetTempPath(), "ahd-effective-tests", Guid.NewGuid().ToString("N"));
        var processEnv = (Func<string, string?>)(name => name == Constants.DataDirEnv ? dataDir : null);
        var getEnv = EffectiveEnvironment.Create(processEnv, Connection);
        var stores = TestTokenStores.Create(getEnv, protectionAvailable: true, new FakeTokenStores());

        var errors = new MicrosoftSignIn(NullLogger<MicrosoftSignIn>.Instance, getEnv, stores).CheckEnvironment();

        Assert.Empty(errors);
    }
}
