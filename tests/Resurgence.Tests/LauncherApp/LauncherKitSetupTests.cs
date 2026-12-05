using System.Net;
using System.Net.Sockets;
using Microsoft.Win32;
using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

/// <summary>The player kit's start, setup and removal (<see cref="LauncherKit"/>) on a temporary hosts file, a temporary certificate folder and store, and a forwarder on ports Windows chose.</summary>
public sealed class LauncherKitSetupTests : IDisposable
{
    static readonly Uri Server = new("https://example.test");
    static readonly KitSettings Cfg = new(Server, ["api.example.test", "web.example.test"]);
    const string UserLines = "127.0.0.1 localhost\r\n# mine\r\n10.0.0.5 nas\r\n";

    readonly TempDir tmp = new("kitsetup-");
    readonly string store = "hunter-resurgence-test-" + Guid.NewGuid().ToString("N");
    readonly Pki.Place place;
    readonly string hosts;

    public LauncherKitSetupTests()
    {
        place = new(Path.Combine(tmp.Path, "kit"), store, store);
        hosts = Path.Combine(tmp.Path, "hosts");
        File.WriteAllText(hosts, UserLines);
    }

    public void Dispose()
    {
        Pki.Uninstall(place);
        Registry.CurrentUser.DeleteSubKeyTree(@"Software\Microsoft\SystemCertificates\" + store, false);
        tmp.Dispose();
    }

    LauncherKit NewKit(Func<KitSettings>? settings = null, Func<Task<bool>>? direct = null) =>
        new(Server, null, direct) { Ports = (0, 0), Settings = settings ?? (() => Cfg), Place = place, HostsPath = hosts, Elevate = _ => throw new InvalidOperationException("a test never asks for administrator rights") };

    [Fact]
    public async Task ASetupThatIsNotInPlaceIsOfferedWithTheReasonItIsNeeded()
    {
        var kit = NewKit();

        var noCert = await kit.StartAsync();
        Assert.NotNull(noCert);
        Assert.Equal((Cfg.Hosts, hosts, place.Dir), (noCert.Hosts, noCert.HostsFile, noCert.Folder));
        Assert.Equal(Pki.Check(Cfg.Hosts, DateTimeOffset.UtcNow, place), noCert.Notice);

        Pki.Install(Cfg.Hosts, DateTimeOffset.UtcNow, place);
        try
        {
            Assert.Equal(Kit.S("Kit.NoHosts"), (await kit.StartAsync())!.Notice); // the forwarder starts, the game cannot reach it yet
            await kit.Stop();

            File.WriteAllText(hosts, Hosts.Add(UserLines, ["other.example.test"]));
            Assert.Equal(Kit.S("Kit.OtherNames"), (await kit.StartAsync())!.Notice);
            Assert.Same(Cfg.Hosts, kit.Plan().Hosts);
            Assert.Null(kit.Plan().Notice);
            Assert.False(kit.PortHeld(false));
        }
        finally { await kit.Stop(); }
    }

    [Fact]
    public async Task AKitWithoutAnHttpsServerOffersAndStartsNothing()
    {
        var kit = new LauncherKit(new Uri("http://127.0.0.1:1")) { Settings = () => throw new InvalidOperationException("not read") };
        Assert.False(kit.Available);
        Assert.Null(await kit.StartAsync());
    }

    [Fact]
    public async Task ASetupInPlaceStartsTheForwarderAndOffersNothingToAStartThatIsDirectOrNot()
    {
        Pki.Install(Cfg.Hosts, DateTimeOffset.UtcNow, place);
        File.WriteAllText(hosts, Hosts.Add(UserLines, Cfg.Hosts));
        var kit = NewKit(direct: () => Task.FromResult(false));
        try
        {
            Assert.Null(await kit.StartAsync());
            Assert.Null(kit.Problem);
            Assert.False(kit.PortHeld(false));
            Assert.Null(await kit.StartAsync()); // it runs already: nothing more to do
            Assert.False(await kit.DirectAsync());
        }
        finally { await kit.Stop(); }
    }

    [Fact]
    public async Task AStartWhoseHttpPortAnotherProgramHoldsIsRefusedAndTheKitSaysWhichProblem()
    {
        Pki.Install(Cfg.Hosts, DateTimeOffset.UtcNow, place);
        File.WriteAllText(hosts, Hosts.Add(UserLines, Cfg.Hosts));
        var holder = new TcpListener(IPAddress.Loopback, 0);
        holder.Start();
        try
        {
            var kit = NewKit();
            kit.Ports = (0, ((IPEndPoint)holder.LocalEndpoint).Port);
            Assert.Null(await kit.StartAsync());
            Assert.NotNull(kit.Problem);
            Assert.True(kit.PortHeld(false));
        }
        finally { holder.Stop(); }
    }

    [Fact]
    public async Task SetupPutsTheCertificateAndTheHostsBlockInPlaceAndRemovalTakesThemOutAgain()
    {
        var kit = NewKit();
        try
        {
            Assert.True((await kit.SetUpAsync()).Ok);
            Assert.True(Hosts.Matches(Hosts.Read(hosts), Cfg.Hosts));
            Assert.StartsWith(UserLines, Hosts.Read(hosts)); // the player's own lines stay
            Assert.Null(Pki.Check(Cfg.Hosts, DateTimeOffset.UtcNow, place));
            Assert.True(File.Exists(place.LeafFile));
            Assert.Null(kit.Problem);
            var later = NewKit(); // a later start finds nothing to set up and runs the forwarder
            try { Assert.Null(await later.StartAsync()); }
            finally { await later.Stop(); }

            var removed = await kit.RemoveAsync();
            Assert.True(removed.Ok);
            Assert.Equal(UserLines, Hosts.Read(hosts));
            Assert.False(Pki.Installed(place));
        }
        finally { await kit.Stop(); }
    }

    [Fact]
    public async Task ASetupThatCannotWriteTheHostsFileFailsWithTheReasonAndNoForwarder()
    {
        File.SetAttributes(hosts, FileAttributes.ReadOnly); // even administrator cannot write it: no prompt is asked for
        var kit = NewKit();
        try
        {
            var result = await kit.SetUpAsync();
            Assert.False(result.Ok);
            Assert.Contains(hosts, result.Error);
            Assert.Equal(result.Error, kit.Problem);
        }
        finally { File.SetAttributes(hosts, FileAttributes.Normal); }
    }

    [Fact]
    public async Task ARemovalThatCannotWriteTheHostsFileFailsWithTheReason()
    {
        File.WriteAllText(hosts, Hosts.Add(UserLines, Cfg.Hosts));
        File.SetAttributes(hosts, FileAttributes.ReadOnly);
        try
        {
            var result = await NewKit().RemoveAsync();
            Assert.False(result.Ok);
            Assert.Contains(hosts, result.Error);
        }
        finally { File.SetAttributes(hosts, FileAttributes.Normal); }
    }

    [Fact]
    public async Task SettingsThatCannotBeReadFailTheSetupWithTheirOwnMessageAndTheStartWithoutOne()
    {
        var kit = NewKit(() => KitSettings.Parse("{ not json"));
        var result = await kit.SetUpAsync();
        Assert.Equal(Kit.S("Kit.SettingsBroken"), result.Error);
        Assert.Equal(result.Error, kit.Problem);

        var start = NewKit(() => KitSettings.Parse("{ not json"));
        Assert.Null(await start.StartAsync());
        Assert.Equal(Kit.S("Kit.SettingsBroken"), start.Problem);
    }

    [Fact]
    public async Task TheDecisionOfADirectStartIsKeptAndAFailedOneCountsAsNotDirect()
    {
        Assert.True(await NewKit(direct: () => Task.FromResult(true)).DirectAsync());
        Assert.False(await NewKit().DirectAsync());
        Assert.False(await NewKit(direct: () => throw new HttpRequestException("no route")).DirectAsync());
    }

    [Fact]
    public void TheReasonForSetupAndTheHostsBlockAreReadFromTheGivenPlaceAndFile()
    {
        var now = DateTimeOffset.UtcNow;
        Assert.Equal("Kit.NoLeaf", LauncherKit.SetupKey(now, () => Cfg, place, hosts));
        Pki.Install(Cfg.Hosts, now, place);
        Assert.Equal("Kit.NoHosts", LauncherKit.SetupKey(now, () => Cfg, place, hosts));
        Assert.False(LauncherKit.HostsInPlace(() => Cfg, hosts));

        File.WriteAllText(hosts, Hosts.Add(UserLines, Cfg.Hosts));
        Assert.Null(LauncherKit.SetupKey(now, () => Cfg, place, hosts));
        Assert.True(LauncherKit.HostsInPlace(() => Cfg, hosts));

        // settings that cannot be read are no reason for setup (the kit's Problem tells) and no block in place
        Assert.Null(LauncherKit.SetupKey(now, () => KitSettings.Parse("{ not json"), place, hosts));
        Assert.False(LauncherKit.HostsInPlace(() => KitSettings.Parse("{ not json"), hosts));
    }
}
