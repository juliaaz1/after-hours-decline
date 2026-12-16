using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using AfterHoursDecline.Auth;
using AfterHoursDecline.Deciding;
using AfterHoursDecline.Running;
using AfterHoursDecline.Security;
using AfterHoursDecline.Settings;
using AfterHoursDecline.Window;
using Microsoft.Extensions.Logging.Abstractions;
using NodaTime;

namespace AfterHoursDecline.Tests;

public sealed class SettingsBridgeTests : IDisposable
{
    private const string Nonce = "0123456789abcdef0123456789abcdef";
    private const string ClientId = "11111111-1111-1111-1111-111111111111";
    private const string Tenant = "33333333-3333-3333-3333-333333333333";
    private const string SecretSubject = "Quarterly budget review";
    private const string SecretOrganizer = "pat@example.com";
    private const string ProtectedTokenItem = "tokens-owner" + Constants.ProtectedTokenFileExtension;

    private static readonly DateTimeOffset Start = new(2026, 12, 10, 15, 30, 0, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ahd-bridge-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(Start);
    private readonly List<string> _log = [];
    private readonly FakeServiceControl _service;
    private readonly FakeTokenStores _fakeStores = new();
    private readonly Dictionary<string, string> _env = new() { [Constants.MsClientIdEnv] = ClientId };
    private readonly List<string> _opened = [];
    private readonly CapturingLogger<SettingsBridge> _logger = new();
    private readonly List<DeclineSettings> _previewed = [];
    private Func<DeclineSettings, CancellationToken, Task<PreviewResult>> _preview;
    private Func<CancellationToken, Task<SignInResult>> _signIn;
    private Action<int>? _onPoll;
    private int _polls;

    public SettingsBridgeTests()
    {
        Directory.CreateDirectory(_dir);
        _service = new FakeServiceControl(_log);
        _preview = (_, _) => Task.FromResult(Result());
        _signIn = _ =>
        {
            _log.Add("signin");
            return Task.FromResult(new SignInResult("someone@example.com", false));
        };
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    private string SettingsPath => Path.Combine(_dir, "settings.yaml");

    private TokenStoreFactory Stores() => TestTokenStores.Create(_env.GetValueOrDefault, protectionAvailable: true, _fakeStores);

    private SettingsBridge Bridge(BridgePaths? paths = null)
    {
        var stores = Stores();
        var timeout = TimeSpan.FromMinutes(BridgeConstants.SignInTimeoutMinutes);
        return new SettingsBridge(
            paths ?? new BridgePaths(SettingsPath, Path.Combine(_dir, "data"), Path.Combine(_dir, "data"), Path.Combine(_dir, "after-hours-decline.exe"), null),
            _time,
            new SignInCoordinator(
                new WindowSignIn(_service, () => [], ct => _signIn(ct), () => stores.Open(MicrosoftSignIn.TokenItemName), NullLogger<WindowSignIn>.Instance),
                timeout,
                _time),
            _service,
            stores,
            new WindowPreview(
                (settings, ct) =>
                {
                    _previewed.Add(settings);
                    return _preview(settings, ct);
                },
                _time,
                TimeSpan.FromSeconds(BridgeConstants.PreviewCheckTimeoutSeconds)),
            _env.GetValueOrDefault,
            Nonce,
            url => _opened.Add(url),
            _logger,
            TimeSpan.FromMilliseconds(500),
            (_, _) =>
            {
                _polls++;
                _onPoll?.Invoke(_polls);
                return Task.CompletedTask;
            });
    }

    private static Task<JsonElement> Send(SettingsBridge bridge, string json, CancellationToken ct = default) => SendRaw(bridge, WithNonce(json), ct);

    private static async Task<JsonElement> SendRaw(SettingsBridge bridge, string json, CancellationToken ct = default)
    {
        var reply = await bridge.HandleAsync(json, ct);
        using var document = JsonDocument.Parse(reply);
        return document.RootElement.Clone();
    }

    private static string WithNonce(string json)
    {
        var message = (JsonObject)JsonNode.Parse(json)!;
        message["nonce"] = Nonce;
        return message.ToJsonString();
    }

    private static bool Flag(JsonElement reply, string name) => reply.GetProperty(name).GetBoolean();

    private static string Text(JsonElement reply, string name) => reply.GetProperty(name).GetString()!;

    private static void AssertOk(JsonElement reply, int id)
    {
        Assert.Equal(id, reply.GetProperty("id").GetInt32());
        Assert.True(Flag(reply, "ok"), reply.ToString());
        Assert.False(reply.TryGetProperty("error", out _));
    }

    private static void AssertError(JsonElement reply, int id, string error)
    {
        Assert.Equal(id, reply.GetProperty("id").GetInt32());
        Assert.False(Flag(reply, "ok"));
        Assert.Equal(error, Text(reply, "error"));
    }

    private static string Utc(DateTimeOffset at) => at.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'");

    private static RunStatus Status(
        DateTimeOffset? checkedAt = null, bool ok = true, string? error = null, string? signIn = null, string? settingsError = null,
        StatusHours? hours = null) =>
        new(
            Utc(checkedAt ?? Start.AddMinutes(-3)), ok, 1, 2, 3, 0, error, 15, 1, signIn, settingsError,
            settingsError is null ? null : Utc(checkedAt ?? Start.AddMinutes(-3)), hours);

    private static PreviewResult Result(bool overCap = false, string? problem = null, SignInFailure? signIn = null) =>
        new(
            "2026-12-10T15:30:00Z",
            7,
            overCap ? 20 : 2,
            overCap ? 20 : 1,
            overCap ? 10 : 25,
            overCap,
            [
                new PreviewRow(
                    Instant.FromUtc(2026, 12, 12, 15, 30), false, SecretSubject, SecretOrganizer, false, PreviewAction.Decline,
                    DecisionReason.NotWorkingDay, "Saturday", null)
            ],
            new StatusHours("2026-12-10T15:00:00Z", ["Monday", "Tuesday"], "08:00", "17:00", "Europe/London"),
            problem,
            signIn);

    private static byte[] Cache(DateTimeOffset savedAt, string clientId = ClientId, string realm = Tenant) =>
        Encoding.UTF8.GetBytes($$"""
            {
              "Account": { "a": { "realm": "{{realm}}", "username": "someone@example.com" } },
              "RefreshToken": { "r": { "client_id": "{{clientId}}", "secret": "sample-refresh-token" } },
              "AccessToken": { "at": { "client_id": "{{clientId}}", "realm": "{{realm}}", "cached_at": "{{savedAt.ToUnixTimeSeconds()}}", "secret": "sample-access-token" } },
              "IdToken": {},
              "AppMetadata": {}
            }
            """);

    private void SaveSignIn(DateTimeOffset savedAt, string clientId = ClientId, string realm = Tenant) =>
        _fakeStores.Open(ProtectedTokenItem).Write(Cache(savedAt, clientId, realm));

    [Fact]
    public async Task Ready_RepliesHello()
    {
        var reply = await Send(Bridge(), """{"id":1,"type":"ready"}""");

        AssertOk(reply, 1);
        Assert.Equal("hello", Text(reply, "type"));
    }

    [Fact]
    public async Task Done_RepliesOk()
    {
        AssertOk(await Send(Bridge(), """{"id":2,"type":"done"}"""), 2);
    }

    [Fact]
    public async Task NoNonce_IsIgnored()
    {
        var bridge = Bridge();

        AssertError(await SendRaw(bridge, """{"id":1,"type":"open"}"""), 1, BridgeConstants.NotFromThePage);
        AssertError(await SendRaw(bridge, """{"id":2,"type":"dirty","dirty":true,"nonce":"wrong"}"""), 2, BridgeConstants.NotFromThePage);
        Assert.False(bridge.HasUnsavedChanges);
        Assert.Empty(_log);
    }

    [Fact]
    public async Task UnknownType_IsAnError()
    {
        AssertError(await Send(Bridge(), """{"id":3,"type":"zones"}"""), 3, BridgeConstants.UnknownRequest);
    }

    [Fact]
    public async Task PageRequests_AreAllTypesTheBridgeKnows()
    {
        var types = SettingsWindowTests.PageScripts()
            .SelectMany(name => System.Text.RegularExpressions.Regex.Matches(
                SettingsWindowTests.PageFile(name), @"(?:request|runAction)\('([A-Za-z]+)'").Select(m => m.Groups[1].Value))
            .Distinct()
            .ToList();
        var bridge = Bridge();

        Assert.Superset(new HashSet<string> { "ready", "open", "save", "status", "account", "preview", "openHelp", "start", "stop", "close" }, types.ToHashSet());
        foreach (var type in types)
        {
            var reply = await Send(bridge, $$"""{"id":1,"type":"{{type}}"}""");
            Assert.True(
                !reply.TryGetProperty("error", out var error) || error.GetString() != BridgeConstants.UnknownRequest,
                type);
        }
    }

    [Fact]
    public async Task UnreadableRequest_IsAnError()
    {
        var reply = await SendRaw(Bridge(), "not json");

        Assert.False(Flag(reply, "ok"));
        Assert.Equal(BridgeConstants.BadRequest, Text(reply, "error"));
    }

    [Fact]
    public async Task Handler_Throws_RepliesWithError()
    {
        _service.IsRunningError = new InvalidOperationException("detail that must stay out of the page");
        var bridge = Bridge();

        var reply = await Send(bridge, """{"id":4,"type":"stop"}""");

        Assert.Equal(4, reply.GetProperty("id").GetInt32());
        Assert.False(Flag(reply, "ok"));
        Assert.Equal(nameof(InvalidOperationException), Text(reply, "error"));
        Assert.DoesNotContain(_logger.Messages, m => m.Contains("must stay out"));
        Assert.Contains(_logger.Warnings, m => m.Contains(nameof(InvalidOperationException)));
    }

    [Fact]
    public async Task Open_ReadsTheSettingsFile()
    {
        File.WriteAllText(SettingsPath, "action: tentative\n");

        var reply = await Send(Bridge(), """{"id":5,"type":"open"}""");

        AssertOk(reply, 5);
        Assert.Equal("tentative", Text(reply.GetProperty("document"), "action"));
        Assert.True(Flag(reply, "exists"));
        Assert.Equal(File.GetLastWriteTimeUtc(SettingsPath).Ticks.ToString(), Text(reply, "lastWrite"));
        Assert.Equal(SettingsPath, Text(reply.GetProperty("paths"), "settingsFile"));
        Assert.Empty(reply.GetProperty("errors").EnumerateArray());
    }

    [Fact]
    public async Task Open_NoFile_GivesTheDefaults()
    {
        var reply = await Send(Bridge(), """{"id":5,"type":"open"}""");

        AssertOk(reply, 5);
        Assert.False(Flag(reply, "exists"));
        Assert.Equal(Constants.DefaultHorizonDays, reply.GetProperty("document").GetProperty("horizonDays").GetInt32());
    }

    [Fact]
    public async Task Validate_GivesFieldErrors()
    {
        var reply = await Send(Bridge(), """{"id":6,"type":"validate","document":{"horizonDays":999}}""");

        AssertOk(reply, 6);
        var error = Assert.Single(reply.GetProperty("errors").EnumerateArray());
        Assert.Equal("horizonDays", Text(error, "path"));
    }

    [Fact]
    public async Task Validate_GoodDocument_HasNoErrors()
    {
        var reply = await Send(Bridge(), """{"id":6,"type":"validate","document":{"action":"tentative"}}""");

        AssertOk(reply, 6);
        Assert.Empty(reply.GetProperty("errors").EnumerateArray());
    }

    [Fact]
    public async Task Validate_UnavailableEndBeforeStart_NamesTheRow()
    {
        var reply = await Send(Bridge(), """{"id":6,"type":"validate","document":{"unavailable":[{"days":["mon"],"start":"13:00","end":"12:00"}]}}""");
        AssertOk(reply, 6);
        var error = Assert.Single(reply.GetProperty("errors").EnumerateArray());
        Assert.Equal("unavailable[0].end", Text(error, "path"));
    }

    [Fact]
    public async Task Validate_UnavailableBlock_HasNoErrors()
    {
        var reply = await Send(Bridge(), """{"id":6,"type":"validate","document":{"unavailable":[{"days":["mon","fri"],"start":"12:00","end":"24:00"}]}}""");
        AssertOk(reply, 6);
        Assert.Empty(reply.GetProperty("errors").EnumerateArray());
    }

    [Fact]
    public async Task Validate_NoAppId_NamesTheField()
    {
        _env.Clear();

        var reply = await Send(Bridge(), """{"id":6,"type":"validate","document":{"action":"tentative"}}""");

        var error = Assert.Single(reply.GetProperty("errors").EnumerateArray());
        Assert.Equal("connection.microsoftClientId", Text(error, "path"));
    }

    [Fact]
    public async Task Validate_AppIdInTheDocument_HasNoErrors()
    {
        _env.Clear();

        var reply = await Send(
            Bridge(), $$$$"""{"id":6,"type":"validate","document":{"connection":{"microsoftClientId":"{{{{ClientId}}}}"}}}""");

        Assert.Empty(reply.GetProperty("errors").EnumerateArray());
    }

    [Fact]
    public async Task Save_WritesTheFile()
    {
        var reply = await Send(
            Bridge(), """{"id":7,"type":"save","expectedLastWrite":"0","document":{"action":"tentative","horizonDays":5}}""");

        AssertOk(reply, 7);
        Assert.True(Flag(reply, "saved"));
        Assert.Contains("tentative", File.ReadAllText(SettingsPath));
        Assert.Equal(File.GetLastWriteTimeUtc(SettingsPath).Ticks.ToString(), Text(reply, "lastWrite"));
    }

    [Fact]
    public async Task Save_FileChangedOnDisk_IsReported()
    {
        File.WriteAllText(SettingsPath, "action: decline\n");

        var reply = await Send(Bridge(), """{"id":7,"type":"save","expectedLastWrite":"1","document":{"action":"tentative"}}""");

        AssertOk(reply, 7);
        Assert.False(Flag(reply, "saved"));
        Assert.True(Flag(reply, "changedOnDisk"));
        Assert.Equal("action: decline\n", File.ReadAllText(SettingsPath));
    }

    [Fact]
    public async Task Save_WithoutALastWrite_IsABadRequest()
    {
        AssertError(await Send(Bridge(), """{"id":7,"type":"save","document":{}}"""), 7, BridgeConstants.BadRequest);
    }

    [Fact]
    public async Task StartFromDefaults_WhileRunning_StopsTheServiceThenWrites()
    {
        _service.Running = true;
        File.WriteAllText(SettingsPath, "action: [broken\n");

        var reply = await Send(Bridge(), """{"id":8,"type":"startFromDefaults"}""");

        AssertOk(reply, 8);
        Assert.True(Flag(reply, "saved"));
        Assert.True(Flag(reply, "stopped"));
        Assert.Equal(["stop"], _log);
        Assert.Contains("action", File.ReadAllText(SettingsPath));
    }

    [Fact]
    public async Task StartFromDefaults_ServiceWontStop_LeavesTheFile()
    {
        _service.Running = true;
        _service.CanStop = false;
        File.WriteAllText(SettingsPath, "action: tentative\n");

        var reply = await Send(Bridge(), """{"id":8,"type":"startFromDefaults"}""");

        AssertError(reply, 8, BridgeConstants.DefaultsNotWritten);
        Assert.Equal("action: tentative\n", File.ReadAllText(SettingsPath));
    }

    [Fact]
    public async Task Status_Running_GivesStateAndText()
    {
        _service.Running = true;
        _service.Status = Status();

        var reply = await Send(Bridge(), """{"id":9,"type":"status"}""");

        AssertOk(reply, 9);
        Assert.Equal("running", Text(reply, "state"));
        Assert.Equal("Running. Last checked 3 minutes ago.", Text(reply, "text"));
        Assert.Equal(2, reply.GetProperty("tentative").GetInt32());
    }

    [Fact]
    public async Task Status_SignInExpired_IsAttention()
    {
        _service.Running = true;
        _service.Status = Status(ok: false, error: "x", signIn: "expired");

        var reply = await Send(Bridge(), """{"id":9,"type":"status"}""");

        Assert.Equal("attention", Text(reply, "state"));
        Assert.Equal("The sign-in has expired. Sign in again on the Account page.", Text(reply, "text"));
    }

    [Fact]
    public async Task Status_SignedInAgainSinceTheCheck_IsRunning()
    {
        _service.Running = true;
        _service.Status = Status(ok: false, error: "x", signIn: "expired");
        SaveSignIn(Start.AddMinutes(-1));

        var reply = await Send(Bridge(), """{"id":9,"type":"status"}""");

        Assert.Equal("running", Text(reply, "state"));
    }

    [Fact]
    public async Task Status_RunningStaleAfterTwoPolls_SaysNoCheckFinished()
    {
        _service.Running = true;
        _service.Status = Status(checkedAt: Start.AddMinutes(-31));

        var reply = await Send(Bridge(), """{"id":9,"type":"status"}""");

        Assert.Equal("attention", Text(reply, "state"));
        Assert.Equal("Running. No check has finished in 31 minutes.", Text(reply, "text"));
    }

    [Fact]
    public async Task Status_DataFolderUnusable_NamesFolder()
    {
        var folder = Path.Combine(_dir, "data");
        _service.FolderProblem = $"The data folder {folder} can't be written. Check that this user can write to it.";

        var reply = await Send(Bridge(), """{"id":9,"type":"status"}""");

        Assert.Contains(folder, Text(reply, "folderError"));
        Assert.Equal(folder, Text(reply, "dataFolder"));
    }

    [Fact]
    public async Task Status_RunningCheckFails_CountsAsStopped()
    {
        _service.IsRunningError = new IOException("locked");

        var reply = await Send(Bridge(), """{"id":9,"type":"status"}""");

        AssertOk(reply, 9);
        Assert.Equal("stopped", Text(reply, "state"));
    }

    [Fact]
    public async Task Account_SignedOut_IsMissing()
    {
        var reply = await Send(Bridge(), """{"id":10,"type":"account"}""");

        AssertOk(reply, 10);
        Assert.False(Flag(reply, "signedIn"));
        Assert.Equal("missing", Text(reply, "signIn"));
        Assert.Equal(ProtectedTokenStore.SystemProtection, Text(reply, "protection"));
    }

    [Fact]
    public async Task Account_SignedIn_GivesUsername()
    {
        SaveSignIn(Start.AddDays(-1));
        _service.Status = Status(hours: new StatusHours("2026-12-10T15:00:00Z", ["Monday"], "08:00", "17:00", "Europe/London"));

        var reply = await Send(Bridge(), """{"id":10,"type":"account"}""");

        AssertOk(reply, 10);
        Assert.True(Flag(reply, "signedIn"));
        Assert.Equal("someone@example.com", Text(reply, "username"));
        Assert.False(Flag(reply, "personal"));
        Assert.False(reply.TryGetProperty("signIn", out _));
        Assert.Equal("2026-12-10T15:00:00Z", Text(reply, "hoursReadAtUtc"));
    }

    [Fact]
    public async Task Account_PersonalSignIn_SaysPersonal()
    {
        SaveSignIn(Start.AddDays(-1), realm: "9188040d-6c67-4c5b-b112-36a304b66dad");

        var reply = await Send(Bridge(), """{"id":10,"type":"account"}""");

        AssertOk(reply, 10);
        Assert.True(Flag(reply, "personal"));
    }

    [Fact]
    public async Task Account_LastCheckCouldNotUseTheSignIn_GivesExpired()
    {
        SaveSignIn(Start.AddDays(-1));
        _service.Status = Status(ok: false, error: "x", signIn: "expired");

        var reply = await Send(Bridge(), """{"id":10,"type":"account"}""");

        Assert.True(Flag(reply, "signedIn"));
        Assert.Equal("expired", Text(reply, "signIn"));
    }

    [Fact]
    public async Task Account_SignedInAfterTheCheck_ClearsExpired()
    {
        SaveSignIn(Start.AddMinutes(-1));
        _service.Status = Status(ok: false, error: "x", signIn: "expired");

        var reply = await Send(Bridge(), """{"id":10,"type":"account"}""");

        Assert.False(reply.TryGetProperty("signIn", out _));
    }

    [Fact]
    public async Task Account_OtherAppId_IsMismatch()
    {
        SaveSignIn(Start.AddDays(-1), clientId: "22222222-2222-2222-2222-222222222222");

        var reply = await Send(Bridge(), """{"id":10,"type":"account"}""");

        Assert.Equal("mismatch", Text(reply, "signIn"));
    }

    [Fact]
    public async Task Account_EnvSetsClientId_IsReported()
    {
        var reply = await Send(Bridge(), """{"id":10,"type":"account"}""");

        var set = Assert.Single(reply.GetProperty("connectionEnvironment").EnumerateArray());
        Assert.Equal("microsoftClientId", Text(set, "field"));
        Assert.Equal(Constants.MsClientIdEnv, Text(set, "variable"));
        Assert.Equal(ClientId, Text(set, "value"));
    }

    [Fact]
    public async Task Account_EnvSetsTenant_IsReported()
    {
        _env[Constants.MsTenantEnv] = "consumers";

        var reply = await Send(Bridge(), """{"id":10,"type":"account"}""");

        var fields = reply.GetProperty("connectionEnvironment").EnumerateArray().Select(e => Text(e, "field")).ToList();
        Assert.Equal(["microsoftClientId", "microsoftTenant"], fields);
    }

    [Fact]
    public async Task Account_BlankEnv_IsNotReported()
    {
        _env[Constants.MsClientIdEnv] = "  ";

        var reply = await Send(Bridge(), """{"id":10,"type":"account"}""");

        Assert.Empty(reply.GetProperty("connectionEnvironment").EnumerateArray());
    }

    [Fact]
    public async Task SignIn_Succeeds()
    {
        var reply = await Send(Bridge(), """{"id":11,"type":"signIn"}""");

        AssertOk(reply, 11);
        Assert.Equal(["lock", "signin", "unlock"], _log);
    }

    [Fact]
    public async Task SignIn_Refused_GivesThePlainReason()
    {
        _service.LockHeldElsewhere = true;

        var reply = await Send(Bridge(), """{"id":11,"type":"signIn"}""");

        Assert.False(Flag(reply, "ok"));
        Assert.Contains("still running", Text(reply, "error"));
    }

    [Fact]
    public async Task SignIn_Second_IsRefused()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _signIn = async _ =>
        {
            started.SetResult();
            await finish.Task;
            return new SignInResult("someone@example.com", false);
        };
        var bridge = Bridge();
        var first = Send(bridge, """{"id":11,"type":"signIn"}""");
        await started.Task;

        var second = await Send(bridge, """{"id":12,"type":"signIn"}""");

        AssertError(second, 12, BridgeConstants.SignInBusy);
        finish.SetResult();
        AssertOk(await first, 11);
    }

    [Fact]
    public async Task CancelSignIn_StopsTheOpenSignIn()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _signIn = async ct =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new SignInResult("someone@example.com", false);
        };
        var bridge = Bridge();
        var open = Send(bridge, """{"id":11,"type":"signIn"}""");
        await started.Task;

