using System.Security.Cryptography.X509Certificates;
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

    public bool Available => server?.Scheme == Uri.UriSchemeHttps;

    public string? Problem { get; private set; }

    public KitPlan Plan() => Plan(KitSettings.Load(), null);

    static KitPlan Plan(KitSettings s, string? notice) => new(s.Hosts, Pki.CaSubject[3..], Pki.Place.Default.Dir, Hosts.DefaultPath, notice);

    public async Task<KitPlan?> StartAsync()
    {
        if (!Available || app is not null) return null; // the forwarder already runs
        KitPlan? plan;
        try
        {
            var s = KitSettings.Load();
            var now = DateTimeOffset.UtcNow;
            // no certificate, an expired one, one for other names or an authority that is not trusted (the player said No at the prompt): setup makes new ones
            var notice = Pki.Check(s.Hosts, now);
            if (notice is null)
            {
                leaf = Pki.LoadLeaf(now);
                notice = HostsKey(s) is { } key ? Kit.S(key) : null;
                await Run(s);
            }
            plan = notice is null ? null : Plan(s, notice);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log?.LogWarning(e, "The forwarder did not start");
            Problem = e.Message;
            return null;
        }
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

    static string? HostsKey(KitSettings s)
    {
        var text = Hosts.Read(Hosts.DefaultPath);
        if (!Hosts.Has(text)) return "Kit.NoHosts";
        return Hosts.Matches(text, s.Hosts) ? null : "Kit.OtherNames"; // a block of an older setup for other names
    }

    /// <summary>The Strings key of the reason setup is needed now (what <see cref="StartAsync"/> shows), null when setup is in place. A setup that cannot be read (settings.json wrong, the hosts file locked) is not a reason: <see cref="Problem"/> tells.</summary>
    internal static string? SetupKey(DateTimeOffset now)
    {
        try
        {
            var s = KitSettings.Load();
            return Pki.CheckKey(s.Hosts, now) ?? HostsKey(s);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    /// <summary>The hosts block of the current setup is in place, so the game's crash reports reach the community server through the forwarder; false when it is not, or cannot be read.</summary>
    internal static bool HostsInPlace()
    {
        try { return HostsKey(KitSettings.Load()) is null; }
        catch (Exception e) when (e is not OutOfMemoryException) { return false; }
    }

    async Task Run(KitSettings s)
    {
        app = Forwarder.Build(s.ServerUrl, leaf!, 443, 80, log);
        try { await app.StartAsync(); }
        catch (IOException e)
        {
            await Release();
            throw new InvalidOperationException(Kit.F("Kit.PortBusy", e.Message), e); // the log keeps the inner exception
        }
        Problem = null;
        log?.LogInformation("The forwarder runs on {Addresses}", string.Join(", ", Forwarder.Addresses(app)));
    }

    async Task Stop()
    {
        var running = app is not null;
        await Release();
        if (running) log?.LogInformation("The forwarder stopped");
    }

    /// <summary>The launcher is closing: the forwarder lives in this process, so it stops with it; the log says so.</summary>
    internal void LogClosing()
    {
        if (app is not null) log?.LogInformation("The forwarder stops with the launcher");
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
        try
        {
            var s = KitSettings.Load();
            await Stop();
            Pki.Install(s.Hosts, DateTimeOffset.UtcNow);
            Kit.SetHosts(true, s.Hosts);
            leaf = Pki.LoadLeaf(DateTimeOffset.UtcNow);
            await Run(s);
            return Result.Success;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log?.LogWarning(e, "The player kit setup did not complete");
            Problem = e.Message;
            return Result.Fail(e.Message);
        }
    });

    public Task<Result> RemoveAsync() => Task.Run(async () =>
    {
        try
        {
            await Stop();
            Kit.SetHosts(false, null);
            Pki.Uninstall();
            Problem = null;
            return Result.Success;
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return Result.Fail(e.Message);
        }
    });
}
