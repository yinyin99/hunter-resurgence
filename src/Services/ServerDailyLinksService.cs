using System.Net.Http.Json;
using Microsoft.Extensions.Logging;

namespace Resurgence.Services;

/// <summary>The operator's daily links and the claim of their rewards on the community server (<see cref="ServerAccountApi.DailyLinks"/>). Without a session, or when the server does not answer, there is no section and a claim is dropped.</summary>
/// <param name="http">Base address is the server, <c>UseCookies</c> off.</param>
public sealed class ServerDailyLinksService(HttpClient http, ServerCookie cookie, ILogger<ServerDailyLinksService> log) : IDailyLinksService
{
    public async Task<DailyLinks?> GetAsync()
    {
        if (cookie.Value is not { } sent) return null;
        try
        {
            using var request = cookie.Request(HttpMethod.Get, ServerAccountApi.DailyLinks, sent);
            using var response = await http.SendAsync(request);
            if (response.IsSuccessStatusCode) return await response.Content.ReadFromJsonAsync<DailyLinks>();
            log.LogWarning("The server answered {Path} with {Status}: no daily links", ServerAccountApi.DailyLinks, (int)response.StatusCode);
            cookie.Refused(response, sent);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            log.LogWarning("The server did not answer {Path} ({Reason}): no daily links", ServerAccountApi.DailyLinks, e.Message);
        }
        return null;
    }

    public async Task ClaimAsync(string key)
    {
        if (cookie.Value is not { } sent) return;
        try
        {
            using var request = cookie.Request(HttpMethod.Post, ServerAccountApi.DailyLinksClaim, sent);
            request.Headers.Add("X-Requested-With", "XMLHttpRequest");
            request.Content = JsonContent.Create(new { key });
            using var response = await http.SendAsync(request);
            if (response.IsSuccessStatusCode) return;
            log.LogWarning("The server refused {Path} ({Status})", ServerAccountApi.DailyLinksClaim, (int)response.StatusCode);
            cookie.Refused(response, sent);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            log.LogWarning("The server did not answer {Path} ({Reason})", ServerAccountApi.DailyLinksClaim, e.Message);
        }
    }
}
