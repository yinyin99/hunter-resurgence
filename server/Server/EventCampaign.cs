// The running event's campaign (facts `events.<name>.campaign`): every harvest of the event's animal with one of its possessed coats (`events.<name>.coats.<species>.possessed`) made between the event's
// start and end counts toward one community total, by any account on any reserve. The panel shows the total, the player's own count, the tiers reached and the board; `admin event-prizes` pays the
// prizes after the end. docs/server.md, "Seasonal events".
using System.Text.Json.Nodes;

namespace Resurgence.Server;

public sealed partial class State
{
    /// <summary>A tier: reached when the community has `Min` (the facts' number divided by `event_community_divisor`, rounded up) hogs; `Em` is paid, `Name` the lantern trophy of the highest tier reached, `Image` its picture's file name
    /// (slot `trophy-<image>`), `TrophyId` the original's id of that award where it is known (null: the row has none).</summary>
    sealed record TierDef(long Level, long Min, long Em, string Name, string Image, long? TrophyId);

    sealed record CampaignDef(long Species, long[] Coats, long Qualify, TierDef[] Tiers);

    /// <summary>One account's count of the campaign's animals in the window.</summary>
    sealed record HogCount(long Account, string Handle, bool Plays, long Count);

    /// <summary>How many board rows the panel sends.</summary>
    const int CampaignBoardRows = 50;

    /// <summary>Where the game's host serves an award's picture (the static host's folder of the mirror, #1086).</summary>
    const string TrophyImagePath = "/static/img/trophies/";

    CampaignDef? CampaignOf(string eventName)
    {
        var content = facts.EventOf(eventName);
        if (content?["campaign"] is not JsonObject c)
            return null;
        var species = Py.L(c["species"]);
        return new(species, Ids(content["coats"]?[species.ToString()]?["possessed"]), Py.L(c["qualify"]),
                   [.. Arr(c["tiers"]).OfType<JsonObject>().Select(t => new TierDef(Py.L(t["level"]), (Py.L(t["min"]) + CommunityDivisor - 1) / CommunityDivisor, Py.L(t["em"]), Py.Str(t["name"]), Py.Str(t["image"]), Py.IsNum(t["trophy_id"]) ? Py.L(t["trophy_id"]) : null))
                         .OrderBy(t => t.Level)]);
    }

    /// <summary>Each account's harvests of the campaign's animal with a possessed coat of the event, whose time is in the event's window (a harvest page's `timestamp`); accounts with none are listed with 0, banned ones left out.
    /// ponytail: one query per account on every panel read; cache the counts when the number of accounts makes that slow.</summary>
    List<HogCount> CampaignCounts(CampaignDef c, SeasonalEvent e)
    {
        using var all = Store.Open();
        var coats = string.Join(',', c.Coats);
        return [.. all.Rows("SELECT id, handle, seasonal_events FROM accounts WHERE banned = 0").Select(a => new HogCount((long)a[0], (string)a[1], (long)a[2] != 0,
            (long)all.Sharing((long)a[0]).Scalar($"SELECT COUNT(*) FROM harvests WHERE account_id = $a AND json_extract(body, '$.species') = ? AND json_extract(body, '$.texture_id') IN ({coats})"
                                                 + " AND CAST(strftime('%s', json_extract(body, '$.timestamp')) AS INTEGER) >= ? AND CAST(strftime('%s', json_extract(body, '$.timestamp')) AS INTEGER) < ?",
                                                 c.Species, e.Start.ToUnixTimeSeconds(), e.End.ToUnixTimeSeconds())!))];
    }

    /// <summary>The panel's `campaign` (null when the event has none): `qualify`, the player's `own` count and whether they `qualified`, the `community` total (every account but the banned, those who opted out included), the `tiers`
    /// (`level`, `min`, `em`, `trophy` slot, `reached`), the `leaderboard` (the top 50 hunters who play events and have a hog: `rank`, `handle`, `avatar`, `count`; equal counts by handle; `rank` the player's own place, null without a hog)
    /// and `ends` (ISO 8601 UTC).</summary>
    JsonObject? CampaignPanel(long account, SeasonalEvent e, string site)
    {
        if (CampaignOf(e.Name) is not { } c)
            return null;
        var counts = CampaignCounts(c, e);
        var community = counts.Sum(n => n.Count);
        var board = counts.Where(n => n.Plays && n.Count > 0).OrderByDescending(n => n.Count).ThenBy(n => n.Handle, StringComparer.OrdinalIgnoreCase).ToList();
        var own = counts.FirstOrDefault(n => n.Account == account)?.Count ?? 0;
        var rank = board.FindIndex(n => n.Account == account);
        return new JsonObject
        {
            ["qualify"] = c.Qualify, ["own"] = own, ["qualified"] = own >= c.Qualify, ["community"] = community,
            ["tiers"] = new JsonArray([.. c.Tiers.Select(t => (JsonNode?)new JsonObject { ["level"] = t.Level, ["min"] = t.Min, ["em"] = t.Em, ["trophy"] = $"trophy-{t.Image.Replace('_', '-')}", ["reached"] = community >= t.Min })]),
            ["leaderboard"] = new JsonObject
            {
                ["rank"] = rank < 0 ? null : rank + 1,
                ["rows"] = new JsonArray([.. board.Take(CampaignBoardRows).Select((n, i) => (JsonNode?)new JsonObject { ["rank"] = i + 1, ["handle"] = n.Handle, ["avatar"] = AvatarUrl(n.Account, site), ["count"] = n.Count })]),
            },
            ["ends"] = e.End.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'"),
        };
    }

