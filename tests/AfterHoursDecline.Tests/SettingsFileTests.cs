using AfterHoursDecline.Settings;

namespace AfterHoursDecline.Tests;

public sealed class SettingsFileTests : IDisposable
{
    private const string Valid = "horizonDays: 30\n";
    private const int SavesWhileReading = 50;
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ahd-" + Guid.NewGuid().ToString("N"));
    private readonly string _path;

    public SettingsFileTests()
    {
        Directory.CreateDirectory(_dir);
        _path = Path.Combine(_dir, "settings.yaml");
    }

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string BakPath => _path + ".bak";

    [Fact]
    public void Open_MissingFile_GivesDefaults()
    {
        var result = SettingsFile.Open(_path);

        Assert.False(result.Exists);
        Assert.Equal(0, result.LastWrite);
        Assert.Empty(result.Errors);
        Assert.False(result.HasOwnComments);
        var doc = Assert.IsType<SettingsDocument>(result.Document);
        Assert.Equal(60, doc.HorizonDays);
        Assert.Equal(5, doc.PollMinutes);
        Assert.Equal("decline", doc.Action);
        Assert.Equal("ignore", doc.PartlyOutside);
        Assert.StartsWith("Thanks for the invite.", doc.Message);
        Assert.False(doc.HandleExistingInvites);
        Assert.Equal(20, doc.MaxResponsesPerRun);
        Assert.Empty(doc.Allow!.Organizers!);
        Assert.Empty(doc.Allow.Domains!);
        Assert.Empty(doc.Allow.TitleContains!);
        Assert.Null(doc.Connection);
        Assert.False(File.Exists(_path));
        SettingsWriterTests.LoadText(SettingsWriter.ToYaml(doc));
    }

    [Fact]
    public void Open_UnavailableWithEmptyItem_HasNoEditableDocument()
    {
        File.WriteAllText(_path, "unavailable:\n  -\n");

        var result = SettingsFile.Open(_path);

        Assert.Null(result.Document);
        Assert.NotEmpty(result.Errors);
    }

    [Fact]
    public void Defaults_MatchTheExampleFile()
    {
        var expected = SettingsLoader.Load(SettingsWriterTests.ExamplePath());

        SettingsWriterTests.AssertSameSettings(expected, SettingsWriterTests.LoadText(SettingsWriter.ToYaml(SettingsFile.Defaults())));
    }

    [Fact]
    public async Task Save_WhileServiceReads_ServiceSeesOldOrNew()
    {
        File.WriteAllText(_path, Valid);
        var done = false;
        var reads = 0;
        var badReads = new List<string>();
        var firstRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var reader = Task.Factory.StartNew(() =>
        {
            while (!Volatile.Read(ref done))
            {
                try
                {
                    SettingsLoader.Load(_path);
                    reads++;
                    firstRead.TrySetResult();
                }
                catch (SettingsException ex) when (ex.ReadFailed)
                {
                }
                catch (SettingsException ex)
                {
                    badReads.AddRange(ex.Errors);
                }
            }
        }, TaskCreationOptions.LongRunning);
        await firstRead.Task.WaitAsync(TimeSpan.FromSeconds(30));

        var saved = 0;
        for (var i = 0; i < SavesWhileReading; i++)
        {
            var opened = SettingsFile.Open(_path);
            if (opened.Document is null)
            {
                continue;
            }
            opened.Document.PollMinutes = i % 2 + 1;
            opened.Document.Allow = new AllowDto { TitleContains = [.. Enumerable.Range(0, 200).Select(n => $"Meeting {n}")] };
            if (SettingsFile.Save(_path, opened.Document, opened.LastWrite).Saved)
            {
                saved++;
            }
        }
        Volatile.Write(ref done, true);
        await reader;

        Assert.Empty(badReads);
        Assert.True(saved > 0);
        Assert.True(reads > 0);
    }

    [Fact]
    public void Open_ExistingFile_GivesDocumentAndLastWrite()
    {
        File.WriteAllText(_path, Valid);

        var result = SettingsFile.Open(_path);

        Assert.True(result.Exists);
        Assert.Empty(result.Errors);
        Assert.Equal(File.GetLastWriteTimeUtc(_path).Ticks, result.LastWrite);
        Assert.Equal(30, result.Document?.HorizonDays);
        Assert.Null(result.Document?.PollMinutes);
    }

