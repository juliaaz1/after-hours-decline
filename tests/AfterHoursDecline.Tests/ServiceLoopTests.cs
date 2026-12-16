using AfterHoursDecline.Deciding;
using AfterHoursDecline.Hours;
using AfterHoursDecline.Running;
using AfterHoursDecline.Settings;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;
using NodaTime.Testing;

namespace AfterHoursDecline.Tests;

public sealed class ServiceLoopTests : IDisposable
{
    private const string MissingAppId = "Environment variable AHD_MS_CLIENT_ID is not set.";

    private static readonly DateTimeZone Pacific = DateTimeZoneProviders.Tzdb["America/Los_Angeles"];
    private static readonly Instant MarkerTime = Instant.FromUtc(2026, 12, 1, 0, 0);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ahd-loop-tests", Guid.NewGuid().ToString("N"));
    private readonly string _path;
    private int _stamp;

    public ServiceLoopTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "settings.yaml");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private static string Yaml(int poll, int maxResponses = 20) => $"""
        pollMinutes: {poll}
        maxResponsesPerRun: {maxResponses}
        """;

    private void WriteSettings(string text)
    {
        File.WriteAllText(_path, text);
        File.SetLastWriteTimeUtc(_path, new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(++_stamp));
    }

    private sealed class CountingRunner(Action<DeclineSettings> ran, DeclineSettings settings) : IServiceRunner
    {
        public Task<RunResult> RunPollAsync(CancellationToken ct)
        {
            ran(settings);
            return Task.FromResult(new RunResult(0, 0, 0, false));
        }
    }

    private sealed class ThrowingRunner : IServiceRunner
    {
        public Task<RunResult> RunPollAsync(CancellationToken ct) => throw new InvalidOperationException("secret title Dentist");
    }

    private sealed class WaitingRunner(Func<Task> whilePolling) : IServiceRunner
    {
        public async Task<RunResult> RunPollAsync(CancellationToken ct)
        {
            await whilePolling();
            return new RunResult(0, 0, 0, false);
        }
    }

    // Stops the loop with a cancellation after stopAfter waits. between runs after each wait that doesn't stop it.
    private sealed class Delays(Action<int>? between = null, int stopAfter = 2)
    {
        public List<TimeSpan> Seen { get; } = [];

        public Task Delay(TimeSpan span, CancellationToken ct)
        {
            Seen.Add(span);
            if (Seen.Count >= stopAfter)
            {
                throw new OperationCanceledException();
            }
            between?.Invoke(Seen.Count);
            return Task.CompletedTask;
        }
    }

    private static async Task RunUntilStopped(ServiceLoop loop)
    {
        try
        {
            await loop.RunAsync(CancellationToken.None);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private ServiceLoop Loop(
        Func<DeclineSettings, IServiceRunner> build, Func<TimeSpan, CancellationToken, Task> delay, ILogger? logger = null,
        Action<string?>? report = null) =>
        new(build, SettingsLoader.Load, _path, logger ?? NullLogger.Instance, delay, report);

    private static TimeSpan Minutes(int minutes) => TimeSpan.FromMinutes(minutes);

    [Fact]
    public async Task Start_BadSettings_RetriesEveryMinute_ThenRuns()
    {
        WriteSettings("pollMinutes: 0\n");
        var logger = new CapturingLogger<ServiceLoopTests>();
        var reports = new List<string?>();
        var polls = new List<DeclineSettings>();
        var delays = new Delays(n => { if (n == 2) { WriteSettings(Yaml(7)); } }, stopAfter: 4);

        await RunUntilStopped(Loop(s => new CountingRunner(polls.Add, s), delays.Delay, logger, reports.Add));

        Assert.Equal([Minutes(1), Minutes(1), Minutes(7), Minutes(7)], delays.Seen);
        Assert.Equal(3, reports.Count);
        Assert.Contains(SettingNames.PollMinutes, reports[0]);
        Assert.Equal(reports[0], reports[1]);
        Assert.Null(reports[2]);
        Assert.Equal(2, polls.Count);
        var failed = Assert.Single(logger.Errors);
        Assert.StartsWith("After-hours decline could not start. Trying again in 1 min: ", failed);
        Assert.Contains(SettingNames.PollMinutes, failed);
    }

    [Fact]
    public async Task Start_MissingSettingsFile_RetriesThenRuns()
    {
        var polls = new List<DeclineSettings>();
        var delays = new Delays(n => { if (n == 1) { WriteSettings(Yaml(3)); } }, stopAfter: 3);

        await RunUntilStopped(Loop(s => new CountingRunner(polls.Add, s), delays.Delay));

        Assert.Equal([Minutes(1), Minutes(3), Minutes(3)], delays.Seen);
        Assert.Equal(2, polls.Count);
    }

    [Fact]
    public async Task Start_MissingAppId_RetriesThenRuns()
    {
        WriteSettings(Yaml(4));
        var logger = new CapturingLogger<ServiceLoopTests>();
        var reports = new List<string?>();
        var appIdSet = false;
        var polls = new List<DeclineSettings>();
        var delays = new Delays(n => { if (n == 2) { appIdSet = true; } }, stopAfter: 4);

        await RunUntilStopped(Loop(
            s => appIdSet ? new CountingRunner(polls.Add, s) : throw new DeclineConfigurationException(MissingAppId),
            delays.Delay, logger, reports.Add));

        Assert.Equal([Minutes(1), Minutes(1), Minutes(4), Minutes(4)], delays.Seen);
        Assert.Equal([MissingAppId, MissingAppId, null], reports);
        Assert.Equal(2, polls.Count);
        Assert.Single(logger.Errors);
    }

    [Fact]
    public async Task Start_UnusableProtectedStorage_RetriesThenRuns()
    {
        WriteSettings(Yaml(4));
        var builds = 0;
        var polls = new List<DeclineSettings>();
        var delays = new Delays(stopAfter: 2);

        await RunUntilStopped(Loop(
            s => ++builds == 1 ? throw new SettingsException(["Protected storage is unusable.", "Set a key."]) : new CountingRunner(polls.Add, s),
            delays.Delay));

        Assert.Equal(2, builds);
        Assert.Single(polls);
    }

    [Fact]
    public async Task Reload_ChangedFile_UsesNewSettings()
    {
        WriteSettings(Yaml(2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        var polls = new List<DeclineSettings>();
        var delays = new Delays(n => { if (n == 1) { WriteSettings(Yaml(2, maxResponses: 9)); } }, stopAfter: 3);

        await RunUntilStopped(Loop(s => new CountingRunner(polls.Add, s), delays.Delay, logger));

        Assert.Equal([20, 9, 9], polls.Select(p => p.MaxResponsesPerRun));
        Assert.Single(logger.Information, m => m == "Settings reloaded");
    }

    [Fact]
    public async Task Reload_UnchangedFile_DoesNotReload()
    {
        WriteSettings(Yaml(2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        var builds = 0;

        await RunUntilStopped(Loop(
            s => { builds++; return new CountingRunner(_ => { }, s); }, new Delays(stopAfter: 3).Delay, logger));

        Assert.Equal(1, builds);
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Settings reloaded"));
    }

    [Fact]
    public async Task Reload_InvalidFile_KeepsOldRunner_LogsOnce()
    {
        WriteSettings(Yaml(2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        var reports = new List<string?>();
        var polls = new List<DeclineSettings>();
        var delays = new Delays(n => { if (n == 1) { WriteSettings("horizonDays: 0\n"); } }, stopAfter: 4);

        await RunUntilStopped(Loop(s => new CountingRunner(polls.Add, s), delays.Delay, logger, reports.Add));

        Assert.Equal(4, polls.Count);
        Assert.All(polls, p => Assert.Equal(20, p.MaxResponsesPerRun));
        Assert.Single(logger.Errors, m => m.Contains(SettingNames.HorizonDays));
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Settings reloaded"));
        Assert.Contains(reports, r => r is not null && r.Contains(SettingNames.HorizonDays));
    }

    [Fact]
    public async Task Reload_ReadFailed_RetriesNextPoll_NotReported()
    {
        WriteSettings(Yaml(2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        var reports = new List<string?>();
        var loads = 0;
        DeclineSettings Load(string path)
        {
            if (++loads == 2)
            {
                throw new SettingsException(["Cannot read settings file: busy"], readFailed: true);
            }
            return SettingsLoader.Load(path);
        }
        var delays = new Delays(n => { if (n == 1) { WriteSettings(Yaml(7)); } }, stopAfter: 3);
        var loop = new ServiceLoop(s => new CountingRunner(_ => { }, s), Load, _path, logger, delays.Delay, reports.Add);

        await RunUntilStopped(loop);

        Assert.Equal(3, loads);
        Assert.Single(logger.Errors, m => m.Contains("busy"));
        Assert.Single(logger.Information, m => m == "Settings reloaded");
        Assert.All(reports, r => Assert.Null(r));
        Assert.Equal([Minutes(2), Minutes(2), Minutes(7)], delays.Seen);
    }

    [Fact]
    public async Task Reload_MissingFile_RetriesNextPoll_NotReported()
    {
        WriteSettings(Yaml(2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        var reports = new List<string?>();
        var delays = new Delays(n => { if (n == 1) { File.Delete(_path); } else { WriteSettings(Yaml(7)); } }, stopAfter: 3);

        await RunUntilStopped(Loop(s => new CountingRunner(_ => { }, s), delays.Delay, logger, reports.Add));

        Assert.All(reports, r => Assert.Null(r));
        Assert.Single(logger.Information, m => m == "Settings reloaded");
        Assert.Equal([Minutes(2), Minutes(2), Minutes(7)], delays.Seen);
        Assert.Single(logger.Errors, m => m.Contains("Cannot read settings file"));
    }

    [Fact]
    public async Task Reload_InvalidThenFixed_ReloadsAfterFix()
    {
        WriteSettings(Yaml(2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        var reports = new List<string?>();
        var delays = new Delays(n => WriteSettings(n == 1 ? "horizonDays: 0\n" : Yaml(7)), stopAfter: 3);

        await RunUntilStopped(Loop(s => new CountingRunner(_ => { }, s), delays.Delay, logger, reports.Add));

        Assert.Single(logger.Information, m => m == "Settings reloaded");
        Assert.Equal([Minutes(2), Minutes(2), Minutes(7)], delays.Seen);
        Assert.Null(reports[^1]);
    }

    [SymlinkFact]
    public async Task Reload_ThroughSymbolicLink_IsNoticed()
    {
        var real = Path.Combine(_dir, "real.yaml");
        File.WriteAllText(real, Yaml(2));
        File.SetLastWriteTimeUtc(real, new DateTime(2026, 12, 1, 0, 0, 1, DateTimeKind.Utc));
        File.CreateSymbolicLink(_path, real);
        var logger = new CapturingLogger<ServiceLoopTests>();
        var delays = new Delays(n =>
        {
            File.WriteAllText(real, Yaml(9));
            File.SetLastWriteTimeUtc(real, new DateTime(2026, 12, 1, 0, 0, 2, DateTimeKind.Utc));
        }, stopAfter: 3);

        await RunUntilStopped(Loop(s => new CountingRunner(_ => { }, s), delays.Delay, logger));

        Assert.Equal([Minutes(2), Minutes(9), Minutes(9)], delays.Seen);
        Assert.Single(logger.Information, m => m == "Settings reloaded");
    }

    [Fact]
    public void LastWriteOf_MissingFile_IsZero()
    {
        Assert.Equal(0, SettingsFile.LastWriteOf(_path));
    }

    [Fact]
    public async Task Reload_NewPollMinutes_UsedForNextWait()
    {
        WriteSettings(Yaml(2));
        var delays = new Delays(_ => WriteSettings(Yaml(9)), stopAfter: 3);

        await RunUntilStopped(Loop(s => new CountingRunner(_ => { }, s), delays.Delay));

        Assert.Equal([Minutes(2), Minutes(9), Minutes(9)], delays.Seen);
    }

    [Fact]
    public async Task Reload_BuildFails_RetriesEachPoll_AndPicksUpALaterFixWithoutASave()
    {
        WriteSettings(Yaml(2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        var appIdSet = true;
        var delays = new Delays(n =>
        {
            if (n == 1)
            {
                WriteSettings(Yaml(7));
                appIdSet = false;
            }
            else if (n == 3)
            {
                appIdSet = true;
            }
        }, stopAfter: 5);

        await RunUntilStopped(Loop(
            s => appIdSet ? new CountingRunner(_ => { }, s) : throw new DeclineConfigurationException(MissingAppId),
            delays.Delay, logger));

        Assert.Equal([Minutes(2), Minutes(2), Minutes(2), Minutes(7), Minutes(7)], delays.Seen);
        Assert.Single(logger.Errors, m => m.Contains("AHD_MS_CLIENT_ID"));
        Assert.Single(logger.Information, m => m == "Settings reloaded");
    }

    [Fact]
    public async Task Reload_NeverDuringAPoll()
    {
        WriteSettings(Yaml(2));
        var builds = 0;
        var buildsSeenDuringPoll = new List<int>();
        var delays = new Delays(stopAfter: 3);
        var polling = 0;

        await RunUntilStopped(Loop(
            _ =>
            {
                builds++;
                return new WaitingRunner(async () =>
                {
                    if (++polling == 1)
                    {
                        WriteSettings(Yaml(2, maxResponses: 9));
                    }
                    await Task.Yield();
                    buildsSeenDuringPoll.Add(builds);
                });
            },
            delays.Delay));

        Assert.Equal([1, 2, 2], buildsSeenDuringPoll);
    }

    [Fact]
    public async Task Poll_Throws_LogsAndContinues()
    {
        WriteSettings(Yaml(2));
        var logger = new CapturingLogger<ServiceLoopTests>();
        var delays = new Delays(stopAfter: 3);

        await RunUntilStopped(Loop(_ => new ThrowingRunner(), delays.Delay, logger));

        Assert.Equal(3, delays.Seen.Count);
        Assert.Equal(3, logger.Errors.Count(m => m == "Run failed: InvalidOperationException"));
        Assert.DoesNotContain(logger.Messages, m => m.Contains("Dentist"));
    }

    [Fact]
    public async Task Cancel_DuringWait_Returns()
    {
        WriteSettings(Yaml(2));
        using var cts = new CancellationTokenSource();
        var polls = 0;
        var loop = Loop(
            s => new CountingRunner(_ => polls++, s),
            (span, ct) =>
            {
                cts.Cancel();
                ct.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            });

        await loop.RunAsync(cts.Token);

        Assert.Equal(1, polls);
    }

    [Fact]
    public async Task Cancel_DuringStartWait_Returns()
    {
        using var cts = new CancellationTokenSource();
        var loop = Loop(
            s => new CountingRunner(_ => { }, s),
            (span, ct) =>
            {
                cts.Cancel();
                ct.ThrowIfCancellationRequested();
                return Task.CompletedTask;
            });

        await loop.RunAsync(cts.Token);
    }

    private DeclineRunner RealRunner(DeclineSettings settings, FakeMailbox mailbox, ILogger<DeclineRunner> logger) =>
        new(mailbox, new InviteDecider(settings), settings, new FirstRunMarker(_dir), new FakeClock(MarkerTime), new StringWriter(), logger);

    private static WorkingHours MondayToFriday() => new(
        new HashSet<IsoDayOfWeek>
        {
            IsoDayOfWeek.Monday, IsoDayOfWeek.Tuesday, IsoDayOfWeek.Wednesday, IsoDayOfWeek.Thursday, IsoDayOfWeek.Friday
        },
        new LocalTime(8, 0),
        new LocalTime(17, 0),
        Pacific);

    [Fact]
    public async Task Run_FailedPoll_LogsAndWaitsForTheNextThroughPollWait()
    {
        WriteSettings(Yaml(5));
        File.WriteAllText(Path.Combine(_dir, Constants.FirstRunFileName), "not a time");
        var logger = new CapturingLogger<ServiceLoopTests>();
        var runnerLogger = new CapturingLogger<DeclineRunner>();
        using var cts = new CancellationTokenSource();
        var slices = new List<TimeSpan>();
        var now = DateTime.UtcNow;
        var wait = new PollWait(() => now, (slice, ct) =>
        {
            slices.Add(slice);
            now += slice;
            if (slices.Aggregate(TimeSpan.Zero, (a, b) => a + b) >= Minutes(10))
            {
                cts.Cancel();
            }
            ct.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        });
        var loop = Loop(s => RealRunner(s, new FakeMailbox(MondayToFriday()), runnerLogger), wait.WaitAsync, logger);

        await loop.RunAsync(cts.Token);

        Assert.Equal(Minutes(10), slices.Aggregate(TimeSpan.Zero, (a, b) => a + b));
        Assert.All(slices, s => Assert.True(s <= TimeSpan.FromSeconds(BackgroundConstants.PollSliceSeconds)));
        Assert.Equal(2, logger.Errors.Count(m => m.Contains(Constants.FirstRunFileName)));
    }

    [Fact]
    public async Task Run_ReadFailure_KeepsPolling()
    {
        WriteSettings(Yaml(5));
        File.WriteAllText(Path.Combine(_dir, Constants.FirstRunFileName), $"{MarkerTime} uid1.utid");
        var mailbox = new FakeMailbox(MondayToFriday());
        mailbox.Invites.Add(new Invite(
            "evt-weekend-7f3a",
            new LocalDateTime(2026, 12, 12, 7, 30).InZoneStrictly(Pacific).ToInstant(),
            new LocalDateTime(2026, 12, 12, 8, 0).InZoneStrictly(Pacific).ToInstant(),
            false, null, null, "Quarterly budget review", "pat@example.com", Instant.FromUtc(2026, 12, 5, 10, 0)));
        mailbox.InvitesError = new HttpRequestException("network");
        using var cts = new CancellationTokenSource();
        var waited = TimeSpan.Zero;
        var now = DateTime.UtcNow;
        var wait = new PollWait(() => now, (slice, ct) =>
        {
            waited += slice;
            now += slice;
            mailbox.InvitesError = null;
            if (waited >= Minutes(10))
            {
                cts.Cancel();
            }
            ct.ThrowIfCancellationRequested();
            return Task.CompletedTask;
        });
        var loop = Loop(s => RealRunner(s, mailbox, NullLogger<DeclineRunner>.Instance), wait.WaitAsync);

        await loop.RunAsync(cts.Token);

        Assert.Equal(2, mailbox.Reads.Count);
        Assert.Equal("evt-weekend-7f3a", Assert.Single(mailbox.Responses).EventId);
    }

    private sealed class SignalRunner(Func<CancellationToken, Task> run) : IServiceRunner
    {
        public async Task<RunResult> RunPollAsync(CancellationToken ct)
        {
            await run(ct);
            return new RunResult(0, 0, 0, false);
        }
    }

    private ServiceLoop CheckNowLoop(IServiceRunner runner, Func<TimeSpan, CancellationToken, Task> delay, CheckNow checkNow) =>
        new(_ => runner, SettingsLoader.Load, _path, NullLogger.Instance, delay, checkNow: checkNow);

    [Fact]
    public async Task CheckNow_DuringTheWait_RunsTheNextCheckAtOnce()
    {
        WriteSettings(Yaml(30, 10));
        var checkNow = new CheckNow();
        var polls = 0;
        var firstPoll = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondPoll = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runner = new SignalRunner(_ =>
        {
            var tcs = ++polls == 1 ? firstPoll : secondPoll;
            tcs.TrySetResult();
            return Task.CompletedTask;
        });
        var wait = new PollWait(() => DateTime.UtcNow, (_, ct) =>
        {
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => gate.TrySetCanceled(ct));
            return gate.Task;
        }, checkNow);
        using var cts = new CancellationTokenSource();
        var loop = CheckNowLoop(runner, wait.WaitAsync, checkNow).RunAsync(cts.Token);

        await firstPoll.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(await WaitUntilIdleAsync(checkNow) && checkNow.Request());
        await secondPoll.Task.WaitAsync(TimeSpan.FromSeconds(5));

        await cts.CancelAsync();
        await loop;
    }

    [Fact]
    public async Task CheckNow_WhileACheckRuns_DoesNotCancelIt()
    {
        WriteSettings(Yaml(30, 10));
        var checkNow = new CheckNow();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var runnerToken = CancellationToken.None;
        var runner = new SignalRunner(ct =>
        {
            runnerToken = ct;
            started.SetResult();
            return release.Task;
        });
        using var cts = new CancellationTokenSource();
        var loop = CheckNowLoop(runner, (_, ct) => Task.Delay(Timeout.Infinite, ct), checkNow).RunAsync(cts.Token);

        await started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var accepted = checkNow.Request();
        var cancelled = runnerToken.IsCancellationRequested;
        var checking = checkNow.IsChecking;
        release.SetResult();
        var idle = await WaitUntilIdleAsync(checkNow);

        Assert.False(accepted);
        Assert.False(cancelled);
        Assert.True(checking);
        Assert.True(idle);
        await cts.CancelAsync();
        await loop;
    }

    private static async Task<bool> WaitUntilIdleAsync(CheckNow checkNow)
    {
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnEnded() => ended.TrySetResult();
        checkNow.CheckEnded += OnEnded;
        try
        {
            if (checkNow.IsChecking)
            {
                await ended.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        catch (TimeoutException)
        {
        }
        finally
        {
            checkNow.CheckEnded -= OnEnded;
        }
        return !checkNow.IsChecking;
    }
}
