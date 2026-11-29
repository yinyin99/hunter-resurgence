using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Logging;
using Resurgence.Services;

namespace Resurgence.Launcher;

/// <summary>
/// The player kit inside the launcher: setup and removal (what <c>play setup [--remove]</c> did), and the forwarder that answers the game on 127.0.0.1:80/443
/// for as long as the launcher is open (it lives in this process, so closing the launcher stops it). Needs an https <c>server_url</c>.
/// </summary>
/// <param name="direct">Whether the next start is direct (<see cref="LauncherEnv.DirectNextAsync"/>): the kit is then only the fallback, so <see cref="StartAsync"/> offers no setup and a forwarder that does not start is no problem. Null: never.</param>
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
        var directly = false;
        try
        {
            directly = direct is not null && await direct();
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
            // a direct start needs no setup: none is offered (the setup check's fix still opens it)
            return notice is null || directly ? null : Plan(s, notice);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            log?.LogWarning(e, directly ? "The forwarder did not start (the starts are direct: it is only the fallback)" : "The forwarder did not start");
            if (!directly) Problem = e.Message;
            return null;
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
