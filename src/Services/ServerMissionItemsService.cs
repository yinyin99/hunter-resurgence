using System.Net.Http.Json;
using Microsoft.Extensions.Logging;

namespace Resurgence.Services;

/// <summary>The items the regular missions ask for (<see cref="ServerCatalogApi.MissionItems"/>) and the ammunition each animal permits (<see cref="ServerCatalogApi.PermittedAmmo"/>) from the community server, for signed-in
/// players. A server that does not answer is null, never the mock's.</summary>
public sealed class ServerMissionItemsService(HttpClient http, ServerCookie cookie, ILogger<ServerMissionItemsService> log) : IMissionItemsService
{
    public async Task<MissionNeeds?> ItemsAsync() =>
        await GetAsync<ServerMissionItems>(ServerAccountApi.InLanguage(ServerCatalogApi.MissionItems)) is { Packs: { } packs, Missions: { } missions, Items: { } items }
            ? new([.. packs.Select(p => new NeedPack(p.Id, p.Title, p.Missions))], [.. missions.Select(m => new NeedMission(m.Id, m.Title, m.Gms, m.Ems, m.Reserves, [.. m.Objectives.Select(o => new NeedObjective(o.Id, o.Title, [.. o.Needs.Select(n => new Need(n.Kind, n.Ids))], o.Reserves ?? [], o.Species))]))],
                  [.. items.Select(i => new NeedItem(i.Id, i.Name, i.Variant, i.Kind, i.Ems, i.Gms, i.Buyable, i.Unlimited))])
            : null;

    public async Task<PermittedAmmo?> AmmoAsync() =>
        await GetAsync<ServerPermittedAmmo>(ServerCatalogApi.PermittedAmmo) is { Ammo: { } ammo, Species: { } species } read
            ? new([.. ammo.Select(a => new AmmoItem(a.Id, a.Name, a.Variant, a.Category ?? "", a.CategoryName ?? ""))], [.. species.Select(Row)], read.Event is { } e ? [.. e.Species.Select(Row)] : null, read.Event?.Title,
                  [.. (read.Reserves ?? []).Select(r => new AmmoReserve(r.Id, r.Name, r.Species))])
            : null;

    static AmmoSpecies Row(ServerAmmoSpecies s) => new(s.Id, s.Name, s.Ammo);

    async Task<T?> GetAsync<T>(string path) where T : class
    {
        if (cookie.Value is not { } sent) return null;
        try
        {
            using var request = cookie.Request(HttpMethod.Get, path, sent);
            using var response = await http.SendAsync(request);
            if (response.IsSuccessStatusCode) return await response.Content.ReadFromJsonAsync<T>();
            log.LogWarning("The server answered {Path} with {Status}: nothing is shown", path, (int)response.StatusCode);
            cookie.Refused(response, sent);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            log.LogWarning("The server did not answer {Path} ({Reason}): nothing is shown", path, e.Message);
        }
        return null;
    }
}
