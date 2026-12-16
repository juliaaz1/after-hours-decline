using AfterHoursDecline.Window;

namespace AfterHoursDecline.Tests;

public sealed class SettingsWindowTests
{
    private const string Nonce = "0123456789abcdef";

    [Fact]
    public void BridgeNonce_IsRandomAndComparedExactly()
    {
        var first = BridgeNonce.Create();
        var second = BridgeNonce.Create();

        Assert.Matches("^[0-9a-f]{64}$", first);
        Assert.NotEqual(first, second);
        Assert.True(BridgeNonce.Matches(first, first));
        Assert.False(BridgeNonce.Matches(first, second));
        Assert.False(BridgeNonce.Matches(first, null));
        Assert.False(BridgeNonce.Matches(first, first[..^1]));
    }

    [Fact]
    public void Page_CarriesTheNonce()
    {
        using var stream = SettingsWindow.OpenResource(
            typeof(SettingsWindow).Assembly, "app://ui/index.html", Nonce, out var contentType);

        var html = new StreamReader(stream!).ReadToEnd();
        Assert.Equal("text/html", contentType);
        Assert.Contains($"""<meta name="bridge-nonce" content="{Nonce}">""", html);
        Assert.DoesNotContain(WindowConstants.NoncePlaceholder, html);
    }

    [Fact]
    public void Page_HasTheContentSecurityPolicy()
    {
        using var stream = SettingsWindow.OpenResource(
            typeof(SettingsWindow).Assembly, "app://ui/index.html", Nonce, out _);

        var html = new StreamReader(stream!).ReadToEnd();
        Assert.Contains(
            """content="default-src 'none'; style-src 'self'; script-src 'self'; font-src 'self'; img-src 'self' data:; form-action 'none'; base-uri 'none'">""",
            html);
    }

    [Fact]
    public void OtherFiles_AreServedUnchanged()
    {
        using var stream = SettingsWindow.OpenResource(typeof(SettingsWindow).Assembly, "app://ui/bridge.js", Nonce, out var contentType);

        var script = new StreamReader(stream!).ReadToEnd();
        Assert.Equal("text/javascript", contentType);
        Assert.DoesNotContain(Nonce, script);
    }

    [Fact]
    public void Page_EveryFileItLoads_IsServed()
    {
        var html = PageFile("index.html");
        var files = System.Text.RegularExpressions.Regex.Matches(html, @"(?:src|href)=""([^""]+)""").Select(m => m.Groups[1].Value).ToList();

        Assert.Contains("bridge.js", files);
        Assert.Contains("app.css", files);
        foreach (var file in files)
        {
            using var stream = SettingsWindow.OpenResource(typeof(SettingsWindow).Assembly, "app://ui/" + file, Nonce, out _);
            Assert.True(stream is not null, file);
        }
    }

    [Fact]
    public void Page_HasNoInlineScriptOrStyle()
    {
        var html = PageFile("index.html");

        Assert.DoesNotMatch("""<script(?![^>]*\bsrc=)""", html);
        Assert.DoesNotContain("<style", html);
        Assert.DoesNotMatch("""\sstyle=""", html);
        Assert.DoesNotMatch("""\son[a-z]+=""", html);
    }

    [Fact]
    public void PageScripts_WriteTextOnlyAndLogNothing()
    {
        foreach (var name in PageScripts())
        {
            var script = PageFile(name);
            Assert.DoesNotContain("innerHTML", script);
            Assert.DoesNotContain("outerHTML", script);
            Assert.DoesNotContain("insertAdjacentHTML", script);
            Assert.DoesNotContain("document.write", script);
            Assert.DoesNotContain("console.", script);
            Assert.DoesNotContain("eval(", script);
            Assert.DoesNotMatch("""\bstyle\s*:""", script);
        }
    }