    /// <summary>A mission's reward texts as `{kind, amount, item_id, name, slot}`: `N gm$` and `N em$` are currency; a text that is a catalogue item's name (without its parenthesis) is that item (slot `item-<id>`);
    /// the text that is the event's `mission_trophy` (facts) is the mission's trophy (slot `trophy-<event>-mission`, the event's underscores as hyphens); anything else an item with no id and no picture.</summary>
    JsonArray RewardList(JsonNode? rewards, string eventName) => new([.. Arr(rewards).OfType<JsonObject>().Select(x => Py.Str(G(x, "text", "")).Trim()).Select(text =>
    {
        if (Reward.Match(text) is { Success: true } paid)
            return new JsonObject { ["kind"] = paid.Groups[2].Value.ToLowerInvariant(), ["amount"] = long.Parse(paid.Groups[1].Value), ["item_id"] = null, ["name"] = text, ["slot"] = null };
        if (items.FirstOrDefault(i => string.Equals(Py.Str(G(i.Value, "name", "")).Split(" (")[0], text, StringComparison.OrdinalIgnoreCase)) is { Value: not null } item)
            return new JsonObject { ["kind"] = "item", ["amount"] = null, ["item_id"] = item.Key, ["name"] = text, ["slot"] = $"item-{item.Key}" };
        var trophy = string.Equals(text, (string?)facts.EventOf(eventName)?["mission_trophy"], StringComparison.OrdinalIgnoreCase);
        return new JsonObject { ["kind"] = trophy ? "trophy" : "item", ["amount"] = null, ["item_id"] = null, ["name"] = text, ["slot"] = trophy ? $"trophy-{eventName.Replace('_', '-')}-mission" : null };
    }).Select(r => (JsonNode?)r)]);

    /// <summary>`admin event-prizes [--apply]`: after the event's end, each account that plays events and made at least `qualify` of the campaign's animals gets the em$ of every tier the community reached
    /// (summed) and the lantern trophy of the highest one (a `Trophy/list` row, shown on the profile's trophies tab), once: `event_prizes` records what an account was given. Without `apply` it only lists them.</summary>
    public List<string> EventPrizes(bool apply)
    {
        if (Seasonal is not { } e || CampaignOf(e.Name) is not { } c)
            return ["no event with a campaign is set: nothing to give"];
        if (Clock() < e.End.ToUnixTimeSeconds())
            return [$"the event ends at {e.End:u}: its prizes are given after that"];
        var counts = CampaignCounts(c, e);
        var community = counts.Sum(n => n.Count);
        var reached = c.Tiers.Where(t => community >= t.Min).ToList();
        if (reached.Count == 0)
            return [$"the community made {community} (the first tier needs {c.Tiers.FirstOrDefault()?.Min}): no prize"];
        var (em, top) = (reached.Sum(t => t.Em), reached[^1]);
        var title = Py.Str(G(facts.EventOf(e.Name) ?? new JsonObject(), "title", e.Name));
        var lines = new List<string>();
        var given = 0;
        foreach (var n in counts.Where(n => n.Plays && n.Count >= c.Qualify).OrderBy(n => n.Account))
        {
            using var con = Con(n.Account);
            con.Begin();
            if (con.Scalar("SELECT 1 FROM event_prizes WHERE event = ? AND account_id = ?", e.Name, n.Account) is not null)
                continue;
            lines.Add($"{n.Account} {n.Handle}: {n.Count}: {(apply ? "gave" : "would give")} {em} em$ and {top.Name}");
            given++;
            if (!apply)
                continue;
            if (AddCurrency(con, "em", em, $"{title} community prize") is { } balance)
                con.Exec("INSERT INTO pending (account_id, body) VALUES ($a, ?)", Py.Dumps(new JsonObject { ["amount"] = balance.DeepClone(), ["type"] = "em", ["update"] = 15 }));
            // a row like the restored award rows: the picture is the one the game's host serves (#1086, as Facts.FixTrophyYear builds it); `trophy_id` only where the original's id is known
            var row = new JsonObject
            {
                ["id"] = (long)con.Scalar("SELECT COALESCE(MAX(CAST(id AS INTEGER)), 0) + 1 FROM trophies WHERE account_id = $a AND source = '/v1/Trophy/list'")!,
                ["image"] = $"{baseUrl}{TrophyImagePath}{top.Image}.png", ["name"] = top.Name, ["competition_id"] = null, ["competition_name"] = null, ["ts"] = (long)Clock(),
            };
            if (top.TrophyId is { } trophyId)
                row["trophy_id"] = trophyId;
            PlayerRows.AddTrophy(con, "/v1/Trophy/list", row["id"]!.ToString(), row);
            con.Exec("INSERT INTO event_prizes (event, account_id, level, em, ts) VALUES (?, $a, ?, ?, ?)", e.Name, top.Level, em, (long)Clock());
            con.Commit();
        }
        lines.Add($"{(apply ? "gave" : "dry run: would give")} {em} em$ and {top.Name} to {given} accounts (the community made {community}, tiers reached: {reached.Count}){(apply ? "" : "; add --apply to give")}");
        return lines;
    }
}
