using System.Net;
using Resurgence.Server;

namespace Resurgence.Server.Tests;

/// <summary>A gallery picture that is not fetched: a link to this machine or a private address, a host off the list, a saved avatar the server cannot read.</summary>
public class PictureLinksEdgeTests : IDisposable
{
    readonly string tmp = Directory.CreateTempSubdirectory("piclinks").FullName;

    public void Dispose() => Fixtures.DeleteDir(tmp);

    sealed class Counting : HttpMessageHandler
    {
        public int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    [Fact]
    public async Task ALinkThatResolvesToThisMachineIsNeverConnectedToEvenOnTheAllowList()
    {
        var links = new PictureLinks(["127.0.0.1"]);  // the real network handler: it resolves the host itself and refuses an address that is not public
        Assert.Null(await links.Download("https://127.0.0.1/p/a.jpg"));
        Assert.Equal(0, await links.Fetch(["https://127.0.0.1/p/a.jpg"], Path.Combine(tmp, "none.zip")));
        Assert.False(File.Exists(Path.Combine(tmp, "none.zip")));
    }

    [Fact]
    public async Task AHostOffTheListIsNotAskedAndNeitherIsAnotherPortOrAPlainHttpLink()
    {
        var handler = new Counting();
        var links = new PictureLinks(["photos.example"], handler);
        foreach (var url in new[] { "https://elsewhere.example/p/a.jpg", "https://photos.example:8443/p/a.jpg", "http://photos.example/p/a.jpg", "https://user@photos.example/p/a.jpg", "not a link" })
            Assert.Null(await links.Download(url));
        Assert.Equal(0, handler.Calls);
        Assert.Null(await links.Download("https://photos.example/p/missing.jpg"));  // on the list: asked, and the host says 404
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task ASavedAvatarTheServerCannotReadFallsBackToTheHostAndSoToNothingWhenItIsOffTheList()
    {
        var dir = Path.Combine(tmp, "avatars", "242");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "123.jpg");
        File.WriteAllBytes(file, [255, 216, 255, 224, 0, 16]);
        var links = new PictureLinks([]) { AvatarDir = Path.Combine(tmp, "avatars") };
        Assert.NotNull(await links.Download("https://any.example/uploads/thumb/242x242/123.jpg"));
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None))
            Assert.Null(await links.Download("https://any.example/uploads/thumb/242x242/123.jpg"));
    }
}