    internal static IEnumerable<string> PageScripts() =>
        typeof(SettingsWindow).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(WindowConstants.ResourcePrefix, StringComparison.Ordinal) && n.EndsWith(".js", StringComparison.Ordinal))
            .Select(n => n[WindowConstants.ResourcePrefix.Length..]);

    internal static string PageFile(string name)
    {
        using var stream = SettingsWindow.OpenResource(typeof(SettingsWindow).Assembly, "app://ui/" + name, Nonce, out _);
        return new StreamReader(stream!).ReadToEnd();
    }

    [Fact]
    public void WindowTitle_AndSizes_AreTheOnesForThisApp()
    {
        Assert.Equal("After-hours decline settings", WindowConstants.WindowTitle);
        Assert.Equal((1200, 800), (WindowConstants.WindowWidth, WindowConstants.WindowHeight));
        Assert.Equal((900, 640), (WindowConstants.WindowMinWidth, WindowConstants.WindowMinHeight));
        Assert.Equal("AfterHoursDecline.Ui.", WindowConstants.ResourcePrefix);
    }

    [Fact]
    public void NoScreen_LinuxWithoutADisplay_GivesTheMessage()
    {
        Assert.Equal(WindowConstants.NoScreen, SettingsWindow.NoScreenMessage(true, _ => null));
        Assert.Contains("settings.yaml", WindowConstants.NoScreen);
        Assert.Contains("settings.example.yaml", WindowConstants.NoScreen);
        Assert.DoesNotContain("docs/", WindowConstants.NoScreen);
    }

    [Theory]
    [InlineData("DISPLAY")]
    [InlineData("WAYLAND_DISPLAY")]
    public void NoScreen_LinuxWithADisplay_IsFine(string variable)
    {
        Assert.Null(SettingsWindow.NoScreenMessage(true, name => name == variable ? ":0" : null));
    }

    [Fact]
    public void NoScreen_OtherSystems_AreFine()
    {
        Assert.Null(SettingsWindow.NoScreenMessage(false, _ => null));
    }

    [Fact]
    public void HoldClose_NothingUnsaved_LetsTheWindowClose()
    {
        var asking = 0;
        var asked = false;

        var hold = SettingsWindow.HoldClose(() => false, ref asking, () => asked = true, new StringWriter());

        Assert.False(hold);
        Assert.False(asked);
    }

    [Fact]
    public void HoldClose_UnsavedChanges_AsksOnceThenLetsTheWindowClose()
    {
        var asking = 0;
        var asks = 0;

        var first = SettingsWindow.HoldClose(() => true, ref asking, () => asks++, new StringWriter());
        var second = SettingsWindow.HoldClose(() => true, ref asking, () => asks++, new StringWriter());

        Assert.True(first);
        Assert.False(second);
        Assert.Equal(1, asks);
    }

    [Fact]
    public void HoldClose_CheckFails_LetsTheWindowCloseAndSaysWhy()
    {
        var asking = 0;
        var error = new StringWriter();

        var hold = SettingsWindow.HoldClose(() => throw new InvalidOperationException("boom"), ref asking, () => { }, error);

        Assert.False(hold);
        Assert.Equal(WindowConstants.HandlerFailed + "boom" + Environment.NewLine, error.ToString());
    }

    [Fact]
    public void HoldClose_AskingFails_LetsTheWindowCloseAndSaysWhy()
    {
        var asking = 0;
        var error = new StringWriter();

        var hold = SettingsWindow.HoldClose(() => true, ref asking, () => throw new InvalidOperationException("boom"), error);

        Assert.False(hold);
        Assert.Contains("boom", error.ToString());
    }

    [Fact]
    public void TryOpenResource_BadUrl_ReturnsNullAndSaysWhy()
    {
        var error = new StringWriter();

        var stream = SettingsWindow.TryOpenResource(typeof(SettingsWindow).Assembly, "not a url", Nonce, error, out var contentType);

        Assert.Null(stream);
        Assert.Equal(WindowConstants.ContentTypeOther, contentType);
        Assert.StartsWith(WindowConstants.HandlerFailed, error.ToString());
    }

    [Fact]
    public void TryOpenResource_GoodUrl_ReturnsThePage()
    {
        var error = new StringWriter();

        using var stream = SettingsWindow.TryOpenResource(typeof(SettingsWindow).Assembly, "app://ui/index.html", Nonce, error, out var contentType);

        Assert.NotNull(stream);
        Assert.Equal(WindowConstants.ContentTypeHtml, contentType);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public void TryInvoke_ActionThrows_SaysWhyAndDoesNotThrow()
    {
        var error = new StringWriter();

        SettingsWindow.TryInvoke(() => throw new InvalidOperationException("boom"), error);

        Assert.Equal(WindowConstants.HandlerFailed + "boom" + Environment.NewLine, error.ToString());
    }
}
