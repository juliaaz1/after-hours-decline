using AfterHoursDecline.Hours;
using AfterHoursDecline.Running;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using NodaTime.Testing;

namespace AfterHoursDecline.Tests;

public sealed class StatusFileTests : IDisposable
{
    private const string Token = "eyJ0b2tlbi1zZWNyZXQ";
    private const string CapSentence = "This run would send 3 answers, more than maxResponsesPerRun (2), so it sent none.";

    private static readonly DateTimeZone Pacific = DateTimeZoneProviders.Tzdb["America/Los_Angeles"];

    private static readonly WorkingHours Hours = new(
        new HashSet<IsoDayOfWeek> { IsoDayOfWeek.Friday, IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday },
        new LocalTime(8, 0),
        new LocalTime(17, 30),
        Pacific);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ahd-status-" + Guid.NewGuid().ToString("N"));
    private readonly FakeClock _clock = new(Instant.FromUtc(2026, 12, 10, 15, 30));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private StatusReportingRunner Reporting(IServiceRunner inner, ILogger? logger = null, string? dir = null) =>
        new(inner, dir ?? _dir, 4, _clock, logger ?? NullLogger.Instance);

    [Fact]
    public async Task Status_AfterRun_HasCountsAndHours()
    {
        var runner = Reporting(new StubRunner(new RunResult(2, 1, 3, false, 4, Hours: Hours)));

        await runner.RunPollAsync(CancellationToken.None);

        var expectedHours = new StatusHours("2026-12-10T15:30:00Z", ["Monday", "Tuesday", "Friday"], "08:00", "17:30", "America/Los_Angeles");
        var status = StatusFile.Read(_dir)!;
        Assert.Equal(
            new RunStatus("2026-12-10T15:30:00Z", false, 2, 1, 4, 3, null, 4, Environment.ProcessId, WorkingHours: expectedHours),
            status with { WorkingHours = status.WorkingHours! with { Days = expectedHours.Days } });
        Assert.Equal(expectedHours.Days, status.WorkingHours!.Days);
    }

    [Fact]
    public async Task Status_CleanRun_IsOk()
    {
        await Reporting(new StubRunner(new RunResult(1, 0, 0, false, Hours: Hours))).RunPollAsync(CancellationToken.None);

        var status = StatusFile.Read(_dir)!;
        Assert.True(status.Ok);
        Assert.Null(status.Error);
        Assert.Null(status.SignIn);
    }

    [Fact]
    public async Task Status_SkippedForCap_HasCapSentence()
    {
        var runner = Reporting(new StubRunner(new RunResult(0, 0, 0, true, Problem: CapSentence, Hours: Hours)));

        await runner.RunPollAsync(CancellationToken.None);

        var status = StatusFile.Read(_dir)!;
        Assert.False(status.Ok);
        Assert.Equal(CapSentence, status.Error);
    }

    [Fact]
    public async Task Status_SignInExpired_HasSignInExpired()
    {
        var failure = new DeclineConfigurationException(Constants.SignInExpiredMessage, SignInFailure.Expired);
        var runner = Reporting(new StubRunner(failure));

        await Assert.ThrowsAsync<DeclineConfigurationException>(() => runner.RunPollAsync(CancellationToken.None));

        var status = StatusFile.Read(_dir)!;
        Assert.False(status.Ok);
        Assert.Equal("expired", status.SignIn);
        Assert.Equal(Constants.SignInExpiredMessage, status.Error);
    }

    [Fact]
    public async Task Status_SkippedRunWithSignIn_HasSignIn()
    {
        var runner = Reporting(new StubRunner(new RunResult(0, 0, 0, true, Problem: "x", SignIn: SignInFailure.Mismatch)));

        await runner.RunPollAsync(CancellationToken.None);

        Assert.Equal("mismatch", StatusFile.Read(_dir)!.SignIn);
    }

