using Microsoft.Extensions.Logging.Abstractions;
using Resurgence.Launcher;
using Resurgence.Services.Mocks;

namespace Resurgence.Tests.LauncherApp;

/// <summary>The launcher's environment on a temporary prefs file and a temporary launcher log: its one kit and one install check, and the bridge built from it.</summary>
public sealed class LauncherEnvTests : IDisposable
{
    readonly TempDir tmp = new("launcherenv-");

    public void Dispose() => tmp.Dispose();

    LauncherEnv Env(out string exe)
    {
        var game = Path.Combine(tmp.Path, "game");
        Directory.CreateDirectory(game);
        exe = Path.Combine(game, "client.exe");
        File.WriteAllText(exe, "not the known exe");
        var env = new LauncherEnv(Path.Combine(tmp.Path, "launcher.json"), new LauncherLog(Path.Combine(tmp.Path, "launcher.log")))
        {
            Settings = new Settings("4711", "client.exe", ServerUrl: new Uri("http://127.0.0.1:1"), GameWebHost: "game.example.test"),
        };
        Assert.True(env.ChooseGameFolder(() => game).Ok);
        return env;
    }

    [Fact]
    public void TheEnvironmentHasOneKitAndOneInstallCheckAndAServerWithoutHttpsHasNoKit()
    {
        var env = Env(out _);
        Assert.Same(env.Kit, env.Kit);
        Assert.False(env.Kit.Available); // the kit needs an https server_url
        Assert.Same(env.Checks, env.Checks);
        Assert.Same(env.Direct, env.Direct);
    }

    [Fact]
    public void TheBridgeOfTheEnvironmentTellsItsGameFolderAndKeepsTheReportConsentInTheLaunchersChoices()
    {
        var env = Env(out var exe);
        var bridge = new LauncherBridge(env, NullLogger<MockLauncherBridge>.Instance, NullLogger<LauncherBridge>.Instance);

        Assert.Equal(Path.GetDirectoryName(exe), bridge.GameInstall.Folder);
        Assert.Equal("unset", bridge.ReportConsent);
        bridge.ReportConsent = "auto";
        Assert.Equal("auto", bridge.ReportConsent);
        Assert.Equal("auto", Prefs.Load(env.PrefsPath).ReportConsent);

        bridge.UseAutomaticGameFolder();
        Assert.Null(Prefs.Load(env.PrefsPath).GameFolder);
        Assert.Null(bridge.GameInstall.Folder);
    }
}
