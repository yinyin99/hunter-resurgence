using Resurgence.Services;
using Resurgence.Launcher;
using static Resurgence.Tests.LauncherApp.Files;

namespace Resurgence.Tests.LauncherApp;

/// <summary>The game's graphics and options files and the settings dialog's service, on temp files.</summary>
public class GameFilesTests
{
    [Fact]
    public void OnlyTheErrorReportingThatNamesAClientProcessIsEnded()
    {
        (int, string?)[] wer =
        [
            (1, "C:\\Windows\\system32\\WerFault.exe -u -p 4242 -s 880"),
            (2, "WerFault.exe -u -p 42420 -s 880"), // another process whose id starts with the same digits
            (3, "WerFault.exe -u -p 99 -s 880"),
            (4, "WerFault.exe -pip 4242"),
            (5, null),
            (6, "WerFault.exe -p 7 -s 1"),
        ];
        Assert.Equal([(4242, 1), (7, 6)], GameFiles.ErrorReportingOf([4242, 7], wer));
        Assert.Empty(GameFiles.ErrorReportingOf([], wer));
    }

    [Fact]
    public async Task GraphicsAndOptionsFilesAreEditedInPlaceAndTheDialogServiceUsesThem()
    {
        using var temp = new TempDir("resurgence-test-");
        var root = temp.Path;
        // settings.json with placeholder values
        File.WriteAllText(Path.Combine(root, "bad.json"), """{"steam_app_id":"<steam-app-id>","client_exe":"..\\evil.exe"}""");
        var s = Settings.Load(Path.Combine(root, "gs.json").Also(p => File.WriteAllText(p, """{"graphics_file":"g.cfg","options_file":"sub\\o.bin","options_key_prefix":"fake_"}""")));
        Assert.True(s is { GraphicsFile: "g.cfg", OptionsFile: @"sub\o.bin", OptionsKeyPrefix: "fake_" }, "settings.json: graphics file, options file and key prefix");
        Assert.True(Settings.Load(Path.Combine(root, "bad.json")) is { GraphicsFile: null, OptionsFile: null, OptionsKeyPrefix: null }, "placeholders: those parts are not configured");
        Assert.True(Settings.Load(Path.Combine(root, "su.json").Also(p => File.WriteAllText(p, """{"server_url":"https://community.example.test"}"""))).ServerUrl == new Uri("https://community.example.test"), "server_url: an https address");
        foreach (var url in new[] { "http://community.example.test", "ftp://community.example.test", "not a url" })
            Assert.True(Settings.Load(Path.Combine(root, "su.json").Also(p => File.WriteAllText(p, $$"""{"server_url":"{{url}}"}"""))).ServerUrl is null, $"server_url {url}: not configured");
        Assert.NotNull(Settings.Load(Path.Combine(root, "su.json").Also(p => File.WriteAllText(p, """{"server_url":"http://localhost:5080"}"""))).ServerUrl); // http on this PC
        Assert.True(!GameFiles.ClientRunning(null) && !GameFiles.ClientRunning("no-such-client.exe"), "client not running: false");
        Assert.True(GameFiles.ClientRunning(Path.GetFileName(Environment.ProcessPath)), "a running process of that name: true");

        // graphics file: odd spacing on the mode line, unknown lines 10+, CRLF
        var g = Path.Combine(root, "gfx", "g.cfg");
        const string gfx = "129\r\n0\r\n1920  1080   60\r\n2\r\n0\r\n0\r\n0\r\n0\r\n0\r\n5 6 7\r\nnote  line\r\n\r\n";
        Write(g, gfx);
        var (gs, problem) = GameFiles.ReadGraphics(g);
        Assert.True(problem == FileProblem.None && gs is { Fullscreen: false, Width: 1920, Height: 1080, Hz: 60, Scene: 2, Texture: 0, Msaa: 0, Aniso: 0, Vsync: false }, "graphics file read");
        gs!.Scene = 3; gs.Width = 1280; gs.Vsync = true;
        GameFiles.WriteGraphics(g, gs);
        Assert.True(Bytes(g) == gfx.Replace("1920  1080   60", "1280  1080   60").Replace("\r\n2\r\n", "\r\n3\r\n").Replace("0\r\n5 6 7", "1\r\n5 6 7"), "graphics write changes only the edited values and keeps spacing, line ends and lines 10+");
        Assert.True(Bytes(g + GameFiles.BackupSuffix) == gfx, "first write made a copy of the original");
        gs.Scene = 0;
        GameFiles.WriteGraphics(g, gs);
        Assert.True(Bytes(g + GameFiles.BackupSuffix) == gfx && !File.Exists(g + ".resurgence-tmp"), "later writes never overwrite the copy and leave no temp file");
        var stamp = File.GetLastWriteTimeUtc(g);
        Thread.Sleep(30);
        GameFiles.WriteGraphics(g, GameFiles.ReadGraphics(g).Value!);
        Assert.True(File.GetLastWriteTimeUtc(g) == stamp, "writing unchanged values touches nothing");

        var bad = Path.Combine(root, "gfx", "bad.cfg");
        const string badText = "130\r\n0\r\n1920 1080 60\r\n2\r\n0\r\n0\r\n0\r\n0\r\n0\r\n";
        Write(bad, badText);
        Assert.True(GameFiles.ReadGraphics(bad).Problem == FileProblem.BadFormat, "wrong format marker: not read");
        var refused = false;
        try { GameFiles.WriteGraphics(bad, gs); } catch (InvalidDataException) { refused = true; }
        Assert.True(refused && Bytes(bad) == badText && !File.Exists(bad + GameFiles.BackupSuffix), "wrong format marker: write refused, file and folder untouched");
        Assert.True(GameFiles.ReadGraphics(Path.Combine(root, "gfx", "absent.cfg")).Problem == FileProblem.Missing, "missing graphics file");

        await GameSettingsDialog(root, s with { GraphicsFile = @"gfx\g.cfg", OptionsFile = null });
    }