    [Fact]
    public async Task Status_NeverHoldsSecrets()
    {
        var error = new HttpRequestException(
            $"Bearer {Token} Secret board meeting boss@example.com", null, System.Net.HttpStatusCode.Unauthorized);
        var runner = Reporting(new StubRunner(new InvalidOperationException($"Bearer {Token} Secret board meeting boss@example.com")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => runner.RunPollAsync(CancellationToken.None));
        var first = File.ReadAllText(Path.Combine(_dir, Constants.StatusFileName));
        await Assert.ThrowsAsync<HttpRequestException>(() => Reporting(new StubRunner(error)).RunPollAsync(CancellationToken.None));
        var second = File.ReadAllText(Path.Combine(_dir, Constants.StatusFileName));

        foreach (var text in new[] { first, second })
        {
            Assert.DoesNotContain(Token, text);
            Assert.DoesNotContain("Secret board meeting", text);
            Assert.DoesNotContain("boss@example.com", text);
        }
        Assert.Equal(nameof(InvalidOperationException), JsonError(first));
    }

    [Fact]
    public async Task Status_UnwritableFolder_LogsWarning_RunContinues()
    {
        var blocker = Path.Combine(Path.GetTempPath(), "ahd-status-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(blocker, "a file where the data folder should be");
        try
        {
            var logger = new CapturingLogger<StatusFileTests>();
            var runner = Reporting(new StubRunner(new RunResult(1, 0, 0, false)), logger, blocker);

            var result = await runner.RunPollAsync(CancellationToken.None);

            Assert.Equal(1, result.Declined);
            Assert.Single(logger.Warnings);
            Assert.Null(StatusFile.Read(blocker));
        }
        finally
        {
            File.Delete(blocker);
        }
    }

    [Fact]
    public async Task Status_FailedCheck_KeepsLastWorkingHours()
    {
        var runner = Reporting(new SequenceRunner(new RunResult(1, 0, 0, false, Hours: Hours), new RunResult(0, 0, 0, true, Problem: "x")));

        await runner.RunPollAsync(CancellationToken.None);
        var good = StatusFile.Read(_dir)!;
        _clock.Advance(Duration.FromMinutes(5));
        await runner.RunPollAsync(CancellationToken.None);
        var skipped = StatusFile.Read(_dir)!;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Reporting(new StubRunner(new InvalidOperationException())).RunPollAsync(CancellationToken.None));
        var thrown = StatusFile.Read(_dir)!;

        Assert.NotNull(good.WorkingHours);
        Assert.Equal("2026-12-10T15:30:00Z", skipped.WorkingHours!.ReadAtUtc);
        Assert.Equal("2026-12-10T15:35:00Z", skipped.LastCheckUtc);
        Assert.Equal(good.WorkingHours.Days, skipped.WorkingHours.Days);
        Assert.Equal(good.WorkingHours, thrown.WorkingHours! with { Days = good.WorkingHours.Days });
    }

    [Fact]
    public async Task Status_NewHoursRead_ReplaceTheOldOnes()
    {
        var runner = Reporting(new SequenceRunner(
            new RunResult(0, 0, 0, false, Hours: Hours),
            new RunResult(0, 0, 0, false, Hours: Hours with { End = new LocalTime(18, 0) })));

        await runner.RunPollAsync(CancellationToken.None);
        _clock.Advance(Duration.FromMinutes(5));
        await runner.RunPollAsync(CancellationToken.None);

        var hours = StatusFile.Read(_dir)!.WorkingHours!;
        Assert.Equal("18:00", hours.End);
        Assert.Equal("2026-12-10T15:35:00Z", hours.ReadAtUtc);
    }

    [Fact]
    public void Status_SettingsError_IsKeptUntilFixed()
    {
        var last = new RunStatus("2026-12-09T08:00:00Z", true, 3, 1, 2, 0, null, 5, 99);
        StatusFile.Write(_dir, last, NullLogger.Instance);
        var settings = new SettingsErrorStatus(_dir, _clock, NullLogger.Instance);

        settings.Report("timeZone is required.");
        var failed = StatusFile.Read(_dir)!;
        _clock.Advance(Duration.FromMinutes(1));
        settings.Report("timeZone is required.");
        var stillFailed = StatusFile.Read(_dir)!;
        settings.Report(null);
        var cleared = StatusFile.Read(_dir)!;

        Assert.Equal(last with { SettingsError = "timeZone is required.", SettingsErrorUtc = "2026-12-10T15:30:00Z" }, failed);
        Assert.Equal("2026-12-10T15:30:00Z", stillFailed.SettingsErrorUtc);
        Assert.Equal(new SettingsProblem("timeZone is required.", "2026-12-10T15:30:00Z"), new SettingsProblem(failed.SettingsError!, failed.SettingsErrorUtc!));
        Assert.Equal(last, cleared);
        Assert.Null(settings.Current);
    }

    [Fact]
    public async Task Status_SettingsError_IsKeptInEachCheckStatus()
    {
        var settings = new SettingsErrorStatus(_dir, _clock, NullLogger.Instance);
        settings.Report("timeZone is required.");
        var runner = new StatusReportingRunner(
            new StubRunner(new RunResult(1, 0, 0, false)), _dir, 4, _clock, NullLogger.Instance, () => settings.Current);

        await runner.RunPollAsync(CancellationToken.None);

        var status = StatusFile.Read(_dir)!;
        Assert.True(status.Ok);
        Assert.Equal(1, status.Declined);
        Assert.Equal("timeZone is required.", status.SettingsError);
        Assert.Equal("2026-12-10T15:30:00Z", status.SettingsErrorUtc);
    }

    [Fact]
    public void Status_SettingsError_NoStatusYet_WritesANewFailedStatus()
    {
        new SettingsErrorStatus(_dir, _clock, NullLogger.Instance).Report("timeZone is required.");

        var status = StatusFile.Read(_dir)!;
        Assert.False(status.Ok);
        Assert.Equal("timeZone is required.", status.SettingsError);
        Assert.Null(status.Error);
    }

    [Fact]
    public void Read_MissingOrBrokenFile_GivesNull()
    {
        Assert.Null(StatusFile.Read(_dir));
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, Constants.StatusFileName), "{ not json");

        Assert.Null(StatusFile.Read(_dir));
    }

    [Fact]
    public async Task Status_FileIsCamelCaseJson()
    {
        await Reporting(new StubRunner(new RunResult(1, 0, 0, false, Hours: Hours))).RunPollAsync(CancellationToken.None);

        var text = File.ReadAllText(Path.Combine(_dir, "status.json"));
        Assert.Contains("\"lastCheckUtc\"", text);
        Assert.Contains("\"workingHours\"", text);
        Assert.Contains("\"readAtUtc\"", text);
    }

    private static string? JsonError(string text) =>
        System.Text.Json.JsonDocument.Parse(text).RootElement.GetProperty("error").GetString();

    private sealed class StubRunner : IServiceRunner
    {
        private readonly RunResult? _result;
        private readonly Exception? _error;

        public StubRunner(RunResult result) => _result = result;

        public StubRunner(Exception error) => _error = error;

        public Task<RunResult> RunPollAsync(CancellationToken ct) =>
            _error is not null ? throw _error : Task.FromResult(_result!);
    }

    private sealed class SequenceRunner(params RunResult[] results) : IServiceRunner
    {
        private int _next;

        public Task<RunResult> RunPollAsync(CancellationToken ct) => Task.FromResult(results[_next++]);
    }
}
