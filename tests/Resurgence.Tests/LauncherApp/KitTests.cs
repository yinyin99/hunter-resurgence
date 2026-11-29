using Resurgence.Launcher;
using Resurgence.Services;

namespace Resurgence.Tests.LauncherApp;

public class KitTests
{
    [Theory]
    [InlineData("on", true)]
    [InlineData("off", false)]
    public void HostsOnAndOffAreTheElevatedCopy(string word, bool on) => Assert.Equal(on, Kit.HostsArgument(["--hosts", word]));

    // only exactly `--hosts on|off` may reach the elevated hosts edit; every other command line (Steam passes the game's path, Velopack its own flags) starts the launcher
    [Theory]
    [InlineData]
    [InlineData("--hosts")]
    [InlineData("--hosts", "sideways")]
    [InlineData("--hosts", "on", "off")]
    [InlineData("hosts", "on")]
    [InlineData("--HOSTS", "on")]
    [InlineData("--route=/store")]
    [InlineData("C:\\game\\client.exe")]
    public void EveryOtherCommandLineIsNotTheHostsEdit(params string[] args) => Assert.Null(Kit.HostsArgument(args));

    // #654: the forwarder has started (or failed, with its Problem) before this is asked; a direct start needs no setup, so none is offered, and a failed read offers it as before
    [Fact]
    public async Task ADirectStartOffersNoSetup()
    {
        var plan = new KitPlan([], "ca", "folder", "hosts", "no hosts block");
        var asked = 0;
        Func<Task<bool>> Direct(bool direct) => () => { asked++; return Task.FromResult(direct); };
        Assert.Null(await LauncherKit.Offer(plan, Direct(true), null));
        Assert.Same(plan, await LauncherKit.Offer(plan, Direct(false), null));
        Assert.Same(plan, await LauncherKit.Offer(plan, null, null));
        Assert.Same(plan, await LauncherKit.Offer(plan, () => throw new HttpRequestException("no route"), null));
        Assert.Null(await LauncherKit.Offer(null, Direct(false), null));
        Assert.Equal(2, asked); // nothing to offer: nothing asked
    }
}
