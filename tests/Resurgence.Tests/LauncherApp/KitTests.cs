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

    // #971: a port that another program holds refuses the forwarder's start (the real bind failure, on a port Windows chose); the state ends when the program lets go and the start is made again
    [Fact]
    public async Task AForwarderThatCouldNotBindIsDownUntilItsPortIsFree()
    {
        var holder = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        holder.Start();
        var kit = new LauncherKit(new Uri("https://example.test"));
        var settings = new KitSettings(new Uri("https://example.test"), ["example.test"]);
        kit.Ports = (0, ((System.Net.IPEndPoint)holder.LocalEndpoint).Port); // no certificate: no HTTPS listener, only the busy one
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => kit.Run(settings));
            Assert.True(kit.PortHeld(false));
            holder.Stop();
            Assert.True(kit.PortHeld(false)); // only looking changes nothing
            await kit.Run(settings);
            Assert.False(kit.PortHeld(false));
        }
        finally { holder.Stop(); await kit.Stop(); }
    }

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

    // #650: each way the hosts edit can fail says its own cause and ends by asking for the action that failed. A folder in place of the file makes the player's own write fail like a missing right does.
    static string Fixture() => Directory.CreateTempSubdirectory("hosts650").FullName;

    static string Again(bool on) => Kit.S(on ? "Kit.HostsAgainSetUp" : "Kit.HostsAgainRemove");

    static InvalidOperationException Fails(string path, Action<bool> elevate, Func<IEnumerable<string>> products, bool on = true) =>
        Assert.Throws<InvalidOperationException>(() => Kit.SetHosts(on, on ? ["a.test"] : null, path, elevate, products));

    static Action<bool> Throws(Exception e) => _ => throw e;

    [Fact]
    public void CancellingTheWindowsPromptSaysSo()
    {
        var path = Fixture();
        try { Assert.Equal(Kit.S("Kit.HostsRefused"), Fails(path, Throws(new System.ComponentModel.Win32Exception(1223)), () => ["Av"]).Message); }
        finally { Directory.Delete(path); }
    }

    // a policy that denies the elevation, or an exe that cannot start, is not a refusal: the player saw no window
    [Theory]
    [InlineData(5)]
    [InlineData(2)]
    public void AnotherElevationErrorIsNotCalledARefusal(int code)
    {
        var path = Fixture();
        try { Assert.Equal(Kit.S("Kit.HostsBlocked") + " " + Again(true), Fails(path, Throws(new System.ComponentModel.Win32Exception(code)), () => []).Message); }
        finally { Directory.Delete(path); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AReadOnlyFileSaysSoWithoutAskingForAdministratorRightsAndEndsWithItsAction(bool on)
    {
        var path = Path.Combine(Fixture(), "hosts");
        File.WriteAllText(path, on ? "# mine\r\n" : Hosts.Add("", ["a.test"])); // setup has a block to add; remove has one to take out
        File.SetAttributes(path, FileAttributes.ReadOnly);
        try { Assert.Equal(Kit.F("Kit.HostsReadOnly", path) + " " + Again(on), Fails(path, Throws(new Xunit.Sdk.XunitException("elevated")), () => [], on).Message); }
        finally { File.SetAttributes(path, FileAttributes.Normal); Directory.Delete(Path.GetDirectoryName(path)!, true); }
    }

    [Fact]
    public void ABlockThatDoesNotStayBlamesASecurityProgramAndNamesWhatWindowsReports()
    {
        var path = Fixture();
        try
        {
            var end = " " + Again(true);
            var named = Fails(path, _ => { }, () => ["Alpha AV", "Beta Shield", "Alpha AV"]).Message;
            Assert.Equal(Kit.S("Kit.HostsBlocked") + " " + Kit.F("Kit.HostsProducts", "Alpha AV, Beta Shield") + end, named);
            Assert.Equal(Kit.S("Kit.HostsBlocked") + end, Fails(path, _ => { }, () => []).Message);
            Assert.Equal(Kit.S("Kit.HostsBlocked") + end, Fails(path, _ => { }, () => throw new InvalidOperationException("no WMI")).Message); // the names are only a hint
        }
        finally { Directory.Delete(path); }
    }

    [Fact]
    public void AnElevatedEditThatLandsIsNotAnError()
    {
        var path = Fixture();
        try
        {
            Action<bool> elevated = _ => { Directory.Delete(path); File.WriteAllText(path, Hosts.Add("", ["a.test"])); };
            Kit.SetHosts(true, ["a.test"], path, elevated, () => []);
            Assert.True(Hosts.Has(Hosts.Read(path)));
        }
        finally { if (Directory.Exists(path)) Directory.Delete(path); else File.Delete(path); }
    }
}
