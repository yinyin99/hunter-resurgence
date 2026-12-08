using System.Net;
using System.Net.Sockets;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

/// <summary>The launcher's pictures come from the website's /images.json; any failure leaves the labelled boxes (docs/images.md).</summary>
public class LauncherImagesTests
{
    // #209: it failed in full runs when the product's 5 s timeout expired under load (and a freed port could be bound by a parallel test); since the two fixes below it passed 10 full solution test runs in a row.
    [Fact]
    public async Task TheWebsitesListGivesItsPicturesAndAFailureTheBoxes()
    {
        var (status, type, body, cut, agent) = (200, "application/json", """{"logo-bar.png":"1f"}""", false, "");
        var b = WebApplication.CreateSlimBuilder();
        b.Logging.ClearProviders();
        b.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
        await using var app = b.Build();
        app.MapGet("/images.json", async ctx =>
        {
            agent = ctx.Request.Headers.UserAgent.ToString();
            ctx.Response.StatusCode = status;
            ctx.Response.ContentType = type;
            if (cut)
                ctx.Response.ContentLength = body.Length + 100; // the client waits for more than it gets
            await ctx.Response.WriteAsync(body);
            if (cut)
            {
                await ctx.Response.Body.FlushAsync();
                ctx.Abort(); // the connection breaks after the headers and part of the body
            }
        });
        await app.StartAsync(TestContext.Current.CancellationToken);
        var origin = new Uri(app.Urls.Single());
        // a loaded machine can take longer than the product's 5 s for the first request (#209); a refusal or a break ends the call without waiting for the timeout, so only a hang waits this long
        async Task<string?> LogoBar(Uri? server) => (await LauncherServices.LoadImages(server, TimeSpan.FromMinutes(2))).Url("logo-bar");

        // only the scheme, host and port of server_url count
        Assert.Equal(origin.GetLeftPart(UriPartial.Authority) + "/images/logo-bar.png?v=1f", await LogoBar(new Uri(origin, "/some/path")));
        Assert.StartsWith("HunterResurgence-Launcher/", agent); // the site's bot protection challenges a request without one, and the launcher cannot answer it
        Assert.Null(await LogoBar(null));
        foreach (var bad in new[] { (404, "application/json", "{}", false), (200, "application/json", "<html>", false), (200, "application/json; charset=no-such-charset", "{}", false), (200, "application/json", """{"logo-bar.png":"1f"}""", true) })
        {
            (status, type, body, cut) = bad;
            Assert.Null(await LogoBar(origin));
        }

        // bound and never listening: the port stays ours (a parallel test cannot bind it) and a connect is refused
        using var dead = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
        dead.Bind(new IPEndPoint(IPAddress.Loopback, 0));
        Assert.Null(await LogoBar(new Uri($"http://127.0.0.1:{((IPEndPoint)dead.LocalEndPoint!).Port}"))); // nothing listens
    }

    /// <summary>A test website at 127.0.0.1 whose /images.json calls <paramref name="answer"/> with the number of the request (1 for the first).</summary>
    static async Task<(WebApplication App, Uri Origin)> Serve(Func<int, HttpContext, Task> answer)
    {
        var hits = 0;
        var b = WebApplication.CreateSlimBuilder();
        b.Logging.ClearProviders();
        b.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0));
        var app = b.Build();
        app.MapGet("/images.json", ctx => answer(Interlocked.Increment(ref hits), ctx));
        await app.StartAsync(TestContext.Current.CancellationToken);
        return (app, new Uri(app.Urls.Single()));
    }

    static (TimeSpan, TimeSpan)[] Attempts(int n, TimeSpan timeout) => Enumerable.Repeat((TimeSpan.FromMilliseconds(1), timeout), n).ToArray();

    // #1118: one failed fetch at the start left the boxes until the launcher restarted
    [Fact]
    public async Task AFailedFirstFetchIsRetriedAndTheLaterListFillsTheSameImages()
    {
        var hits = 0;
        var (app, origin) = await Serve(async (n, ctx) =>
        {
            hits = n;
            if (n == 1) ctx.Response.StatusCode = 503;         // the first fetch fails
            else if (n == 2) await ctx.Response.WriteAsync("{}"); // an empty list is no list
            else await ctx.Response.WriteAsJsonAsync(new Dictionary<string, string> { ["logo-bar.png"] = "1f" });
        });
        await using var _ = app;
        var images = await LauncherServices.LoadImages(origin, TimeSpan.FromMinutes(2));
        Assert.True(images.Empty);
        var changed = 0;
        images.Changed += () => changed++;

        await LauncherServices.RecoverImages(images, origin, Attempts(5, TimeSpan.FromMinutes(2)));

        Assert.Equal(origin.GetLeftPart(UriPartial.Authority) + "/images/logo-bar.png?v=1f", images.Url("logo-bar"));
        Assert.Equal(origin.GetLeftPart(UriPartial.Authority), images.Origin);
        Assert.Equal((3, 1, 1), (hits, images.Version, changed)); // it stops at the list: no fourth request
    }

    [Fact]
    public async Task ARefusingServerGetsTheBoundedAttemptsThenTheBoxesStayWithTheServersOrigin()
    {
        var hits = 0;
        var (app, origin) = await Serve((n, ctx) => { hits = n; ctx.Response.StatusCode = 503; return Task.CompletedTask; }); // answers at once: the count does not depend on a time-out
        await using var _ = app;
        var images = await LauncherServices.LoadImages(origin, TimeSpan.FromMinutes(2));
        Assert.True(images.Empty);

        await LauncherServices.RecoverImages(images, origin, Attempts(3, TimeSpan.FromMinutes(2)));

        Assert.True(images.Empty);
        Assert.Equal((4, 0), (hits, images.Version)); // the first fetch and the 3 attempts, then it gives up
        Assert.Equal(origin.GetLeftPart(UriPartial.Authority), images.Origin); // the hunt page's organ pictures are not in the list: they need the origin whatever happens to it
    }

    [Fact]
    public async Task AServerThatNeverAnswersEndsEveryAttemptWithoutAnException()
    {
        var (app, origin) = await Serve((_, ctx) => Task.Delay(Timeout.Infinite, ctx.RequestAborted));
        await using var _ = app;
        var images = await LauncherServices.LoadImages(origin, TimeSpan.FromMilliseconds(100));

        await LauncherServices.RecoverImages(images, origin, Attempts(2, TimeSpan.FromMilliseconds(100)));

        Assert.True(images.Empty);
        Assert.Equal(0, images.Version);
    }
}
