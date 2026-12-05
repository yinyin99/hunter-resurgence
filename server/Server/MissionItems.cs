// The items the regular missions ask for and the ammunition each animal permits, as the website's and the launcher's "Mission items" and "Permitted ammunition" pages read them
// (GET /catalog/mission-items, GET /catalog/permitted-ammo). Both come from what the server already holds: the objectives' rules, the store and the ammunition rule. docs/server.md, "Mission items".
using System.Text.Json.Nodes;

namespace Resurgence.Server;

public sealed partial class State
{
    /// <summary>The items one objective asks for, each a kind (`weapon`, `ammo`, `sight`) and the ids of which the player needs one: the weapons of a rule that names weapons (a class, `any weapon but`
    /// and `no sight` name none), the ammunition and the sights it names. Only items the store shows; a requirement with none is left out.</summary>
    IEnumerable<(string Kind, long[] Ids)> Needs(Rule r)
    {
        long[] Shown(IEnumerable<long> ids) => [.. ids.Where(i => items.TryGetValue(i, out var item) && !Py.Truthy(G(item, "hidden", null))).Order()];
        if (WeaponsOf(r) is { Basis: WeaponBasis.Name or WeaponBasis.NameAndClass or WeaponBasis.Finish } w && Shown(w.Ids) is { Length: > 0 } weapons)
            yield return ("weapon", weapons);
        foreach (var t in r.Tests ?? [])
            if ((t.Check == Check.Ammo || t.Check == Check.Scope && t.Ids is not null) && Shown(t.Ids!) is { Length: > 0 } ids)
                yield return (t.Check == Check.Ammo ? "ammo" : "sight", ids);
    }

    /// <summary>The regular missions' item needs (GET /catalog/mission-items): `missions` (`[{id, title, gms, ems, objectives: [{id, title, needs: [{kind, ids}]}]}]`, the missions with at least one objective that needs an item,
    /// the objectives that need one; an event's own missions are left out) and `items` (`[{id, name, variant, kind, ems, gms, buyable, unlimited}]`, every item a need lists, with today's prices
    /// as the store's list shows them). `gms` and `ems` of a mission are what it pays; `unlimited` is an ammunition `unlimited_ammo` makes every player's. Titles are in the language `lang` names
    /// (<see cref="MissionTexts"/>), the rules never read them. Null when the catalogue has no missions.</summary>
    public JsonObject? WebMissionItems(string? lang = null)
    {
        if (missions.Count == 0)
            return null;
        lang = MissionTexts.Code(lang);
        var kinds = new SortedDictionary<long, string>();
        var list = new JsonArray();
        foreach (var m in missions.Values.OrderBy(m => m.Id).Where(m => EventOfMission(m.Id) is null))
        {
            var objectives = new JsonArray([.. m.Objectives.OrderBy(o => o.Id).Select(o => (Objective: o, Needs: Needs(o.Rule).ToList())).Where(x => x.Needs.Count > 0).Select(x => (JsonNode?)new JsonObject
            {
                ["id"] = x.Objective.Id, ["title"] = Texts.Text(lang, $"m{m.Id}.o{x.Objective.Id}", x.Objective.Title),
                ["needs"] = new JsonArray([.. x.Needs.Select(n =>
                {
                    foreach (var id in n.Ids)
                        kinds[id] = n.Kind;
                    return (JsonNode?)new JsonObject { ["kind"] = n.Kind, ["ids"] = new JsonArray([.. n.Ids.Select(i => (JsonNode?)i)]) };
                })]),
            })]);
            if (objectives.Count > 0)
                list.Add(new JsonObject { ["id"] = m.Id, ["title"] = Texts.Text(lang, $"m{m.Id}.title", m.Title), ["gms"] = m.Gm, ["ems"] = m.Em, ["objectives"] = objectives });
        }
        return new JsonObject
        {
            ["missions"] = list,
            ["items"] = new JsonArray([.. kinds.Select(k =>
            {
                var item = items[k.Key];
                return (JsonNode?)new JsonObject
                {
                    ["id"] = k.Key, ["name"] = C(item["name"]), ["variant"] = C(G(item, "variationname", null)) ?? "", ["kind"] = k.Value,
                    ["ems"] = Price(item, "price"), ["gms"] = Price(item, "silver_price"), ["buyable"] = Buyable(item), ["unlimited"] = IsUnlimitedAmmo(item),
                };
            })]),
        };
    }

    /// <summary>The ammunition each animal permits (GET /catalog/permitted-ammo): `ammo` (`[{id, name, variant}]`, every ammunition the store shows), `species` (`[{id, name, ammo: [ids]}]`, the normal animals' lists by the rule the kills are
    /// judged by, <see cref="Allowances"/>) and `event` (null, or `{name, title, species}` while a seasonal event runs: the lists of the animals it possesses and its creatures). The pages derive the reverse view (the animals an
    /// ammunition is permitted on) from the same lists.</summary>
    public JsonObject PermittedAmmo()
    {
        var ammo = items.Values.Where(i => Is(G(i, "cat", null), AmmoCategory) && !Py.Truthy(G(i, "hidden", null))).OrderBy(i => Py.L(i["id"])).ToList();
        JsonArray Rows(string? eventName) => new([.. Allowances(eventName).Select(a => (JsonNode?)new JsonObject
        {
            ["id"] = C(a.Species["id"]), ["name"] = C(a.Species["name"]), ["ammo"] = new JsonArray([.. ammo.Where(x => Permits(a.Allowed, x["id"])).Select(x => (JsonNode?)C(x["id"]))]),
        })]);
        var running = Seasonal is { } s && s.Running(Clock()) ? s.Name : null;
        return new JsonObject
        {
            ["ammo"] = new JsonArray([.. ammo.Select(a => (JsonNode?)new JsonObject { ["id"] = C(a["id"]), ["name"] = C(a["name"]), ["variant"] = C(G(a, "variationname", null)) ?? "" })]),
            ["species"] = Rows(null),
            ["event"] = running is null ? null : new JsonObject { ["name"] = running, ["title"] = C(facts.EventOf(running)?["title"]) ?? running, ["species"] = Rows(running) },
        };
    }
}
