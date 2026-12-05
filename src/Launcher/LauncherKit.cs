using System.Security.Cryptography.X509Certificates;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using Resurgence.Services;

namespace Resurgence.Launcher;

/// <summary>
/// The player kit inside the launcher: setup and removal (what <c>play setup [--remove]</c> did), and the forwarder that answers the game on 127.0.0.1:80/443
/// for as long as the launcher is open (it lives in this process, so closing the launcher stops it). Needs an https <c>server_url</c>.
/// </summary>
/// <param name="direct">Whether the next start is direct (<see cref="LauncherEnv.DirectNextAsync"/>): <see cref="StartAsync"/> then offers no setup. Asked only after the forwarder has started, as without it. Null: never.</param>
public sealed class LauncherKit(Uri? server, ILogger? log = null, Func<Task<bool>>? direct = null) : IKitService
{
    WebApplication? app;
    X509Certificate2? leaf;
    volatile bool portHeld;
    /// <summary>The ports the forwarder listens on (HTTPS, HTTP); a test lets Windows choose.</summary>
    internal (int Https, int Http) Ports = (443, 80);
    /// <summary>What a retry reads (a test gives its own).</summary>
    internal Func<KitSettings> Settings = KitSettings.Load;
    /// <summary>Loads the leaf; null: <see cref="Pki.LoadLeaf"/> of <see cref="Place"/> (a test may give its own).</summary>
    internal Func<DateTimeOffset, X509Certificate2?>? Leaf;
    /// <summary>Where the certificates and the hosts block live (a test gives its own).</summary>
    internal Pki.Place Place = Pki.Place.Default;
    internal string HostsPath = Hosts.DefaultPath;
    /// <summary>Asks for administrator rights to edit the hosts file; null: <see cref="Kit.SetHosts"/>'s own prompt (a test gives one that never asks).</summary>
    internal Action<bool>? Elevate;

    X509Certificate2? LeafAt(DateTimeOffset now) => Leaf is { } load ? load(now) : Pki.LoadLeaf(now, Place);
    /// <summary>One start or stop of the forwarder at a time (the launcher's start, setup, removal, a game start's retry and the close): two never leave two forwarders.</summary>
    readonly SemaphoreSlim gate = new(1, 1);

    public bool Available => server?.Scheme == Uri.UriSchemeHttps;

    public string? Problem { get; private set; }

    public KitPlan Plan() => Plan(Settings(), null);

    KitPlan Plan(KitSettings s, string? notice) => new(s.Hosts, Pki.CaSubject[3..], Place.Dir, HostsPath, notice);

    public async Task<KitPlan?> StartAsync()
    {
        if (!Available) return null;
        KitPlan? plan;
        await gate.WaitAsync();
        try
        {
            if (app is not null) return null; // the forwarder already runs
            var s = Settings();
            var now = DateTimeOffset.UtcNow;
            // no certificate, an expired one, one for other names or an authority that is not trusted (the player said No at the prompt): setup makes new ones
            var notice = Pki.Check(s.Hosts, now, Place);
            if (notice is null)
            {
                leaf = LeafAt(now);
                notice = HostsKey(s, HostsPath) is { } key ? Kit.S(key) : null;
                await RunLocked(s);
            }
            plan = notice is null ? null : Plan(s, notice);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log?.LogWarning(e, "The forwarder did not start");
            Problem = e.Message;
            return null;
        }
        finally { gate.Release(); }
        return await Offer(plan, direct, log);
    }

    /// <summary>The setup <paramref name="plan"/> to offer, or null: a direct start needs no setup (the setup check's fix and Settings still open it). A failed read of the switch offers it, as before.</summary>
    internal static async Task<KitPlan?> Offer(KitPlan? plan, Func<Task<bool>>? direct, ILogger? log) => plan is null || await Direct(direct, log) ? null : plan;

    public Task<bool> DirectAsync() => Direct(direct, log);

    /// <summary>Whether the next start is direct; false when this launcher has no direct connection or the decision fails (logged).</summary>
    static async Task<bool> Direct(Func<Task<bool>>? direct, ILogger? log)
    {
        if (direct is null) return false;
        try { return await direct(); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log?.LogWarning(e, "Whether the next start is direct could not be decided: it is taken as a start with the old connection setup");
            return false;
        }
    }

    static string? HostsKey(KitSettings s, string? hostsFile = null)
    {
        var text = Hosts.Read(hostsFile ?? Hosts.DefaultPath);
        if (!Hosts.Has(text)) return "Kit.NoHosts";
        return Hosts.Matches(text, s.Hosts) ? null : "Kit.OtherNames"; // a block of an older setup for other names
    }

