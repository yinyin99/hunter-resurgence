using System.Net.Http.Json;
using Microsoft.Extensions.Logging;

namespace Resurgence.Services;

/// <summary>The community server's public <see cref="Path"/>: the announced downtime (docs/server.md#planned-downtime). The server caches it for 30 seconds.</summary>
/// <param name="http">Base address is the server; a failure of the network is no downtime.</param>
/// <param name="cookie">Only its host is used: the path is public but the server answers it on the website's host only.</param>
public sealed class ServerMaintenanceService(HttpClient http, ServerCookie cookie, ILogger<ServerMaintenanceService> log) : IMaintenanceService
{
    /// <summary>GET: 200 <c>{"at": Unix seconds, "minutes": n or null, "note": text or null}</c>, or <c>{}</c> when none is announced; no sign-in.</summary>
    public const string Path = "/maintenance";

    sealed record Plan(long? At, int? Minutes, string? Note);

    public async Task<PlannedMaintenance?> GetAsync()
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Path);
            if (cookie.Host is not null) request.Headers.Host = cookie.Host;
            using var response = await http.SendAsync(request);
            if (response.IsSuccessStatusCode && await response.Content.ReadFromJsonAsync<Plan>() is { } plan)
                return plan.At is { } at ? new(DateTimeOffset.FromUnixTimeSeconds(at), plan.Minutes is > 0 ? plan.Minutes : null, plan.Note is { Length: > 0 } ? plan.Note : null) : null;
            log.LogWarning("The server answered {Path} with {Status} or an unusable reply: no downtime", Path, (int)response.StatusCode);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException or ArgumentOutOfRangeException)
        {
            log.LogWarning("The server did not answer {Path} ({Reason}): no downtime", Path, e.Message);
        }
        return null;
    }
}
