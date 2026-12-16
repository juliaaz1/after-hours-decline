using AfterHoursDecline.Running;

namespace AfterHoursDecline.Tests;

public sealed class BackgroundStartTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "ahd-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_home))
        {
            Directory.Delete(_home, recursive: true);
        }
    }

    private sealed class FakeRunKey : IRunKey
    {
        public Dictionary<string, string> Values { get; } = [];
        public string? Get(string name) => Values.GetValueOrDefault(name);
        public void Set(string name, string value) => Values[name] = value;
        public void Delete(string name) => Values.Remove(name);
    }

    private sealed class FakeRunner : ICommandRunner
    {
        public List<string> Calls { get; } = [];
        public void Run(string fileName, IReadOnlyList<string> arguments)
        {
            Calls.Add(fileName + " " + string.Join(' ', arguments));
            if (FailOn is not null && arguments.Contains(FailOn))
            {
                throw new InvalidOperationException(FailOn);
            }
        }

        public string? FailOn { get; set; }
    }

    [Fact]
    public void Windows_Enable_WritesRunKeyValue()
    {
        var key = new FakeRunKey();
        var start = new WindowsBackgroundStart(key);

        Assert.False(start.IsEnabled());
        start.Enable(@"C:\Tools\after-hours-decline.exe");

        Assert.Equal("\"C:\\Tools\\after-hours-decline.exe\" run --hidden", key.Values["AfterHoursDecline"]);
        Assert.True(start.IsEnabled());
    }

    [Fact]
    public void Enable_ExePathWithSpaces_IsQuoted()
    {
        var key = new FakeRunKey();
        new WindowsBackgroundStart(key).Enable(@"C:\Program Files\After Hours Decline\after-hours-decline.exe");

        Assert.Equal("\"C:\\Program Files\\After Hours Decline\\after-hours-decline.exe\" run --hidden", key.Values["AfterHoursDecline"]);
    }

    [Fact]
    public void Windows_Disable_RemovesValue()
    {
        var key = new FakeRunKey();
        var start = new WindowsBackgroundStart(key);
        start.Enable(@"C:\a\after-hours-decline.exe");

        start.Disable();

        Assert.False(start.IsEnabled());
        Assert.Empty(key.Values);
    }

    [Fact]
    public void Mac_Enable_WritesPlistAndBootstraps()
    {
        var runner = new FakeRunner();
        var start = new MacBackgroundStart(_home, () => 501, runner);

        var exe = Path.Combine(_home, "Applications", "After Hours Decline", "after-hours-decline");
        start.Enable(exe);

        var plistPath = Path.Combine(_home, "Library", "LaunchAgents", "io.github.juliaaz1.after-hours-decline.plist");
        var expected = $$"""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0">
            <dict>
              <key>Label</key>
              <string>io.github.juliaaz1.after-hours-decline</string>
              <key>ProgramArguments</key>
              <array>
                <string>{{exe}}</string>
                <string>run</string>
              </array>
              <key>WorkingDirectory</key>
              <string>{{Path.GetDirectoryName(exe)}}</string>
              <key>RunAtLoad</key>
              <true/>
              <key>KeepAlive</key>
              <dict>
                <key>SuccessfulExit</key>
                <false/>
              </dict>
              <key>ThrottleInterval</key>
              <integer>60</integer>
              <key>AbandonProcessGroup</key>
              <true/>
            </dict>
            </plist>

            """;
        Assert.Equal(expected.ReplaceLineEndings("\n"), File.ReadAllText(plistPath));
        Assert.Equal([$"launchctl bootout gui/501 {plistPath}", $"launchctl bootstrap gui/501 {plistPath}"], runner.Calls);
        Assert.True(start.IsEnabled());
    }

    [Fact]
    public void Mac_Enable_EscapesXmlInPath()
    {
        var start = new MacBackgroundStart(_home, () => 501, new FakeRunner());

        start.Enable("/Users/a&b/after-hours-decline");

        var text = File.ReadAllText(Path.Combine(_home, "Library", "LaunchAgents", "io.github.juliaaz1.after-hours-decline.plist"));
        Assert.Contains("<string>/Users/a&amp;b/after-hours-decline</string>", text);
    }

    [Fact]
    public void Mac_Disable_BootsOutAndRemovesPlist()
    {
        var runner = new FakeRunner();
        var start = new MacBackgroundStart(_home, () => 501, runner);
        start.Enable("/opt/after-hours-decline");
        runner.Calls.Clear();

        start.Disable();

        var plistPath = Path.Combine(_home, "Library", "LaunchAgents", "io.github.juliaaz1.after-hours-decline.plist");
        Assert.Equal([$"launchctl bootout gui/501 {plistPath}"], runner.Calls);
        Assert.False(File.Exists(plistPath));
        Assert.False(start.IsEnabled());
    }

    [Fact]
    public void Linux_Enable_WritesUnitAndEnables()
    {
        var runner = new FakeRunner();
        var start = new LinuxBackgroundStart(_home, runner);

        var exe = Path.Combine(_home, "opt", "after-hours decline", "after-hours-decline");
        start.Enable(exe);

        var unitPath = Path.Combine(_home, ".config", "systemd", "user", "after-hours-decline.service");
        var expected = $$"""
            [Unit]
            Description=After-hours decline

            [Service]
            ExecStart="{{exe.Replace("\\", "\\\\")}}" run
            WorkingDirectory={{Path.GetDirectoryName(exe)}}
            Restart=on-failure
            RestartSec=60
            RestartPreventExitStatus=1

            [Install]
            WantedBy=default.target

            """;
        Assert.Equal(expected.ReplaceLineEndings("\n"), File.ReadAllText(unitPath));
        Assert.Equal(
            ["systemctl --user daemon-reload", "systemctl --user enable after-hours-decline.service", "systemctl --user restart after-hours-decline.service"],
            runner.Calls);
        Assert.True(start.IsEnabled());
    }

    [Fact]
    public void Linux_Disable_DisablesAndRemovesUnit()
    {
        var runner = new FakeRunner();
        var start = new LinuxBackgroundStart(_home, runner);
        start.Enable("/opt/after-hours-decline");
        runner.Calls.Clear();

        start.Disable();

        Assert.Equal(["systemctl --user disable --now after-hours-decline.service"], runner.Calls);
        Assert.False(start.IsEnabled());
    }

    [Fact]
    public void Mac_Disable_RemovesPlistEvenWhenBootoutFails()
    {
        var runner = new FakeRunner();
        var start = new MacBackgroundStart(_home, () => 501, runner);
        start.Enable("/opt/after-hours-decline");
        runner.FailOn = "bootout";

        start.Disable();

        Assert.False(start.IsEnabled());
    }

    [Fact]
    public void Mac_Enable_BootsOutFirstAndIgnoresItsFailure()
    {
        var runner = new FakeRunner { FailOn = "bootout" };
        var start = new MacBackgroundStart(_home, () => 501, runner);

        start.Enable("/opt/after-hours-decline");

        Assert.StartsWith("launchctl bootout gui/501 ", runner.Calls[0]);
        Assert.StartsWith("launchctl bootstrap gui/501 ", runner.Calls[1]);
        Assert.True(start.IsEnabled());
    }

    [Fact]
    public void Linux_Unit_EscapesSpecialCharacters()
    {
        var start = new LinuxBackgroundStart(_home, new FakeRunner());

        start.Enable(Path.Combine(_home, "a%b", "c$d\"e", "after-hours-decline"));

        var text = File.ReadAllText(Path.Combine(_home, ".config", "systemd", "user", "after-hours-decline.service"));
        Assert.Contains("a%%b", text);
        Assert.Contains("c$$d\\\"e", text);
        Assert.Contains("RestartPreventExitStatus=1", text);
    }

    [Fact]
    public void Windows_Read_GivesThePathWithSpaces()
    {
        var key = new FakeRunKey();
        var start = new WindowsBackgroundStart(key);
        const string exe = @"C:\Program Files\After Hours Decline (copy)\after-hours-decline.exe";

        Assert.Null(start.Read());
        start.Enable(exe);

        Assert.Equal(exe, start.Read()!.ExePath);
        Assert.False(start.StartsAndStops);
    }

    [Fact]
    public void Windows_Read_UnquotedCommand_GivesTheFirstWord()
    {
        var key = new FakeRunKey { Values = { ["AfterHoursDecline"] = @"C:\Tools\after-hours-decline.exe run --hidden" } };

        Assert.Equal(@"C:\Tools\after-hours-decline.exe", new WindowsBackgroundStart(key).Read()!.ExePath);
    }

    [Fact]
    public void Windows_Read_EmptyCommand_IsAnEntryWithoutAPath()
    {
        var key = new FakeRunKey { Values = { ["AfterHoursDecline"] = "\"\" run" } };

        var entry = new WindowsBackgroundStart(key).Read();

        Assert.NotNull(entry);
        Assert.Null(entry.ExePath);
    }

    [Fact]
    public void Mac_Read_GivesThePathWithXmlCharactersAndSpaces()
    {
        var start = new MacBackgroundStart(_home, () => 501, new FakeRunner());
        var exe = Path.Combine(_home, "Apps & <Tools>", "Calendar \"Padding\" 'copy'", "after-hours-decline");

        Assert.Null(start.Read());
        start.Enable(exe);

        Assert.Equal(exe, start.Read()!.ExePath);
        Assert.True(start.StartsAndStops);
    }

    [Fact]
    public void Mac_Read_PlistItCannotRead_IsAnEntryWithoutAPath()
    {
        var plist = Path.Combine(_home, "Library", "LaunchAgents", "io.github.juliaaz1.after-hours-decline.plist");
        Directory.CreateDirectory(Path.GetDirectoryName(plist)!);
        File.WriteAllText(plist, "not a plist <");

        var entry = new MacBackgroundStart(_home, () => 501, new FakeRunner()).Read();

        Assert.NotNull(entry);
        Assert.Null(entry.ExePath);
    }

    [Theory]
    [InlineData("after-hours decline", "after-hours-decline")]
    [InlineData("a%b", "c$d\"e")]
    [InlineData(@"back\slash", "100% $HOME")]
    public void Linux_Read_GivesThePathBackThroughTheEscapes(string folder, string name)
    {
        var start = new LinuxBackgroundStart(_home, new FakeRunner());
        var exe = "/opt/" + folder + "/" + name;

        Assert.Null(start.Read());
        start.Enable(exe);

        Assert.Equal(exe, start.Read()!.ExePath);
        Assert.True(start.StartsAndStops);
    }

    [Fact]
    public void Linux_Read_UnitWithoutExecStart_IsAnEntryWithoutAPath()
    {
        var unit = Path.Combine(_home, ".config", "systemd", "user", "after-hours-decline.service");
        Directory.CreateDirectory(Path.GetDirectoryName(unit)!);
        File.WriteAllText(unit, "[Service]" + Environment.NewLine);

        var entry = new LinuxBackgroundStart(_home, new FakeRunner()).Read();

        Assert.NotNull(entry);
        Assert.Null(entry.ExePath);
    }

    private static readonly Dictionary<string, string> AwkwardValues = new()
    {
        ["AHD_SETTINGS"] = "/Users/me/My Files/settings.yaml",
        ["XML_CHARS"] = "a & b < c > d \" e ' f",
        ["SHELL_CHARS"] = "back\\slash \"quote\" `tick` $HOME ${X} 100%",
        ["LINES"] = "one\ntwo\r\nthree",
        ["OTHER_BREAKS"] = string.Join("x", (char)0x85, (char)0x2028, (char)0x2029),
        ["SPACES"] = "  padded  ",
        ["EMPTY_LOOKING"] = "#not a comment"
    };

    [Fact]
    public void Mac_Plist_WritesTheVariablesInEnvironmentVariables()
    {
        var text = MacBackgroundStart.PlistText(
            "/opt/after-hours-decline", new Dictionary<string, string> { ["AHD_SETTINGS"] = "/a/settings.yaml", ["AHD_MS_TENANT"] = "https://x?a=1&b=2" });

        Assert.Contains(
            "  <key>EnvironmentVariables</key>\n  <dict>\n"
            + "    <key>AHD_MS_TENANT</key>\n    <string>https://x?a=1&amp;b=2</string>\n"
            + "    <key>AHD_SETTINGS</key>\n    <string>/a/settings.yaml</string>\n"
            + "  </dict>\n  <key>RunAtLoad</key>",
            text);
    }

    [Fact]
    public void Mac_Plist_NoVariables_HasNoEnvironmentVariables()
    {
        Assert.DoesNotContain("EnvironmentVariables", MacBackgroundStart.PlistText("/opt/after-hours-decline", new Dictionary<string, string>()));
    }

    [Fact]
    public void Mac_Read_GivesTheVariablesBackThroughTheEscapes()
    {
        var start = new MacBackgroundStart(_home, () => 501, new FakeRunner());

        start.Enable("/opt/after-hours-decline", AwkwardValues);

        Assert.Equal(AwkwardValues, start.Read()!.Environment);
    }

    [Fact]
    public void Mac_Enable_VariableWithCharacterXmlCannotHold_RefusesNamingIt()
    {
        var start = new MacBackgroundStart(_home, () => 501, new FakeRunner());

        var ex = Assert.Throws<DeclineConfigurationException>(
            () => start.Enable("/opt/after-hours-decline", new Dictionary<string, string> { ["BAD_ONE"] = "a\u0001b" }));

        Assert.Contains("BAD_ONE", ex.Message);
        Assert.False(start.IsEnabled());
    }

    [Fact]
    public void Mac_Enable_WritesThePlistForThisUserOnly()
    {
        if (OperatingSystem.IsWindows())
        {
            return;
        }
        var start = new MacBackgroundStart(_home, () => 501, new FakeRunner());

        start.Enable("/opt/after-hours-decline", AwkwardValues);

        var plist = Path.Combine(_home, "Library", "LaunchAgents", "io.github.juliaaz1.after-hours-decline.plist");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(plist));
    }

    [Fact]
    public void Mac_StartNow_KickstartsTheJob()
    {
        var runner = new FakeRunner();

        new MacBackgroundStart(_home, () => 501, runner).StartNow();

        Assert.Equal(["launchctl kickstart gui/501/io.github.juliaaz1.after-hours-decline"], runner.Calls);
    }

    [Fact]
    public void Mac_StartNow_JobNotLoaded_LoadsIt()
    {
        var runner = new FakeRunner { FailOn = "kickstart" };

        new MacBackgroundStart(_home, () => 501, runner).StartNow();

        var plist = Path.Combine(_home, "Library", "LaunchAgents", "io.github.juliaaz1.after-hours-decline.plist");
        Assert.Equal($"launchctl bootstrap gui/501 {plist}", runner.Calls[1]);
    }

    [Fact]
    public void Linux_EnvironmentFile_EscapesInsideDoubleQuotes()
    {
        var text = LinuxBackgroundStart.EnvironmentFileText(
            new Dictionary<string, string> { ["B"] = "a\\b \"c\" `d` $e %f", ["A"] = "plain" });

        Assert.EndsWith("A=\"plain\"\nB=\"a\\\\b \\\"c\\\" \\`d\\` \\$e %f\"\n", text);
        Assert.StartsWith("#", text);
    }

    [Fact]
    public void Linux_EnvironmentFile_ReadsBackEveryValue()
    {
        Assert.Equal(AwkwardValues, LinuxBackgroundStart.ParseEnvironmentFile(LinuxBackgroundStart.EnvironmentFileText(AwkwardValues)));
    }

    [Fact]
    public void Linux_ParseEnvironmentFile_ReadsPlainValuesAndSkipsComments()
    {
        var values = LinuxBackgroundStart.ParseEnvironmentFile("# note\n\nA=one two \nB = \"x\\ny\"\nnot an assignment\n");

        Assert.Equal(new Dictionary<string, string> { ["A"] = "one two", ["B"] = "x\\ny" }, values);
    }

    [Fact]
    public void Linux_Unit_PointsAtTheEnvironmentFileWithPercentEscaped()
    {
        var text = LinuxBackgroundStart.UnitText("/opt/after-hours-decline", "/home/me/100%/after-hours-decline.env");

        Assert.Contains("\nEnvironmentFile=/home/me/100%%/after-hours-decline.env\nRestart=on-failure\n", text);
    }

    [Fact]
    public void Linux_Enable_WritesTheVariablesNextToTheUnitAndReadsThemBack()
    {
        var start = new LinuxBackgroundStart(_home, new FakeRunner());

        start.Enable("/opt/after-hours-decline", AwkwardValues);

        var folder = Path.Combine(_home, ".config", "systemd", "user");
        Assert.True(File.Exists(Path.Combine(folder, "after-hours-decline.env")));
        Assert.Contains("EnvironmentFile=", File.ReadAllText(Path.Combine(folder, "after-hours-decline.service")));
        Assert.Equal(AwkwardValues, start.Read()!.Environment);
        if (!OperatingSystem.IsWindows())
        {
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(Path.Combine(folder, "after-hours-decline.env")));
        }
    }

    [Fact]
    public void Linux_Disable_RemovesTheEnvironmentFile()
    {
        var start = new LinuxBackgroundStart(_home, new FakeRunner());
        start.Enable("/opt/after-hours-decline", AwkwardValues);

        start.Disable();

        Assert.False(File.Exists(Path.Combine(_home, ".config", "systemd", "user", "after-hours-decline.env")));
    }

    [Fact]
    public void Linux_Enable_NoVariables_HasNoEnvironmentFile()
    {
        var start = new LinuxBackgroundStart(_home, new FakeRunner());
        start.Enable("/opt/after-hours-decline", AwkwardValues);

        start.Enable("/opt/after-hours-decline");

        Assert.False(File.Exists(Path.Combine(_home, ".config", "systemd", "user", "after-hours-decline.env")));
        Assert.Null(start.Read()!.Environment);
    }

    [Fact]
    public void Linux_StartNow_StartsTheUnit()
    {
        var runner = new FakeRunner();

        new LinuxBackgroundStart(_home, runner).StartNow();

        Assert.Equal(["systemctl --user start after-hours-decline.service"], runner.Calls);
    }

    [Fact]
    public void Windows_StartNow_IsNotSupported()
    {
        Assert.Throws<PlatformNotSupportedException>(() => new WindowsBackgroundStart(new FakeRunKey()).StartNow());
        Assert.False(new WindowsBackgroundStart(new FakeRunKey()).CarriesEnvironment);
    }

    [UnixFact]
    [System.Runtime.Versioning.UnsupportedOSPlatform("windows")]
    public void EnvFile_IsPrivate()
    {
        var start = new LinuxBackgroundStart(_home, new FakeRunner());

        start.Enable("/opt/after-hours-decline", AwkwardValues);

        var envFile = Path.Combine(_home, ".config", "systemd", "user", "after-hours-decline.env");
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(envFile));
    }

    [Fact]
    public void Windows_Enable_UsesTheAfterHoursDeclineNames()
    {
        Assert.Equal("AfterHoursDecline", BackgroundConstants.RunKeyValueName);
        Assert.Equal("AHD_", BackgroundConstants.VariablePrefix);
        Assert.Equal("after-hours-decline.service", BackgroundConstants.SystemdUnitName);
        Assert.Equal("io.github.juliaaz1.after-hours-decline", BackgroundConstants.LaunchAgentLabel);
    }
}
