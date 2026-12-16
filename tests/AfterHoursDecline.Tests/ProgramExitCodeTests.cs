using System.Diagnostics;
using System.Security.Cryptography;
using AfterHoursDecline.Running;

namespace AfterHoursDecline.Tests;

public sealed class ProgramExitCodeTests : IDisposable
{
    private readonly string _workDir = Path.Combine(Path.GetTempPath(), "ahd-program-tests", Guid.NewGuid().ToString("N"));

    public ProgramExitCodeTests()
    {
        Directory.CreateDirectory(_workDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_workDir))
        {
            Directory.Delete(_workDir, true);
        }
    }

    private string DataDir => Path.Combine(_workDir, "data");

    private Dictionary<string, string> ValidEnvironment(string? settingsPath = null) => new()
    {
        [Constants.EncryptionKeyEnv] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(Constants.EncryptionKeyBytes)),
        [Constants.MsClientIdEnv] = "00000000-0000-0000-0000-000000000000",
        [Constants.MsTenantEnv] = Constants.DefaultMsTenant,
        [Constants.SettingsPathEnv] = settingsPath ?? Path.Combine(AppContext.BaseDirectory, "settings.example.yaml"),
        [Constants.DataDirEnv] = DataDir
    };

    private sealed record ProcessResult(int ExitCode, string Stdout, string Stderr);

    private async Task<ProcessResult> RunAppAsync(IReadOnlyDictionary<string, string> environment, params string[] args)
    {
        var info = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            WorkingDirectory = _workDir,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        info.ArgumentList.Add(Path.Combine(AppContext.BaseDirectory, "after-hours-decline.dll"));
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }
        RemoveOwnVariables(info.Environment);
        foreach (var (name, value) in environment)
        {
            info.Environment[name] = value;
        }

        using var process = Process.Start(info)!;
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(true);
            throw;
        }
        return new ProcessResult(process.ExitCode, await stdout, await stderr);
    }

    // Removes every variable whose name starts with AHD_, in any case.
    private static void RemoveOwnVariables(IDictionary<string, string?> environment)
    {
        foreach (var name in environment.Keys
            .Where(n => n.StartsWith(BackgroundConstants.VariablePrefix, StringComparison.OrdinalIgnoreCase))
            .ToList())
        {
            environment.Remove(name);
        }
    }

    [Fact]
    public void RemoveOwnVariables_RemovesEveryAhdVariable()
    {
        var environment = new Dictionary<string, string?>
        {
            ["AHD_TOKEN_PROTECTION"] = "key",
            ["ahd_debug"] = "1",
            [Constants.EncryptionKeyEnv] = "secret",
            ["PATH"] = "/bin"
        };

        RemoveOwnVariables(environment);

        Assert.Equal(["PATH"], environment.Keys);
    }

    [Fact]
    public async Task NoArguments_PrintsHelpAndExitsZero()
    {
        var result = await RunAppAsync(new Dictionary<string, string>());

        Assert.Equal(Constants.ExitOk, result.ExitCode);
        Assert.Contains("Usage:", result.Stdout);
    }

    [Fact]
    public async Task UnknownCommand_ExitsOne()
    {
        var result = await RunAppAsync(new Dictionary<string, string>(), "decline-everything");

        Assert.Equal(Constants.ExitFailed, result.ExitCode);
    }

    [Fact]
    public async Task MissingEnvironment_ExitsTwo()
    {
        var result = await RunAppAsync(new Dictionary<string, string>(), Constants.CommandDryRun);

        Assert.Equal(Constants.ExitSettings, result.ExitCode);
        Assert.Contains(Constants.MsClientIdEnv, result.Stderr);
    }

    [Theory]
    [InlineData(Constants.CommandOnce)]
    [InlineData(Constants.CommandRun)]
    [InlineData(Constants.CommandSignIn)]
    public async Task DataFolderIsAFile_NamesTheFolderAndExitsTwo(string command)
    {
        File.WriteAllText(DataDir, "not a folder");

        var result = await RunAppAsync(ValidEnvironment(), command);

        Assert.Equal(Constants.ExitSettings, result.ExitCode);
        Assert.Contains(DataDir, result.Stderr);
        Assert.Contains(Constants.DataDirEnv, result.Stderr);
        Assert.DoesNotContain("SettingsException", result.Stderr);
    }

    [Fact]
    public async Task InvalidSettings_ExitsTwo()
    {
        var settingsPath = Path.Combine(_workDir, "settings.yaml");
        File.WriteAllText(settingsPath, "horizonDays: 0\n");

        var result = await RunAppAsync(ValidEnvironment(settingsPath), Constants.CommandDryRun);

        Assert.Equal(Constants.ExitSettings, result.ExitCode);
        Assert.Contains("horizonDays", result.Stderr);
    }

    [Theory]
    [InlineData(Constants.CommandOnce, "--dry-run")]
    [InlineData(Constants.CommandRun, "--dry-run")]
    [InlineData(Constants.CommandDryRun, "extra")]
    [InlineData(Constants.CommandSignIn, "--other")]
    [InlineData(Constants.CommandSignIn, Constants.DeviceCodeFlag, Constants.DeviceCodeFlag)]
    public async Task ExtraArgument_PrintsUsageAndExitsOne(params string[] args)
    {
        var result = await RunAppAsync(new Dictionary<string, string>(), args);

        Assert.Equal(Constants.ExitFailed, result.ExitCode);
        Assert.Contains("Unexpected argument", result.Stderr);
        Assert.Contains("Usage:", result.Stderr);
    }

    [Fact]
    public async Task SignInWithDeviceCode_IsAccepted()
    {
        var result = await RunAppAsync(new Dictionary<string, string>(), Constants.CommandSignIn, Constants.DeviceCodeFlag);

        Assert.Equal(Constants.ExitSettings, result.ExitCode);
        Assert.DoesNotContain("Unexpected argument", result.Stderr);
        Assert.Contains(Constants.MsClientIdEnv, result.Stderr);
    }

    [Fact]
    public async Task SecondCopyOfOnce_ExitsOneBeforeReadingAnything()
    {
        using var held = RunLock.Acquire(DataDir, true);

        var result = await RunAppAsync(ValidEnvironment(), Constants.CommandOnce);

        Assert.Equal(Constants.ExitFailed, result.ExitCode);
        Assert.Contains("already running", result.Stderr);
        Assert.DoesNotContain("Reading working hours", result.Stderr);
    }

    [Fact]
    public async Task DryRun_WhileTheServiceHoldsTheLock_StillRuns()
    {
        using var held = RunLock.Acquire(DataDir, true);

        var result = await RunAppAsync(ValidEnvironment(), Constants.CommandDryRun);

        Assert.DoesNotContain("already running", result.Stderr);
        Assert.Contains("Reading working hours", result.Stderr);
        Assert.Contains(Constants.CommandSignIn, result.Stderr);
    }

    [Theory]
    [InlineData(Constants.CommandOnce, Constants.ExitFailed)]
    [InlineData(Constants.CommandDryRun, Constants.ExitFailed)]
    [InlineData(Constants.CommandRun, Constants.ExitOk)]
    public void Cancelled_OnceAndDryRunExitOne_RunExitsZero(string command, int exitCode)
    {
        Assert.Equal(exitCode, ExitCodes.Cancelled(command));
    }

    [Fact]
    public async Task DryRun_WritesNoStatus()
    {
        await RunAppAsync(ValidEnvironment(), Constants.CommandDryRun);

        Assert.Null(StatusFile.Read(DataDir));
        Assert.False(File.Exists(Path.Combine(DataDir, Constants.LogFileName)));
    }

    [Fact]
    public async Task OnceWithoutSignIn_WritesStatusAndLogFile()
    {
        var result = await RunAppAsync(ValidEnvironment(), Constants.CommandOnce);

        Assert.Equal(Constants.ExitFailed, result.ExitCode);
        var status = StatusFile.Read(DataDir)!;
        Assert.False(status.Ok);
        Assert.Equal("missing", status.SignIn);
        Assert.Equal(Constants.NoSavedSignInMessage, status.Error);
        Assert.Contains(Constants.CommandSignIn, File.ReadAllText(Path.Combine(DataDir, Constants.LogFileName)));
    }

    [Fact]
    public async Task DryRunWithoutSignIn_SkipsTheRunAndExitsOne()
    {
        var result = await RunAppAsync(ValidEnvironment(), Constants.CommandDryRun);

        Assert.Equal(Constants.ExitFailed, result.ExitCode);
        Assert.Contains(Constants.CommandSignIn, result.Stderr);
        Assert.Equal(string.Empty, result.Stdout.Trim());
        Assert.False(File.Exists(Path.Combine(DataDir, Constants.FirstRunFileName)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task BlankDataDirAndSettings_UseTheDefaults(string blank)
    {
        File.Copy(Path.Combine(AppContext.BaseDirectory, "settings.example.yaml"), Path.Combine(_workDir, "settings.yaml"));
        var environment = ValidEnvironment();
        environment[Constants.SettingsPathEnv] = blank;
        environment[Constants.DataDirEnv] = blank;

        var result = await RunAppAsync(environment, Constants.CommandOnce);

        Assert.DoesNotContain(nameof(ArgumentException), result.Stderr);
        Assert.Contains("Reading working hours", result.Stderr);
        Assert.Contains(Constants.CommandSignIn, result.Stderr);
        Assert.True(Directory.Exists(Path.Combine(_workDir, "data")));
    }
}