    /// <summary>The Strings key of the reason setup is needed now (what <see cref="StartAsync"/> shows), null when setup is in place. A setup that cannot be read (settings.json wrong, the hosts file locked) is not a reason: <see cref="Problem"/> tells.</summary>
    internal static string? SetupKey(DateTimeOffset now, Func<KitSettings>? settings = null, Pki.Place? place = null, string? hostsFile = null)
    {
        try
        {
            var s = (settings ?? KitSettings.Load)();
            return Pki.CheckKey(s.Hosts, now, place) ?? HostsKey(s, hostsFile);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    /// <summary>The hosts block of the current setup is in place, so the game's crash reports reach the community server through the forwarder; false when it is not, or cannot be read.</summary>
    internal static bool HostsInPlace(Func<KitSettings>? settings = null, string? hostsFile = null)
    {
        try { return HostsKey((settings ?? KitSettings.Load)(), hostsFile) is null; }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
    }

    /// <summary>Whether the forwarder is down because another program holds its port (its last start was refused one). With <paramref name="again"/> (a game start) the start is tried once more first: the player may have closed that program, as the message said.
    /// Waits 5 s at most for a start or setup that runs (ponytail: setup's administrator prompt may take longer; the start is then refused as down).</summary>
    internal bool PortHeld(bool again)
    {
        if (again && portHeld && app is null)
        {
            try { Run(Settings(), LeafAt(DateTimeOffset.UtcNow)).WaitAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult(); } // the settings first: a failed read has no certificate to dispose
            catch (Exception e) when (e is not OutOfMemoryException) { log?.LogWarning("The forwarder did not start again: {Problem}", e.Message); }
        }
        return portHeld && app is null;
    }

    /// <summary>Starts the forwarder with <paramref name="certificate"/> unless it already runs (then the certificate is not needed).</summary>
    internal async Task Run(KitSettings s, X509Certificate2? certificate)
    {
        await gate.WaitAsync();
        try
        {
            if (app is not null) certificate?.Dispose();
            else
            {
                leaf = certificate;
                await RunLocked(s);
            }
        }
        finally { gate.Release(); }
    }

    /// <summary>A refused port: in use (an <see cref="IOException"/>) or, when a program holds it exclusively, access denied.</summary>
    internal static bool PortRefused(Exception e) => e is IOException or SocketException { SocketErrorCode: SocketError.AccessDenied };

    async Task RunLocked(KitSettings s)
    {
        app = Forwarder.Build(s.ServerUrl, leaf, Ports.Https, Ports.Http, log);
        try { await app.StartAsync(); }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            await Release();
            if (!PortRefused(e)) throw;
            portHeld = true;
            throw new InvalidOperationException(Kit.F("Kit.PortBusy", e.Message), e); // the log keeps the inner exception
        }
        (portHeld, Problem) = (false, null);
        log?.LogInformation("The forwarder runs on {Addresses}", string.Join(", ", Forwarder.Addresses(app)));
    }

    /// <summary>Stops the forwarder (the launcher is closing, or setup and removal start it again); the log says so when it ran.</summary>
    internal async Task Stop()
    {
        await gate.WaitAsync();
        try { await StopLocked(); }
        finally { gate.Release(); }
    }

    async Task StopLocked()
    {
        var running = app is not null;
        await Release();
        if (running) log?.LogInformation("The forwarder stopped");
    }

    async Task Release()
    {
        if (app is not null) await app.DisposeAsync();
        leaf?.Dispose();
        (app, leaf) = (null, null);
    }

    // off the UI thread: Windows asks for the certificate and for administrator rights while this runs
    public Task<Result> SetUpAsync() => Task.Run(async () =>
    {
        await gate.WaitAsync();
        try
        {
            var s = Settings();
            await StopLocked();
            Pki.Install(s.Hosts, DateTimeOffset.UtcNow, Place);
            Kit.SetHosts(true, s.Hosts, HostsPath, Elevate);
            leaf = Pki.LoadLeaf(DateTimeOffset.UtcNow, Place);
            await RunLocked(s);
            return Result.Success;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log?.LogWarning(e, "The player kit setup did not complete");
            Problem = e.Message;
            return Result.Fail(e.Message);
        }
        finally { gate.Release(); }
    });

    public Task<Result> RemoveAsync() => Task.Run(async () =>
    {
        await gate.WaitAsync();
        try
        {
            await StopLocked();
            Kit.SetHosts(false, null, HostsPath, Elevate);
            Pki.Uninstall(Place);
            Problem = null;
            return Result.Success;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return Result.Fail(e.Message);
        }
        finally { gate.Release(); }
    });
}
