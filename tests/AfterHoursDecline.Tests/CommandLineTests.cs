namespace AfterHoursDecline.Tests;

public sealed class CommandLineTests
{
    private static string[] Args(string line) => line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    [Theory]
    [InlineData("")]
    [InlineData("run")]
    [InlineData("run --hidden")]
    [InlineData("run --no-tray")]
    [InlineData("run --hidden --no-tray")]
    [InlineData("once")]
    [InlineData("dry-run")]
    [InlineData("sign-in")]
    [InlineData("sign-in --device-code")]
    [InlineData("settings")]
    [InlineData("settings --self-test")]
    [InlineData("settings --hidden")]
    public void UnknownArgument_ArgumentsTheCommandTakes_AreFine(string line)
    {
        Assert.Null(CommandLine.UnknownArgument(Args(line)));
    }

    [Theory]
    [InlineData("once --hidden", "Unexpected argument '--hidden' after 'once'.")]
    [InlineData("once --no-tray", "Unexpected argument '--no-tray' after 'once'.")]
    [InlineData("run --device-code", "Unexpected argument '--device-code' after 'run'.")]
    [InlineData("run --hidden extra", "Unexpected argument 'extra' after 'run'.")]
    [InlineData("run --no-tray --no-tray", "Unexpected argument '--no-tray' after 'run'.")]
    [InlineData("dry-run --hidden", "Unexpected argument '--hidden' after 'dry-run'.")]
    [InlineData("sign-in --device-code --device-code", "Unexpected argument '--device-code' after 'sign-in'.")]
    [InlineData("sign-in --hidden", "Unexpected argument '--hidden' after 'sign-in'.")]
    [InlineData("sign-in work", "Unexpected argument 'work' after 'sign-in'.")]
    [InlineData("settings --no-tray", "Unexpected argument '--no-tray' after 'settings'.")]
    public void UnknownArgument_AnythingElse_IsNamed(string line, string message)
    {
        Assert.Equal(message, CommandLine.UnknownArgument(Args(line)));
    }

    [Theory]
    [InlineData("run --hidden --no-tray", "run --no-tray")]
    [InlineData("run --hidden", "run")]
    public void RelaunchArguments_KeepNoTray(string line, string expected)
    {
        Assert.Equal(Args(expected), CommandLine.RelaunchArguments(Args(line)));
    }
}
