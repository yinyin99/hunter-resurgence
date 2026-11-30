using System.IO.Compression;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Resurgence.Launcher;

namespace Resurgence.Tests.LauncherApp;

/// <summary>The pre-flight's TLS chain (#1167): a certificate that fails validation is recorded, validation stays what it was, a good one records nothing.</summary>
public class PreflightTlsTests
{
    /// <summary>A local HTTPS listener with a self-signed certificate (no machine trusts it) that answers every request 204.</summary>
    sealed class Server : IDisposable
    {
        readonly TcpListener listener = new(IPAddress.Loopback, 0);
        public readonly X509Certificate2 Cert;
        public string Host => $"127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}";

        public Server()
        {
            using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=tls-test.example", key, HashAlgorithmName.SHA256);
            var names = new SubjectAlternativeNameBuilder();
            names.AddIpAddress(IPAddress.Loopback);
            request.CertificateExtensions.Add(names.Build());
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
            using var self = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
            Cert = X509CertificateLoader.LoadPkcs12(self.Export(X509ContentType.Pfx), null);
            listener.Start();
            _ = Task.Run(async () =>
            {
                try { while (true) { var client = await listener.AcceptTcpClientAsync(); _ = Task.Run(() => Answer(client)); } }
                catch (Exception) { } // stopped
            });
        }

        async Task Answer(TcpClient client)
        {
            using (client)
                try
                {
                    using var ssl = new SslStream(client.GetStream());
                    await ssl.AuthenticateAsServerAsync(Cert);
                    await ssl.ReadAsync(new byte[1024]);
                    await ssl.WriteAsync("HTTP/1.1 204 No Content\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"u8.ToArray());
                    await ssl.FlushAsync();
                }
                catch (Exception) { } // a client that refused the certificate
        }

        public void Dispose() { listener.Stop(); Cert.Dispose(); }
    }

    static HttpClient Client(HttpMessageHandler handler) => new(handler) { Timeout = TimeSpan.FromSeconds(10) };

    [Fact]
    public async Task AnUntrustedCertificateIsRecordedWithItsPolicyErrorsAndChain()
    {
        using var server = new Server();
        using var http = Client(DirectMode.ProbeHandler());
        var answer = await DirectMode.ProbeAsync(http, server.Host);

        Assert.False(answer.Reachable, answer.Detail);
        Assert.True(answer.Detail.StartsWith("HttpRequestException(SecureConnectionError)/AuthenticationException; TLS RemoteCertificateChainErrors; chain: [0] subject CN=tls-test.example | issuer CN=tls-test.example | thumbprint "), answer.Detail);
        Assert.Contains($"thumbprint {BitConverter.ToString(server.Cert.GetCertHash()).Replace('-', ':')} | valid {DateTime.UtcNow.AddDays(-1):yyyy-MM-dd} to {DateTime.UtcNow.AddDays(30):yyyy-MM-dd} | status UntrustedRoot", answer.Detail);
        Assert.DoesNotContain('\n', answer.Detail);
        Assert.DoesNotMatch("[0-9A-Fa-f]{32}", answer.Detail); // the report's scrub would remove a bare hash's whole line
    }

    [Fact]
    public async Task TheValidationResultIsTheDefaultsWithAndWithoutTheCallback()
    {
        using var server = new Server();
        using var plain = Client(new HttpClientHandler { AllowAutoRedirect = false });
        using var recording = Client(DirectMode.ProbeHandler());
        var without = await Assert.ThrowsAsync<HttpRequestException>(() => plain.SendAsync(new(HttpMethod.Head, $"https://{server.Host}/client")));
        var with = await DirectMode.ProbeAsync(recording, server.Host);
        Assert.False(with.Reachable);
        Assert.StartsWith(DirectMode.Failure(without), with.Detail); // refused as before, for the same reason

        // the callback itself: only no policy errors pass
        using var request = new HttpRequestMessage();
        using var chain = new X509Chain();
        foreach (var errors in Enum.GetValues<SslPolicyErrors>())
            Assert.Equal(errors == SslPolicyErrors.None, DirectMode.Validate(request, server.Cert, chain, errors));
        using var none = new HttpRequestMessage();
        Assert.False(DirectMode.Validate(none, null, null, SslPolicyErrors.RemoteCertificateNotAvailable));
        Assert.True(none.Options.TryGetValue(DirectMode.ChainKey, out var text));
        Assert.Equal("TLS RemoteCertificateNotAvailable; chain: none", text);
    }

    [Fact]
    public void ATrustedCertificateRecordsNothing()
    {
        using var server = new Server();
        using var trust = new X509Chain { ChainPolicy = { TrustMode = X509ChainTrustMode.CustomRootTrust, RevocationMode = X509RevocationMode.NoCheck } };
        trust.ChainPolicy.CustomTrustStore.Add(X509CertificateLoader.LoadCertificate(server.Cert.RawData));
        Assert.True(trust.Build(server.Cert)); // the PC trusts it: no policy errors
        using var request = new HttpRequestMessage();
        using var handler = DirectMode.ProbeHandler();
        Assert.True(handler.ServerCertificateCustomValidationCallback!(request, server.Cert, trust, SslPolicyErrors.None));
        Assert.False(request.Options.TryGetValue(DirectMode.ChainKey, out _));
    }

    [Fact]
    public async Task AFailureThatIsNoCertificateRecordsNoChain()
    {
        var closed = new TcpListener(IPAddress.Loopback, 0);
        closed.Start();
        var port = ((IPEndPoint)closed.LocalEndpoint).Port;
        closed.Stop(); // nothing listens there now
        using var http = Client(DirectMode.ProbeHandler());
        var answer = await DirectMode.ProbeAsync(http, $"127.0.0.1:{port}");
        Assert.False(answer.Reachable);
        Assert.DoesNotContain("TLS", answer.Detail);
    }

    [Theory]
    [InlineData(723, "PC clock minus the server's: +723 s")]
    [InlineData(-4000, "PC clock minus the server's: -4000 s")]
    [InlineData(0, "PC clock minus the server's: 0 s")]
    [InlineData(null, "PC clock minus the server's: not measured")]
    public void TheReportSaysTheClockAgainstTheServer(int? seconds, string line)
    {
        var folder = Path.Combine(Path.GetTempPath(), "clock-" + Guid.NewGuid().ToString("N"));
        try
        {
            string System(Func<TimeSpan?>? offset)
            {
                var report = new Diagnostics(() => null, [], "1.0.0", () => [], folder, () => [], () => [], () => [], _ => [], dumps: _ => [], popups: _ => [], clockOffset: offset).Build("manual");
                using var z = ZipFile.OpenRead(report.Path);
                using var r = new StreamReader(z.GetEntry("system.txt")!.Open());
                return r.ReadToEnd();
            }
            Assert.Contains(line + Environment.NewLine, System(() => seconds is { } s ? TimeSpan.FromSeconds(s) : null));
            Assert.DoesNotContain("PC clock", System(null));
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
}
