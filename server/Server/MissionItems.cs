// The items the regular missions ask for and the ammunition each animal permits, as the website's and the launcher's "Mission items" and "Permitted ammunition" pages read them
// (GET /catalog/mission-items, GET /catalog/permitted-ammo). Both come from what the server already holds: the objectives' rules, the store and the ammunition rule. docs/server.md, "Mission items".
using System.Text.Json.Nodes;

namespace Resurgence.Server;

public sealed partial class State
{
    /// <summary>The items one objective asks for, each a kind (`weapon`, `ammo`, `sight`) and the ids of which the player needs one: the weapons of a rule that names weapons or a class of one calibre or model (<see cref="OneCalibreOrModel"/>; a broad class,
    /// `any weapon but` and `no sight` name none), the weapons that fire the ammunition of a rule with no weapon condition (when they are one calibre or model too), the ammunition and the sights it names. Only items the store shows; a requirement with none is left out.</summary>
    IEnumerable<(string Kind, long[] Ids)> Needs(Rule r)
    {
        long[] Shown(IEnumerable<long> ids) => [.. ids.Where(i => items.TryGetValue(i, out var item) && !Py.Truthy(G(item, "hidden", null))).Distinct().Order()];
        var w = WeaponsOf(r);
        IEnumerable<long[]> weapons = w switch
        {
            { Basis: WeaponBasis.Name or WeaponBasis.NameAndClass or WeaponBasis.Finish } => [Shown(w.Value.Ids)],
            { Basis: WeaponBasis.Class } when OneCalibreOrModel(w.Value.Ids) => [Shown(w.Value.Ids)],
            null => (r.Tests ?? []).Where(t => t.Check == Check.Ammo).Select(t => Shown(t.Ids!.SelectMany(FiringWeapons))).Where(OneCalibreOrModel),
            _ => [],
        };
        foreach (var ids in weapons.Where(i => i.Length > 0))
            yield return ("weapon", ids);
        foreach (var t in r.Tests ?? [])
            if ((t.Check == Check.Ammo || t.Check == Check.Scope && t.Ids is not null) && Shown(t.Ids!) is { Length: > 0 } ids)
                yield return (t.Check == Check.Ammo ? "ammo" : "sight", ids);
    }

    /// <summary>The weapons the catalogue lists as firing an ammunition: the weapons of its `fit` list, as the item's page shows them.</summary>
    IEnumerable<long> FiringWeapons(long ammunition) =>
        Arr((items.GetValueOrDefault(ammunition)?["fit"] as JsonObject)?[WeaponCategory.ToString()]).Select(f => Py.L(f!["id"]));

    /// <summary>Do these weapons share one calibre (the first word of a name that starts with a digit or a point: `.300`, `12`, `7mm`) or one model (the rest of the name: `Bolt Action Rifle`,
    /// `Anschütz 1780 D FL Bolt Action Rifle`, the whole name when it has no calibre)? Then they are a few weapons, not a class (`any shotgun`, `any bow`).</summary>
    bool OneCalibreOrModel(long[] ids)
    {
        var names = ids.Select(ItemName).Distinct().Select(n => n.IndexOf(' ') is > 0 and var sp && (n[0] == '.' || char.IsAsciiDigit(n[0])) ? (Calibre: n[..sp], Model: n[(sp + 1)..]) : (Calibre: "", Model: n)).ToList();
        return names.Count > 0 && (names.Select(n => n.Model).Distinct().Count() == 1 || names[0].Calibre != "" && names.Select(n => n.Calibre).Distinct().Count() == 1);
    }

    /// <summary>The names of the reserves an objective's rule asks the hunt to be in (a `reserve` condition or a place's reserves); none for an objective that can be done anywhere or that the rule does not tie to one.</summary>
    IEnumerable<string> ObjectiveReserves(Rule r) =>
        (r.Tests ?? []).Where(t => t.Check == Check.Reserve).SelectMany(t => t.Ids!).Concat(r.Zone?.Reserves ?? []).Distinct()
            .Select(i => reserves.GetValueOrDefault(i)).Where(n => !string.IsNullOrEmpty(n)).Select(n => n!).Order(StringComparer.Ordinal);