    [Fact]
    public void Open_ValuesFailTheirChecks_GivesDocumentAndErrors_AndChangesNothing()
    {
        const string bad = "horizonDays: 999\naction: shrug\n";
        File.WriteAllText(_path, bad);
        var lastWrite = File.GetLastWriteTimeUtc(_path);

        var result = SettingsFile.Open(_path);

        Assert.True(result.Exists);
        Assert.Equal(999, result.Document?.HorizonDays);
        Assert.Equal(2, result.Errors.Count);
        Assert.Contains(result.Errors, e => e.Contains("horizonDays"));
        Assert.Contains(result.Errors, e => e.Contains("shrug"));
        Assert.Equal(lastWrite.Ticks, result.LastWrite);
        Assert.Equal(bad, File.ReadAllText(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Fact]
    public void Open_BadFile_GivesErrors()
    {
        File.WriteAllText(_path, "horizonDays: [30\n");

        var result = SettingsFile.Open(_path);

        Assert.Null(result.Document);
        Assert.StartsWith("Cannot parse ", Assert.Single(result.Errors));
    }

    [Fact]
    public void Open_ValueOfTheWrongType_GivesErrorsAndNoDocument()
    {
        File.WriteAllText(_path, "pollMinutes: [5]\n");

        var result = SettingsFile.Open(_path);

        Assert.Null(result.Document);
        Assert.StartsWith("Cannot parse ", Assert.Single(result.Errors));
    }

    [Theory]
    [InlineData("allow:\n  organizers: [a@example.com, ~]\n")]
    [InlineData("allow:\n  domains:\n    -\n")]
    public void Open_EmptyListItem_GivesErrorsAndNoDocument(string text)
    {
        File.WriteAllText(_path, text);

        var result = SettingsFile.Open(_path);

        Assert.Null(result.Document);
        Assert.NotEmpty(result.Errors);
    }

    [Theory]
    [InlineData("horizonDays: 30\n", false)]
    [InlineData("message: \"# not a comment\"\n", false)]
    [InlineData("message: '# not a comment'\n", false)]
    [InlineData("# mine\nhorizonDays: 30\n", true)]
    [InlineData("horizonDays: 30 # mine\n", true)]
    [InlineData("horizonDays: 30\n#pollMinutes: 1\n", true)]
    [InlineData("# Written by the after-hours decline settings window.\nhorizonDays: 30\n", false)]
    [InlineData("# Written by the after-hours decline settings window.\nhorizonDays: 30\n# mine\n", true)]
    [InlineData("horizonDays: 30\n# Written by the after-hours decline settings window.\n", true)]
    public void Open_DetectsOwnComments(string text, bool expected)
    {
        File.WriteAllText(_path, text);

        Assert.Equal(expected, SettingsFile.Open(_path).HasOwnComments);
    }

    [Fact]
    public void Open_DetectsOwnComments_IgnoresWriterHeader()
    {
        File.WriteAllText(_path, SettingsWriter.ToYaml(SettingsLoader.ReadDto(SettingsWriterTests.UncommentedExample())));
        Assert.False(SettingsFile.Open(_path).HasOwnComments);

        File.Copy(SettingsWriterTests.ExamplePath(), _path, overwrite: true);
        Assert.True(SettingsFile.Open(_path).HasOwnComments);
    }

    [Fact]
    public void Save_WritesFile_AndReportsNewLastWrite()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        opened.Document!.PollMinutes = 7;

        var result = SettingsFile.Save(_path, opened.Document, opened.LastWrite);

        Assert.True(result.Saved);
        Assert.Empty(result.Errors);
        Assert.False(result.ChangedOnDisk);
        Assert.Equal(File.GetLastWriteTimeUtc(_path).Ticks, result.NewLastWrite);
        Assert.Equal(SettingsWriter.ToYaml(opened.Document), File.ReadAllText(_path));
        Assert.Equal(7, SettingsLoader.Load(_path).PollMinutes);
        Assert.Equal(result.NewLastWrite, SettingsFile.Open(_path).LastWrite);
    }

    [Fact]
    public void Save_NoFileYet_WritesFile_WithoutBak()
    {
        var opened = SettingsFile.Open(_path);

        var result = SettingsFile.Save(_path, opened.Document!, opened.LastWrite);

        Assert.True(result.Saved);
        Assert.True(File.Exists(_path));
        Assert.False(File.Exists(BakPath));
    }

    [Fact]
    public void Save_InvalidDocument_LeavesFileUntouched_AndReportsErrors()
    {
        File.WriteAllText(_path, Valid);
        var lastWrite = File.GetLastWriteTimeUtc(_path);
        var opened = SettingsFile.Open(_path);
        opened.Document!.HorizonDays = 999;
        opened.Document.PollMinutes = 0;

        var result = SettingsFile.Save(_path, opened.Document, opened.LastWrite);

        Assert.False(result.Saved);
        Assert.False(result.ChangedOnDisk);
        Assert.Equal(2, result.Errors.Count);
        Assert.Contains(result.Errors, e => e.Contains("horizonDays"));
        Assert.Contains(result.Errors, e => e.Contains("pollMinutes"));
        Assert.Equal(lastWrite.Ticks, result.NewLastWrite);
        Assert.Equal(Valid, File.ReadAllText(_path));
        Assert.Equal(lastWrite, File.GetLastWriteTimeUtc(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Fact]
    public void Save_FileChangedOnDisk_Refuses()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        const string edited = "horizonDays: 45\n";
        File.WriteAllText(_path, edited);
        File.SetLastWriteTimeUtc(_path, new DateTime(opened.LastWrite, DateTimeKind.Utc).AddSeconds(1));
        opened.Document!.PollMinutes = 7;

        var result = SettingsFile.Save(_path, opened.Document, opened.LastWrite);

        Assert.False(result.Saved);
        Assert.True(result.ChangedOnDisk);
        Assert.Empty(result.Errors);
        Assert.Equal(edited, File.ReadAllText(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
        Assert.Equal(File.GetLastWriteTimeUtc(_path).Ticks, result.NewLastWrite);
    }

    [Fact]
    public void Save_WithTheLastWriteOfTheChangedFile_Overwrites()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        File.WriteAllText(_path, "horizonDays: 45\n");
        File.SetLastWriteTimeUtc(_path, new DateTime(opened.LastWrite, DateTimeKind.Utc).AddSeconds(1));
        opened.Document!.PollMinutes = 7;
        var refused = SettingsFile.Save(_path, opened.Document, opened.LastWrite);

        var result = SettingsFile.Save(_path, opened.Document, refused.NewLastWrite);

        Assert.True(result.Saved);
        Assert.Equal(7, SettingsLoader.Load(_path).PollMinutes);
        Assert.Equal(30, SettingsLoader.Load(_path).HorizonDays);
    }

    [Fact]
    public void Save_FileCreatedAfterOpen_Refuses()
    {
        var opened = SettingsFile.Open(_path);
        File.WriteAllText(_path, Valid);

        var result = SettingsFile.Save(_path, opened.Document!, opened.LastWrite);

        Assert.False(result.Saved);
        Assert.True(result.ChangedOnDisk);
        Assert.Equal(Valid, File.ReadAllText(_path));
    }

    [Fact]
    public void Save_FileDeletedAfterOpen_Refuses()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        File.Delete(_path);

        var result = SettingsFile.Save(_path, opened.Document!, opened.LastWrite);

        Assert.False(result.Saved);
        Assert.True(result.ChangedOnDisk);
        Assert.False(File.Exists(_path));
    }

    [Fact]
    public void Save_FirstTime_WritesBak_Once()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        opened.Document!.PollMinutes = 7;

        var first = SettingsFile.Save(_path, opened.Document, opened.LastWrite);
        opened.Document.PollMinutes = 9;
        var second = SettingsFile.Save(_path, opened.Document, first.NewLastWrite);

        Assert.True(first.Saved);
        Assert.True(second.Saved);
        Assert.Equal(Valid, File.ReadAllText(BakPath));
        Assert.Equal(9, SettingsLoader.Load(_path).PollMinutes);
        Assert.Equal([_path, BakPath], Directory.GetFiles(_dir).Order());
    }

    [Fact]
    public void Save_BakFromBefore_IsLeftUnchanged()
    {
        File.WriteAllText(_path, Valid);
        File.WriteAllText(BakPath, "older backup");
        var bakWrite = File.GetLastWriteTimeUtc(BakPath);
        var opened = SettingsFile.Open(_path);
        opened.Document!.PollMinutes = 7;

        var result = SettingsFile.Save(_path, opened.Document, opened.LastWrite);

        Assert.True(result.Saved);
        Assert.Equal("older backup", File.ReadAllText(BakPath));
        Assert.Equal(bakWrite, File.GetLastWriteTimeUtc(BakPath));
    }

    [Fact]
    public void Save_FileHeldOpenBriefly_RetriesAndSaves()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        opened.Document!.PollMinutes = 7;
        var held = new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var waits = 0;

        var result = SettingsFile.Save(_path, opened.Document, opened.LastWrite, (stream, bytes) => stream.Write(bytes), _ =>
        {
            waits++;
            held.Dispose();
        });
        held.Dispose();

        Assert.True(result.Saved, string.Join("; ", result.Errors));
        Assert.Equal(OperatingSystem.IsWindows() ? 1 : 0, waits);
        Assert.Equal(SettingsWriter.ToYaml(opened.Document), File.ReadAllText(_path));
        Assert.Equal([_path, BakPath], Directory.GetFiles(_dir).Order());
    }

