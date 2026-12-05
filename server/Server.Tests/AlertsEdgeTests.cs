using System.Net;
using System.Text.Json.Nodes;
using Resurgence.Server;

namespace Resurgence.Server.Tests;

/// <summary>An alert the operator never gets because the webhook is down is logged to the error output and never thrown at the request that wanted it sent.</summary>
[Collection("ProcessState")]  // Console.Error is process-wide
public class AlertsEdgeTests
{
    sealed class Refusing(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(new HttpResponseMessage(status));
    }

    [Fact]
    public async Task AWebhookThatAnswersWithAnErrorIsLoggedOnTheErrorOutputAndTheCallerGoesOn()
    {
        var real = Console.Error;
        var captured = new StringWriter();
        Console.SetError(captured);
        try
        {
            Alerts.Review(new JsonObject { ["review_webhook"] = "https://hooks.test/x" }, "something waits", new HttpClient(new Refusing(HttpStatusCode.InternalServerError)));
            for (var i = 0; i < 250 && !captured.ToString().Contains("alert not sent", StringComparison.Ordinal); i++)
                await Task.Delay(20, TestContext.Current.CancellationToken);
            Assert.Contains("review_webhook: alert not sent: HttpRequestException", captured.ToString());
        }
        finally
        {
            Console.SetError(real);
        }
    }
}