    /// <summary>The regular missions with what each asks for (GET /catalog/mission-items): `packs` (`[{id, title, missions: [ids]}]`, the mission packs in the catalogue's order, their missions in the pack's order), `missions` (`[{id, title, gms, ems, reserves: [names],
    /// objectives: [{id, title, reserves: [names], species, needs: [{kind, ids}]}]}]`, every catalogue mission but an event's own, with its objectives; `needs` is empty for an objective that names no item) and `items` (`[{id, name, variant, kind, ems, gms,
    /// buyable, unlimited}]`, every item a need lists, with today's prices as the store's list shows them). `gms` and `ems` of a mission are what it pays; `reserves` the names of the reserves it lists; `unlimited` is an ammunition
    /// `unlimited_ammo` makes every player's. Titles are in the language `lang` names (<see cref="MissionTexts"/>), the rules never read them. Null when the catalogue has no missions.</summary>
    public JsonObject? WebMissionItems(string? lang = null)
    {
        if (missions.Count == 0)
            return null;
        lang = MissionTexts.Code(lang);
        var kinds = new SortedDictionary<long, string>();
        var list = new JsonArray();
        foreach (var m in missions.Values.OrderBy(m => m.Id).Where(m => EventOfMission(m.Id) is null))
            list.Add(new JsonObject
            {
                ["id"] = m.Id, ["title"] = Texts.Text(lang, $"m{m.Id}.title", m.Title), ["gms"] = m.Gm, ["ems"] = m.Em,
                ["reserves"] = new JsonArray([.. (m.Reserves ?? []).Select(r => reserves.GetValueOrDefault(r)).Where(n => !string.IsNullOrEmpty(n)).Distinct().Select(n => (JsonNode?)n)]),
                ["objectives"] = new JsonArray([.. m.Objectives.Select(o => (JsonNode?)new JsonObject
                {
                    ["id"] = o.Id, ["title"] = Texts.Text(lang, $"m{m.Id}.o{o.Id}", o.Title),
                    ["reserves"] = new JsonArray([.. ObjectiveReserves(o.Rule).Select(n => (JsonNode?)n)]),
                    ["species"] = o.Rule.Species is { } sp && species.ContainsKey(sp) ? SpeciesName(sp) : null,
                    ["needs"] = new JsonArray([.. Needs(o.Rule).Select(n =>
                    {
                        foreach (var id in n.Ids)
                            kinds[id] = n.Kind;
                        return (JsonNode?)new JsonObject { ["kind"] = n.Kind, ["ids"] = new JsonArray([.. n.Ids.Select(i => (JsonNode?)i)]) };
                    })]),
                })]),
            });
        var shown = list.Select(m => (long)m!["id"]!).ToHashSet();
        var packs = new JsonArray([.. Arr(G(application, "mission_groups", null)).OfType<JsonObject>().Where(g => TryKey(g["id"], out _)).Select(g => (JsonNode?)new JsonObject
        {
            ["id"] = Py.L(g["id"]), ["title"] = Texts.Text(lang, $"g{Py.L(g["id"])}.title", Py.Str(G(g, "title", ""))),
            ["missions"] = new JsonArray([.. Ids(g["missions"]).Where(shown.Contains).Select(i => (JsonNode?)i)]),
        }).Where(g => g!["missions"]!.AsArray().Count > 0)]);
        var now = Clock();
        var until = kinds.Keys.SelectMany(i => new[] { "price", "silver_price" }.Select(k => SaleOn(items[i], k, now)?.Until)).Where(u => u is not null).Min();
        return new JsonObject
        {
            ["packs"] = packs,
            ["missions"] = list,
            ["until"] = until is { } end ? RewardEvents.Iso(end) : null,
            ["items"] = new JsonArray([.. kinds.Select(k =>
            {
                var item = items[k.Key];
                return (JsonNode?)new JsonObject
                {
                    ["id"] = k.Key, ["name"] = ItemTexts.Name(lang, item), ["group"] = C(item["name"]), ["variant"] = ItemTexts.Variant(lang, item) ?? "", ["kind"] = k.Value,
                    ["ems"] = Price(item, "price"), ["gms"] = Price(item, "silver_price"), ["buyable"] = Buyable(item), ["unlimited"] = IsUnlimitedAmmo(item),
                };
            })]),
        };
    }

    /// <summary>The ammunition each animal permits (GET /catalog/permitted-ammo): `ammo` (`[{id, name, variant, category, categoryName}]`, every ammunition the store shows with the store's sub-category of it), `reserves` (`[{id, name, species: [ids]}]`, the facts file's), `species` (`[{id, name, ammo: [ids]}]`, the normal animals' lists by the rule the kills are
    /// judged by, <see cref="Allowances"/>) and `event` (null, or `{name, title, species}` while a seasonal event runs: the lists of the animals it possesses and its creatures). The pages derive the reverse view (the animals an
    /// ammunition is permitted on) from the same lists.</summary>
    public JsonObject PermittedAmmo(string? lang = null)
    {
        lang = MissionTexts.Code(lang);
        var ammo = items.Values.Where(i => Is(G(i, "cat", null), AmmoCategory) && !Py.Truthy(G(i, "hidden", null))).OrderBy(i => Py.L(i["id"])).ToList();
        JsonArray Rows(string? eventName) => new([.. Allowances(eventName).Select(a => (JsonNode?)new JsonObject
        {
            ["id"] = C(a.Species["id"]), ["name"] = C(a.Species["name"]), ["ammo"] = new JsonArray([.. ammo.Where(x => Permits(a.Allowed, x["id"])).Select(x => (JsonNode?)C(x["id"]))]),
        })]);
        var titles = new Dictionary<string, JsonNode?>();  // the store's sub-category keys and their titles, as the inventory names them
        foreach (var c in Arr(G(application, "categories", null)))
            foreach (var sub in Arr(c!["subcategories"]))
                titles[Py.Str(sub!["id"])] = sub["title"];
        var running = Seasonal is { } s && s.Running(Clock()) ? s.Name : null;
        return new JsonObject
        {
            ["ammo"] = new JsonArray([.. ammo.Select(a => (JsonNode?)new JsonObject
            {
                ["id"] = C(a["id"]), ["name"] = ItemTexts.Name(lang, a), ["variant"] = ItemTexts.Variant(lang, a) ?? "",
                ["category"] = a["subcat"] is JsonObject sub && sub["id"] is { } cat ? Py.Str(cat) : "", ["categoryName"] = a["subcat"] is JsonObject s2 && s2["id"] is { } c2 ? C(titles.GetValueOrDefault(Py.Str(c2))) ?? "" : "",
            })]),
            ["reserves"] = new JsonArray([.. facts.ReserveSpecies.Select(r => (JsonNode?)new JsonObject { ["id"] = r.Id, ["name"] = r.Name, ["species"] = new JsonArray([.. r.Species.Select(i => (JsonNode?)i)]) })]),
            ["species"] = Rows(null),
            ["event"] = running is null ? null : new JsonObject { ["name"] = running, ["title"] = C(facts.EventOf(running)?["title"]) ?? running, ["species"] = Rows(running) },
        };
    }
}