    [Fact]
    public void Save_IsAtomic()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);
        opened.Document!.PollMinutes = 7;

        var result = SettingsFile.Save(_path, opened.Document, opened.LastWrite, (stream, bytes) =>
        {
            stream.Write(bytes, 0, bytes.Length / 2);
            stream.Flush();
            throw new IOException("The disk is full.");
        });

        Assert.False(result.Saved);
        Assert.False(result.ChangedOnDisk);
        Assert.Contains("The disk is full.", Assert.Single(result.Errors));
        Assert.Equal(Valid, File.ReadAllText(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Fact]
    public void Save_ErrorsNameTheSettingsFile_NotTheTempFile()
    {
        File.WriteAllText(_path, Valid);
        var opened = SettingsFile.Open(_path);

        var result = SettingsFile.Save(_path, opened.Document!, opened.LastWrite, (stream, _) =>
            stream.Write("horizonDays: [x\n"u8));

        Assert.False(result.Saved);
        var error = Assert.Single(result.Errors);
        Assert.Contains(_path, error);
        Assert.DoesNotContain(".tmp", error);
        Assert.Equal(Valid, File.ReadAllText(_path));
        Assert.Equal([_path], Directory.GetFiles(_dir));
    }

    [Fact]
    public void StartFromDefaults_KeepsOldAsBak()
    {
        const string bad = "horizonDays: 999\n";
        File.WriteAllText(_path, bad);
        File.WriteAllText(BakPath, "older backup");

        var result = SettingsFile.StartFromDefaults(_path);

        Assert.True(result.Saved);
        Assert.Equal(bad, File.ReadAllText(BakPath));
        Assert.Equal(File.GetLastWriteTimeUtc(_path).Ticks, result.NewLastWrite);
        var opened = SettingsFile.Open(_path);
        Assert.Empty(opened.Errors);
        Assert.False(opened.HasOwnComments);
        Assert.Equal(60, opened.Document?.HorizonDays);
    }

    [Fact]
    public void StartFromDefaults_NoFile_WritesDefaultsWithoutBak()
    {
        var result = SettingsFile.StartFromDefaults(_path);

        Assert.True(result.Saved);
        Assert.False(File.Exists(BakPath));
        Assert.Empty(SettingsFile.Open(_path).Errors);
    }

    [Theory]
    [InlineData("horizonDays: 999\nmessage: mine\n")]
    [InlineData("horizonDays: [1]\n")]
    [InlineData("action: !!int decline\n")]
    public void StartFromDefaults_KeepsTheConnection_AndDropsTheRest(string start)
    {
        File.WriteAllText(_path, start + "connection:\n  microsoftClientId: some-app\n  microsoftTenant: consumers\n");

        var result = SettingsFile.StartFromDefaults(_path);

        Assert.True(result.Saved);
        var document = SettingsFile.Open(_path).Document!;
        Assert.Equal("some-app", document.Connection?.MicrosoftClientId);
        Assert.Equal("consumers", document.Connection?.MicrosoftTenant);
        Assert.Equal(60, document.HorizonDays);
        Assert.StartsWith("Thanks for the invite.", document.Message);
    }

    [Theory]
    [InlineData("horizonDays: [30\nconnection:\n  microsoftClientId: some-app\n")]
    [InlineData("horizonDays: 30\nconnection: some-app\n")]
    [InlineData("- a list\n")]
    public void StartFromDefaults_ConnectionCannotBeRead_WritesNone(string start)
    {
        File.WriteAllText(_path, start);

        var result = SettingsFile.StartFromDefaults(_path);

        Assert.True(result.Saved);
        Assert.Null(SettingsFile.Open(_path).Document!.Connection);
    }

    [SymlinkFact]
    public void Save_ThroughSymbolicLink_WritesTarget()
    {
        var real = Path.Combine(_dir, "real", "settings.yaml");
        Directory.CreateDirectory(Path.GetDirectoryName(real)!);
        File.WriteAllText(real, Valid);
        File.CreateSymbolicLink(_path, real);
        var opened = SettingsFile.Open(_path);
        opened.Document!.PollMinutes = 7;

        var result = SettingsFile.Save(_path, opened.Document, opened.LastWrite);

        Assert.True(result.Saved, string.Join("; ", result.Errors));
        Assert.Equal(real, new FileInfo(_path).LinkTarget);
        Assert.Equal(7, SettingsLoader.Load(real).PollMinutes);
        Assert.Equal(Valid, File.ReadAllText(BakPath));
        Assert.Equal(File.GetLastWriteTimeUtc(real).Ticks, result.NewLastWrite);
        Assert.Equal(result.NewLastWrite, SettingsFile.Open(_path).LastWrite);
    }

    [Fact]
    public void SavedConnection_ReadsTheConnectionEvenWhenOtherSettingsAreWrong()
    {
        File.WriteAllText(_path, "horizonDays: 999\nconnection:\n  microsoftClientId: app-id\n  microsoftTenant: consumers\n");

        var connection = SettingsFile.SavedConnection(_path);

        Assert.Equal(new ConnectionSettings("app-id", "consumers"), connection);
    }

    [Fact]
    public void SavedConnection_MissingFile_IsNull()
    {
        Assert.Null(SettingsFile.SavedConnection(_path));
    }
}