    // PL3: these values end up in file paths
    [Theory]
    [InlineData("""{"steam_app_id":"12ab","client_exe":"C:\\x.exe","graphics_file":"/abs","options_file":"a/../b"}""")]
    [InlineData("not json")]
    [InlineData("[]")]
    public void SettingsWithUnsafeValuesOrNoObjectAreNotConfigured(string json)
    {
        using var temp = new TempDir("resurgence-test-");
        var path = Path.Combine(temp.Path, "s.json").Also(p => File.WriteAllText(p, json));
        Assert.Equal(new Settings(null, null), Settings.Load(path));
    }

    [Fact]
    public void ADigitsOnlyAppIdIsKept()
    {
        using var temp = new TempDir("resurgence-test-");
        Assert.Equal("4711", Settings.Load(Path.Combine(temp.Path, "s.json").Also(p => File.WriteAllText(p, """{"steam_app_id":"4711"}"""))).SteamAppId);
    }

    const string Good = "129\n0\n1920 1080 60\n2\n0\n0\n0\n0\n0\n";

    // PL4: the format check guards writes to the game's own files
    [Theory]
    [InlineData("129\n0\n1920 1080 60\n4\n0\n0\n0\n0\n0\n")]   // scene 4
    [InlineData("129\n0\n1920 1080 60\n2\n3\n0\n0\n0\n0\n")]   // texture 3
    [InlineData("129\n0\n1920 1080 60\n2\n0\n0\n0\n6\n0\n")]   // aniso 6
    [InlineData("129\n2\n1920 1080 60\n2\n0\n0\n0\n0\n0\n")]   // fullscreen 2
    [InlineData("129\n0\n0 1080 60\n2\n0\n0\n0\n0\n0\n")]      // width 0
    [InlineData("129\n0\n1920 1080 60\n2\n0\n0\n0\n0\n")]       // 8 lines
    [InlineData("129\n0\n1920 1080 60\nx\n0\n0\n0\n0\n0\n")]   // not a number
    public void AGraphicsFileOutsideTheKnownRangesIsRefusedAndLeftAlone(string text)
    {
        using var temp = new TempDir("resurgence-test-");
        var path = Path.Combine(temp.Path, "g.cfg");
        Write(path, text);
        Assert.Equal(FileProblem.BadFormat, GameFiles.ReadGraphics(path).Problem);
        Assert.Throws<InvalidDataException>(() => GameFiles.WriteGraphics(path, new GraphicsSettings { Width = 1, Height = 1, Hz = 1 }));
        Assert.Equal(text, Bytes(path));
        Assert.False(File.Exists(path + GameFiles.BackupSuffix));
    }

    [Fact]
    public void AnLfOnlyGraphicsFileRoundTripsByteForByte()
    {
        using var temp = new TempDir("resurgence-test-");
        var path = Path.Combine(temp.Path, "g.cfg");
        Write(path, Good);
        GameFiles.WriteGraphics(path, GameFiles.ReadGraphics(path).Value!);
        Assert.Equal(Good, Bytes(path));
        Assert.False(File.Exists(path + GameFiles.BackupSuffix));
    }

