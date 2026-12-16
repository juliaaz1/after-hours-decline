using System.Runtime.InteropServices;
using AfterHoursDecline;
using AfterHoursDecline.Auth;
using AfterHoursDecline.Deciding;
using AfterHoursDecline.Graph;
using AfterHoursDecline.Running;
using AfterHoursDecline.Security;
using AfterHoursDecline.Settings;
using AfterHoursDecline.Tray;
using AfterHoursDecline.Tray.Windows;
using AfterHoursDecline.Window;
using Microsoft.Extensions.Logging;
using NodaTime;
using Constants = AfterHoursDecline.Constants;

const string Help = """
    Usage: after-hours-decline <command>

    Commands:
      run [--no-tray]          Check for new invites every poll interval until stopped. --no-tray leaves out the tray icon.
      once                     Check once and answer invites outside your working hours.
      dry-run                  Print the answers a run would send and send nothing.
      sign-in [--device-code]  Sign in and cache the token.
      settings                 Open the settings window.
    """;

var openedByDoubleClick = args.Length == 0 && ConsoleWindow.IsAloneInConsole();
if (openedByDoubleClick)
{
    ConsoleWindow.Release();
}
else if (args.Length == 0 || args[0] == Constants.HelpFlag)
{
    Console.WriteLine(Help);
    return Constants.ExitOk;
}

var command = openedByDoubleClick ? Constants.CommandSettings : args[0];
if (command is not (Constants.CommandRun or Constants.CommandOnce or Constants.CommandDryRun or Constants.CommandSignIn
    or Constants.CommandSettings))
{
    Console.Error.WriteLine($"Unknown command '{command}'.");
    Console.Error.WriteLine(Help);
    return Constants.ExitFailed;
}

if (CommandLine.UnknownArgument(args) is { } unknownArgument)
{
    Console.Error.WriteLine(unknownArgument);
    Console.Error.WriteLine(Help);
    return Constants.ExitFailed;
}

if (command == Constants.CommandSettings)
{
    return SettingsCommand.Run(args.Contains(Constants.SelfTestFlag), openedByDoubleClick, args.Contains(BackgroundConstants.HiddenFlag));
}

var deviceCodeSignIn = command == Constants.CommandSignIn && args.Contains(Constants.DeviceCodeFlag);
var hidden = command == Constants.CommandRun && args.Contains(BackgroundConstants.HiddenFlag);
var exePath = Environment.ProcessPath;
if (hidden && OperatingSystem.IsWindows() && exePath is not null && OwnExe.Name(exePath, AppContext.BaseDirectory) is not null)
{
    Directory.SetCurrentDirectory(Path.GetDirectoryName(exePath)!);
    HiddenLaunch.Start(exePath, CommandLine.RelaunchArguments(args));
    return Constants.ExitOk;
}
if (hidden)
{
    UnixSession.Detach();
}

var dataDir = EnvironmentPaths.DataDir(Environment.GetEnvironmentVariable);
using var loggerFactory = LoggerFactory.Create(b =>
{
    ConsoleLogging.AddTo(b);
    if (command is Constants.CommandRun or Constants.CommandOnce)
    {
        FileLog.AddTo(b, dataDir);
    }
});
var programLogger = loggerFactory.CreateLogger("AfterHoursDecline");
var tokenStores = new TokenStoreFactory(Environment.GetEnvironmentVariable, loggerFactory.CreateLogger<TokenStoreFactory>());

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
var commandEnded = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
using var consoleClose = OperatingSystem.IsWindows()
    ? PosixSignalRegistration.Create(PosixSignal.SIGHUP, ServiceRun.ConsoleCloseHandler(cts, wait => commandEnded.Task.Wait(wait)))
    : null;