        var cancel = await Send(bridge, """{"id":12,"type":"cancelSignIn"}""");

        AssertOk(cancel, 12);
        Assert.True(Flag(cancel, "cancelled"));
        var reply = await open;
        Assert.False(Flag(reply, "ok"));
        Assert.True(Flag(reply, "cancelled"));
        Assert.Equal(BridgeConstants.SignInCancelled, Text(reply, "error"));
    }

    [Fact]
    public async Task CancelSignIn_NothingOpen_SaysSo()
    {
        var reply = await Send(Bridge(), """{"id":12,"type":"cancelSignIn"}""");

        AssertOk(reply, 12);
        Assert.False(Flag(reply, "cancelled"));
    }

    [Fact]
    public async Task SignIn_TimedOut_SaysSo()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _signIn = async ct =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return new SignInResult("someone@example.com", false);
        };
        var open = Send(Bridge(), """{"id":11,"type":"signIn"}""");
        await started.Task;

        _time.Advance(TimeSpan.FromMinutes(BridgeConstants.SignInTimeoutMinutes));

        AssertError(await open, 11, "Sign-in timed out after 5 minutes. Try again.");
    }

    [Fact]
    public async Task SignOut_DeletesTheSavedSignIn()
    {
        SaveSignIn(Start.AddDays(-1));

        var reply = await Send(Bridge(), """{"id":13,"type":"signOut"}""");

        AssertOk(reply, 13);
        Assert.Null(_fakeStores.Open(ProtectedTokenItem).Read());
        Assert.Equal(["lock", "unlock"], _log);
    }

    [Fact]
    public async Task Background_ReportsTheEntry()
    {
        _service.Background = new BackgroundState(true, true, null);
        _service.Running = true;

        var reply = await Send(Bridge(), """{"id":14,"type":"background"}""");

        AssertOk(reply, 14);
        Assert.True(Flag(reply, "available"));
        Assert.True(Flag(reply, "startAvailable"));
        Assert.True(Flag(reply, "enabled"));
        Assert.True(Flag(reply, "enabledHere"));
        Assert.True(Flag(reply, "running"));
    }

    [Fact]
    public async Task Background_Elsewhere_GivesTheReason()
    {
        var paths = new BridgePaths(SettingsPath, _dir, _dir, null, BridgeConstants.ExeUnknown);

        var reply = await Send(Bridge(paths), """{"id":14,"type":"background"}""");

        Assert.False(Flag(reply, "available"));
        Assert.Equal(BridgeConstants.ExeUnknown, Text(reply, "reason"));
    }

    [Fact]
    public async Task SetBackground_On_StartsTheServiceAndReports()
    {
        _service.Status = Status(checkedAt: Start);

        var reply = await Send(Bridge(), """{"id":15,"type":"setBackground","enabled":true}""");

        AssertOk(reply, 15);
        Assert.True(Flag(reply, "enabled"));
        Assert.True(Flag(reply, "running"));
        Assert.Equal(["background on"], _log);
    }

    [Fact]
    public async Task SetBackground_Off_StopsAndReports()
    {
        _service.Background = new BackgroundState(true, true, null);
        _service.Running = true;

        var reply = await Send(Bridge(), """{"id":15,"type":"setBackground","enabled":false}""");

        AssertOk(reply, 15);
        Assert.False(Flag(reply, "enabled"));
        Assert.False(Flag(reply, "running"));
    }

    [Fact]
    public async Task SetBackground_Refused_GivesTheReason()
    {
        var paths = new BridgePaths(SettingsPath, _dir, _dir, null, BridgeConstants.ExeUnknown);

        var reply = await Send(Bridge(paths), """{"id":15,"type":"setBackground","enabled":true}""");

        AssertError(reply, 15, BridgeConstants.ExeUnknown);
    }

    [Fact]
    public async Task SetBackground_WithoutAValue_IsABadRequest()
    {
        AssertError(await Send(Bridge(), """{"id":15,"type":"setBackground"}"""), 15, BridgeConstants.BadRequest);
    }

    [Fact]
    public async Task Start_ServiceChecks_ReportsRunning()
    {
        _service.Status = Status(checkedAt: Start);

        var reply = await Send(Bridge(), """{"id":16,"type":"start"}""");

        AssertOk(reply, 16);
        Assert.True(Flag(reply, "running"));
        Assert.Equal(["start"], _log);
    }

    [Fact]
    public async Task Start_AlreadyRunning_StartsNothing()
    {
        _service.Running = true;

        var reply = await Send(Bridge(), """{"id":16,"type":"start"}""");

        Assert.True(Flag(reply, "running"));
        Assert.Empty(_log);
    }

    [Fact]
    public async Task Start_StopsRightAway_GivesTheReason()
    {
        _onPoll = _ =>
        {
            _service.Running = false;
            _service.Status = Status(checkedAt: Start, ok: false, settingsError: "horizonDays is 99");
        };

        var reply = await Send(Bridge(), """{"id":16,"type":"start"}""");

        Assert.False(Flag(reply, "ok"));
        Assert.False(Flag(reply, "running"));
        Assert.Contains("horizonDays is 99", Text(reply, "error"));
    }

    [Fact]
    public async Task Start_NeverChecks_RepliesOkAfterTheWait()
    {
        _service.Status = null;

        var reply = await Send(Bridge(), """{"id":16,"type":"start"}""");

        AssertOk(reply, 16);
        Assert.True(Flag(reply, "running"));
    }

    [Fact]
    public async Task Start_NotAvailable_GivesTheReason()
    {
        var paths = new BridgePaths(SettingsPath, _dir, _dir, null, BridgeConstants.ExeUnknown);

        AssertError(await Send(Bridge(paths), """{"id":16,"type":"start"}"""), 16, BridgeConstants.ExeUnknown);
    }

    [Fact]
    public async Task Stop_StopsTheService()
    {
        _service.Running = true;

        var reply = await Send(Bridge(), """{"id":17,"type":"stop"}""");

        AssertOk(reply, 17);
        Assert.False(Flag(reply, "running"));
        Assert.Equal(["stop"], _log);
    }

    [Fact]
    public async Task Stop_CannotStop_IsAnError()
    {
        _service.Running = true;
        _service.CanStop = false;

        var reply = await Send(Bridge(), """{"id":17,"type":"stop"}""");

        AssertError(reply, 17, BridgeConstants.StopFailed);
        Assert.True(Flag(reply, "running"));
    }

    [Fact]
    public async Task Dirty_And_Close_SetTheFlag()
    {
        var bridge = Bridge();

        AssertOk(await Send(bridge, """{"id":18,"type":"dirty","dirty":true}"""), 18);
        Assert.True(bridge.HasUnsavedChanges);
        AssertOk(await Send(bridge, """{"id":19,"type":"close"}"""), 19);
        Assert.False(bridge.HasUnsavedChanges);
    }

    [Fact]
    public async Task Dirty_WithoutAValue_IsABadRequest()
    {
        AssertError(await Send(Bridge(), """{"id":18,"type":"dirty"}"""), 18, BridgeConstants.BadRequest);
    }

    [Fact]
    public async Task Preview_UsesUnsavedDocument()
    {
        File.WriteAllText(SettingsPath, "action: decline\n");
        var before = File.ReadAllText(SettingsPath);

        var reply = await Send(
            Bridge(), """{"id":20,"type":"preview","document":{"action":"tentative","message":"Not saved yet."}}""");

        AssertOk(reply, 20);
        var settings = Assert.Single(_previewed);
        Assert.Equal(ResponseAction.Tentative, settings.Action);
        Assert.Equal("Not saved yet.", settings.Message);
        Assert.Equal(before, File.ReadAllText(SettingsPath));
        Assert.Equal(2, reply.GetProperty("needAnswer").GetInt32());
        Assert.Equal(1, reply.GetProperty("wouldAnswer").GetInt32());
        var row = Assert.Single(reply.GetProperty("rows").EnumerateArray());
        Assert.Equal(SecretSubject, Text(row, "subject"));
        Assert.Equal("NotWorkingDay", Text(row, "reason"));
        Assert.Equal("Decline", Text(row, "action"));
        Assert.Equal("Saturday", Text(row, "day"));
        Assert.Equal("2026-12-12T15:30:00Z", Text(row, "startUtc"));
        Assert.Equal("Europe/London", Text(reply.GetProperty("hours"), "zone"));
    }

    [Fact]
    public async Task Preview_InvalidDocument_GivesFieldErrors()
    {
        var reply = await Send(Bridge(), """{"id":20,"type":"preview","document":{"horizonDays":999}}""");

        AssertOk(reply, 20);
        var error = Assert.Single(reply.GetProperty("errors").EnumerateArray());
        Assert.Equal("horizonDays", Text(error, "path"));
        Assert.Empty(_previewed);
        Assert.False(reply.TryGetProperty("rows", out _));
    }

    [Fact]
    public async Task Preview_WithoutADocument_IsABadRequest()
    {
        AssertError(await Send(Bridge(), """{"id":20,"type":"preview"}"""), 20, BridgeConstants.BadRequest);
    }

    [Fact]
    public async Task Preview_OverCap_IsReported()
    {
        _preview = (_, _) => Task.FromResult(Result(overCap: true));

        var reply = await Send(Bridge(), """{"id":20,"type":"preview","document":{}}""");

        AssertOk(reply, 20);
        Assert.True(Flag(reply, "overCap"));
        Assert.Equal(10, reply.GetProperty("cap").GetInt32());
        Assert.Equal(20, reply.GetProperty("wouldAnswer").GetInt32());
        Assert.False(reply.TryGetProperty("problem", out _));
    }

    [Fact]
    public async Task Preview_Second_IsRefused()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<PreviewResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _preview = (_, _) =>
        {
            started.SetResult();
            return finish.Task;
        };
        var bridge = Bridge();
        var first = Send(bridge, """{"id":20,"type":"preview","document":{}}""");
        await started.Task;

        var second = await Send(bridge, """{"id":21,"type":"preview","document":{}}""");

        AssertError(second, 21, "A check is already running.");
        finish.SetResult(Result());
        AssertOk(await first, 20);
        _preview = (_, _) => Task.FromResult(Result());
        AssertOk(await Send(bridge, """{"id":22,"type":"preview","document":{}}"""), 22);
    }

    [Fact]
    public async Task Preview_WhileASignInRuns_IsRefused()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _signIn = async _ =>
        {
            started.SetResult();
            await finish.Task;
            return new SignInResult("someone@example.com", false);
        };
        var bridge = Bridge();
        var signIn = Send(bridge, """{"id":11,"type":"signIn"}""");
        await started.Task;

        var preview = await Send(bridge, """{"id":20,"type":"preview","document":{}}""");

        AssertError(preview, 20, "A sign-in is in progress.");
        Assert.Empty(_previewed);
        finish.SetResult();
        AssertOk(await signIn, 11);
        AssertOk(await Send(bridge, """{"id":21,"type":"preview","document":{}}"""), 21);
    }

    [Theory]
    [InlineData("signIn")]
    [InlineData("signOut")]
    public async Task SignInOrOut_WhileAPreviewRuns_IsRefused(string type)
    {
        SaveSignIn(Start.AddDays(-1));
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource<PreviewResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _preview = (_, _) =>
        {
            started.SetResult();
            return finish.Task;
        };
        var bridge = Bridge();
        var preview = Send(bridge, """{"id":20,"type":"preview","document":{}}""");
        await started.Task;

        var refused = await Send(bridge, $$"""{"id":11,"type":"{{type}}"}""");

        AssertError(refused, 11, "A check is already running.");
        Assert.Empty(_log);
        Assert.NotNull(_fakeStores.Open(ProtectedTokenItem).Read());
        finish.SetResult(Result());
        AssertOk(await preview, 20);
        AssertOk(await Send(bridge, $$"""{"id":12,"type":"{{type}}"}"""), 12);
    }

    [Fact]
    public async Task Preview_ConfigurationProblem_IsMappedLikeARun()
    {
        _preview = (_, _) => throw new DeclineConfigurationException("Sign in again.", SignInFailure.Expired);

        var reply = await Send(Bridge(), """{"id":20,"type":"preview","document":{}}""");

        AssertOk(reply, 20);
        Assert.Equal("Sign in again.", Text(reply, "problem"));
        Assert.Equal("expired", Text(reply, "signIn"));
        Assert.Equal(0, reply.GetProperty("wouldAnswer").GetInt32());
    }

    [Fact]
    public async Task Preview_OtherException_NeverShowsItsMessage()
    {
        _preview = (_, _) => throw new InvalidOperationException(SecretSubject + " " + SecretOrganizer);

        var reply = await Send(Bridge(), """{"id":20,"type":"preview","document":{}}""");

        AssertOk(reply, 20);
        Assert.Equal(nameof(InvalidOperationException), Text(reply, "problem"));
        Assert.DoesNotContain(SecretSubject, reply.ToString());
    }

    [Fact]
    public async Task Preview_TakesTooLong_GivesAProblem()
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        _preview = async (_, ct) =>
        {
            started.SetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            return Result();
        };
        var open = Send(Bridge(), """{"id":20,"type":"preview","document":{}}""");
        await started.Task;

        _time.Advance(TimeSpan.FromSeconds(BridgeConstants.PreviewCheckTimeoutSeconds));

        var reply = await open;
        AssertOk(reply, 20);
        Assert.Equal("The check took longer than 120 seconds. Try again.", Text(reply, "problem"));
    }

    [Fact]
    public async Task Preview_NeverLogsInvites()
    {
        var bridge = Bridge();

        await Send(bridge, """{"id":20,"type":"preview","document":{}}""");

        Assert.DoesNotContain(_logger.Messages, m => m.Contains(SecretSubject) || m.Contains(SecretOrganizer));
    }

    [Fact]
    public async Task OpenHelp_OpensOnlyTheConstant()
    {
        var reply = await Send(Bridge(), """{"id":23,"type":"openHelp","url":"https://example.invalid/phish"}""");

        AssertOk(reply, 23);
        Assert.Equal([Constants.WorkingHoursHelpUrl], _opened);
    }
}