    // #1648: only the 10th line's number changes; every other byte, the CRLF line ends and a short file stay
    [Theory]
    [InlineData("1", 0, "0")]
    [InlineData("0", 1, "1")]
    [InlineData("0", 0, "0")]
    public void WriteGraphicsChangesOnlyTheContextualHelpNumber(string before, int want, string after)
    {
        using var temp = new TempDir("resurgence-test-");
        var path = Path.Combine(temp.Path, "g.cfg");
        const string head = "129\r\n0\r\n1920  1080   60\r\n2\r\n0\r\n0\r\n0\r\n0\r\n0\r\n";
        Write(path, head + before + "\r\n1\r\nnote  line\r\n");
        var g = GameFiles.ReadGraphics(path).Value!;
        Assert.Equal(int.Parse(before), g.ContextualHelp);
        g.ContextualHelp = want;
        GameFiles.WriteGraphics(path, g);
        Assert.Equal(head + after + "\r\n1\r\nnote  line\r\n", Bytes(path));
    }

    [Fact]
    public void WriteGraphicsAddsNoContextualHelpLineToAShortFile()
    {
        using var temp = new TempDir("resurgence-test-");
        var path = Path.Combine(temp.Path, "g.cfg");
        const string text = "129\r\n0\r\n1920 1080 60\r\n2\r\n0\r\n0\r\n0\r\n0\r\n0\r\n";
        Write(path, text);
        var g = GameFiles.ReadGraphics(path).Value!;
        Assert.Null(g.ContextualHelp);
        g.ContextualHelp = 1;
        GameFiles.WriteGraphics(path, g);
        Assert.Equal(text, Bytes(path));
    }

    [Fact]
    public void CreateGraphicsDefaultsTheContextualHelpLineToOn()
    {
        using var temp = new TempDir("resurgence-test-");
        var (on, off) = (Path.Combine(temp.Path, "on.cfg"), Path.Combine(temp.Path, "off.cfg"));
        GameFiles.CreateGraphics(on, new() { Width = 1, Height = 1, Hz = 1 });
        GameFiles.CreateGraphics(off, new() { Width = 1, Height = 1, Hz = 1, ContextualHelp = 0 });
        Assert.Equal((1, 0), (GameFiles.ReadGraphics(on).Value!.ContextualHelp, GameFiles.ReadGraphics(off).Value!.ContextualHelp));
        Assert.Equal("129\r\n0\r\n1 1 1\r\n0\r\n0\r\n0\r\n0\r\n0\r\n0\r\n1\r\n0\r\n0\r\n", Bytes(on));
        // a value that equals the old line placeholder (-1) is written as itself, never as the resolution
        var odd = Path.Combine(temp.Path, "odd.cfg");
        GameFiles.CreateGraphics(odd, new() { Width = 1, Height = 1, Hz = 1, ContextualHelp = -1 });
        Assert.Equal("-1", Bytes(odd).Split("\r\n")[9]);
    }

    // the dialog's service on the files written above (root is its %APPDATA%)
    static async Task GameSettingsDialog(string root, Settings s)
    {
        var prefs = new Prefs();
        var saves = 0;
        var svc = new GameSettingsService(s, prefs, root, () => saves++);
        var read = await svc.ReadAsync();
        Assert.True(read.Error is null && read.Options is { Scene: 0, Aniso: 0, ContextualHelp: true } && read.Resolutions.Contains(read.Options.Resolution), "dialog: reads the graphics file, adds the current mode to the list");
        Assert.True(await svc.FirstStartAsync(), "dialog: first start until the settings were saved");
        var g = new GraphicsSettings { Aniso = 0, Width = 1, Height = 1, Hz = 1 };
        Assert.True(GameSettingsService.ToOptions(g, DisplayMode.Windowed).Aniso == 0 && GameSettingsService.ToGraphics(g, GameSettingsService.ToOptions(g, DisplayMode.Windowed)).Aniso == 0, "dialog: Default anisotropic filtering stays Default when untouched");
        Assert.True(GameSettingsService.ToGraphics(g, GameSettingsService.ToOptions(g, DisplayMode.Windowed) with { Aniso = 2 }).Aniso == 3 && GameSettingsService.ToOptions(g with { Aniso = 5 }, DisplayMode.Windowed).Aniso == 4, "dialog: list position and file value differ by one");
        var saved = await svc.SaveAsync(read.Options with { Scene = 3, Display = DisplayMode.Fullscreen });
        var firstStart = await svc.FirstStartAsync();
        Assert.True(saved.Ok && saves == 1 && prefs.GameSettingsSaved && !firstStart, "dialog: save writes the file and remembers it");
        Assert.True((await svc.ReadAsync()).Options is { Scene: 3, Display: DisplayMode.Fullscreen }, "dialog: reads back what was saved");
        Assert.True((await new GameSettingsService(new Settings(null, null), new Prefs(), root, () => { }).ReadAsync()).Error == "GameSettings.NotConfigured", "dialog: not configured is reported");
    }
}