try
{
    if (command == Constants.CommandRun)
    {
        using var serviceLock = RunLock.Acquire(dataDir, recordHolder: true);
        var settingsStatus = new SettingsErrorStatus(dataDir, SystemClock.Instance, programLogger);
        var checkNow = new CheckNow();
        var trayLogger = loggerFactory.CreateLogger(TrayConstants.LogCategory);
        Action? openSettings = OwnExe.Current() is not null
            ? new SettingsOpener(
                exePath!, Environment.CurrentDirectory, HiddenLaunch.Launch,
                OperatingSystem.IsWindows() ? WindowsTrayIcon.AllowAnyForeground : () => { }).Open
            : null;
        var controller = new TrayController(
            () => StatusFile.Read(dataDir), () => settingsStatus.Current, Environment.ProcessId, SystemClock.Instance, checkNow,
            openSettings, ServiceRun.StopAction(cts), trayLogger);
        var loop = new ServiceLoop(
            settings =>
            {
                var microsoft = NewSignIn(settings.Connection);
                var errors = microsoft.CheckEnvironment();
                return errors.Count > 0
                    ? throw new SettingsException(errors)
                    : new StatusReportingRunner(
                        CreateRunner(settings, microsoft, dataDir), dataDir, settings.PollMinutes, SystemClock.Instance,
                        programLogger, () => settingsStatus.Current);
            },
            SettingsLoader.Load,
            EnvironmentPaths.SettingsPath(Environment.GetEnvironmentVariable),
            programLogger,
            new PollWait(() => DateTime.UtcNow, (slice, token) => Task.Delay(slice, token), checkNow).WaitAsync,
            settingsStatus.Report,
            checkNow);
        return await ServiceRun.RunAsync(
            TrayHost.ForThisSystem(args.Contains(TrayConstants.NoTrayFlag), trayLogger), controller, loop.RunAsync, cts);
    }

    if (command == Constants.CommandSignIn)
    {
        var signInMicrosoft = NewSignIn(LoadSettingsForSignIn()?.Connection);
        var signInErrors = signInMicrosoft.CheckEnvironment();
        if (signInErrors.Count > 0)
        {
            PrintErrors(new SettingsException(signInErrors));
            return Constants.ExitSettings;
        }
        await signInMicrosoft.SignInAsync(deviceCodeSignIn, cts.Token);
        return Constants.ExitOk;
    }

    var settings = LoadSettings();
    if (settings is null)
    {
        var missing = NewSignIn(null).CheckEnvironment();
        if (missing.Count > 0)
        {
            PrintErrors(new SettingsException(missing));
        }
        return Constants.ExitSettings;
    }

    var microsoft = NewSignIn(settings.Connection);
    var microsoftErrors = microsoft.CheckEnvironment();
    if (microsoftErrors.Count > 0)
    {
        PrintErrors(new SettingsException(microsoftErrors));
        return Constants.ExitSettings;
    }

    using var runLock = command == Constants.CommandDryRun ? null : RunLock.Acquire(dataDir, recordHolder: false);
    var runner = CreateRunner(settings, microsoft, dataDir);
    var dryRun = command == Constants.CommandDryRun;
    var reporter = new StatusReporter(dataDir, settings.PollMinutes, SystemClock.Instance, programLogger);
    RunResult result;
    try
    {
        result = await runner.RunOnceAsync(dryRun, cts.Token);
    }
    catch (Exception ex) when (!dryRun && !cts.IsCancellationRequested)
    {
        reporter.ReportFailure(ex);
        throw;
    }
    if (!dryRun)
    {
        reporter.Report(result);
    }
    return result.ExitCode;
}
catch (OperationCanceledException) when (cts.IsCancellationRequested)
{
    return ExitCodes.Cancelled(command);
}
catch (SettingsException ex)
{
    PrintErrors(ex);
    return Constants.ExitSettings;
}
catch (Exception ex)
{
    programLogger.LogError("Command failed: {Reason}", ErrorText.Describe(ex));
    return Constants.ExitFailed;
}
finally
{
    commandEnded.TrySetResult();
}

IRunner CreateRunner(DeclineSettings settings, MicrosoftSignIn signIn, string dataDir)
{
    var client = new GraphClient(GraphClient.CreateHttpClient(signIn.CreateTokenProvider()));
    var mailbox = new GraphMailbox(client, signIn.ReadAccountIdAsync, loggerFactory.CreateLogger<GraphMailbox>());
    return new DeclineRunner(
        mailbox,
        new InviteDecider(settings),
        settings,
        new FirstRunMarker(dataDir),
        SystemClock.Instance,
        Console.Out,
        loggerFactory.CreateLogger<DeclineRunner>());
}

DeclineSettings? LoadSettings()
{
    try
    {
        var settingsPath = EnvironmentPaths.SettingsPath(Environment.GetEnvironmentVariable);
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

MicrosoftSignIn NewSignIn(ConnectionSettings? connection) =>
    new(loggerFactory.CreateLogger<MicrosoftSignIn>(),
        EffectiveEnvironment.Create(Environment.GetEnvironmentVariable, connection),
        tokenStores);

DeclineSettings? LoadSettingsForSignIn()
{
    var settingsPath = EnvironmentPaths.SettingsPath(Environment.GetEnvironmentVariable);
    if (!File.Exists(settingsPath))
    {
        return null;
    }
    try
    {
        return SettingsLoader.Load(settingsPath);
    }
    catch (SettingsException ex)
    {
        Console.Error.WriteLine(Constants.SettingsIgnoredWarning);
        PrintErrors(ex);
        return null;
    }
}
