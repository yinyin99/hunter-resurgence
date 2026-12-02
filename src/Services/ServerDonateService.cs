using System.Net.Http.Json;
using Microsoft.Extensions.Logging;

namespace Resurgence.Services;

/// <summary>The Donate page's settings and the player's time played from the community server (<see cref="ServerAccountApi.Donate"/>). The menu asks on every page, so the answer is kept for a minute per player; without an answer there is no page.</summary>
public sealed class ServerDonateService(HttpClient http, ServerCookie cookie, ILogger<ServerDonateService> log) : IDonateService
{
    static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(1);

    (string Cookie, DateTime At, Donation? Value)? held;

    public async Task<Donation?> GetAsync()
    {
        if (cookie.Value is not { } session) return null;
        if (held is { } last && last.Cookie == session && DateTime.UtcNow - last.At < Lifetime) return last.Value;
        var read = await Read();
        held = (session, DateTime.UtcNow, read);
        return read;
    }

    async Task<Donation?> Read()
    {
        try
        {
            using var request = cookie.Request(HttpMethod.Get, ServerAccountApi.Donate);
            using var response = await http.SendAsync(request);
            if (response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<ServerDonate>() is { } d)
                return new(d.MinHours, d.Seconds, [.. new (string, string?)[] { ("btc", d.Btc), ("eth", d.Eth), ("sol", d.Sol), ("ltc", d.Ltc), ("kofi", d.Kofi) }.Where(w => w.Item2 is { Length: > 0 }).Select(w => new DonateWay(w.Item1, w.Item2!))]);
            log.LogWarning("The server answered the donate settings with {Status}: no Donate page", (int)response.StatusCode);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            log.LogWarning("The server did not answer the donate settings ({Reason}): no Donate page", e.Message);
        }
        return null;
    }
}
