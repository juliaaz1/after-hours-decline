using System.Runtime.InteropServices;
using AfterHoursDecline;
using AfterHoursDecline.Auth;
using AfterHoursDecline.Running;
using AfterHoursDecline.Settings;
using Microsoft.Extensions.Logging;
using Constants = AfterHoursDecline.Constants;

const string Help = """
    Usage: after-hours-decline <command>

    Commands:
      run                    Check for new invites every poll interval until stopped.
      once                   Check once and answer invites outside your working hours.
      dry-run                Print the answers a run would send and send nothing.
      sign-in [--device-code]  Sign in and cache the token.
    """;

if (args.Length == 0 || args[0] == Constants.HelpFlag)
{
    Console.WriteLine(Help);
    return Constants.ExitOk;
}

var command = args[0];
if (command is not (Constants.CommandRun or Constants.CommandOnce or Constants.CommandDryRun or Constants.CommandSignIn))
{
    Console.Error.WriteLine($"Unknown command '{command}'.");
    Console.Error.WriteLine(Help);
    return Constants.ExitFailed;
}

using var loggerFactory = LoggerFactory.Create(b => b
    .AddSimpleConsole(o => o.TimestampFormat = "HH:mm:ss ")
    .AddConsole(o => o.LogToStandardErrorThreshold = LogLevel.Trace));
var programLogger = loggerFactory.CreateLogger("AfterHoursDecline");

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};
using var sigterm = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
{
    context.Cancel = true;
    cts.Cancel();
});

try
{
    var microsoftErrors = MicrosoftSignIn.CheckEnvironment(Environment.GetEnvironmentVariable);
    if (microsoftErrors.Count > 0)
    {
        PrintErrors(new SettingsException(microsoftErrors));
        return Constants.ExitSettings;
    }
    var microsoft = new MicrosoftSignIn(loggerFactory.CreateLogger<MicrosoftSignIn>(), Environment.GetEnvironmentVariable);

    if (command == Constants.CommandSignIn)
    {
        await microsoft.SignInAsync(args.Contains(Constants.DeviceCodeFlag), cts.Token);
        return Constants.ExitOk;
    }

    var settings = LoadSettings();
    if (settings is null)
    {
        return Constants.ExitSettings;
    }

    var runner = CreateRunner(settings, microsoft);
    if (runner is null)
    {
        return Constants.ExitFailed;
    }

    if (command == Constants.CommandRun)
    {
        await runner.RunAsync(cts.Token);
        return Constants.ExitOk;
    }
    return await runner.RunOnceAsync(command == Constants.CommandDryRun, cts.Token);
}
catch (OperationCanceledException) when (cts.IsCancellationRequested)
{
    return Constants.ExitOk;
}
catch (Exception ex)
{
    programLogger.LogError("Command failed: {Reason}", ErrorText.Describe(ex));
    return Constants.ExitFailed;
}

IRunner? CreateRunner(DeclineSettings settings, MicrosoftSignIn signIn)
{
    Console.Error.WriteLine("Not built yet");
    return null;
}

DeclineSettings? LoadSettings()
{
    try
    {
        var settingsPath = Environment.GetEnvironmentVariable(Constants.SettingsPathEnv) ?? Constants.DefaultSettingsPath;
        return SettingsLoader.Load(settingsPath);
    }
    catch (SettingsException ex)
    {
        PrintErrors(ex);
        return null;
    }
}

void PrintErrors(SettingsException ex)
{
    foreach (var error in ex.Errors)
    {
        Console.Error.WriteLine(error);
    }
}
