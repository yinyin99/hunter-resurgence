// Lodge edits and trophy visibility (community server): the lodge rows a restore wrote or a store purchase made, edited in place, and the
// lodge reads of any account. A lodge exists when its rows do; a restore brings its own and the store item of a lodge type adds one (<see cref="GrantLodge"/>).
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Resurgence.Server;

public sealed partial class State
{
    internal const string LodgeList = "/game/user/lodges", LodgeOne = "/game/user/lodge";
    const int MaxText = 100, MaxSlots = 200;  // generous (the largest lodge has 163 animal slots): other players download the whole lodge

    /// <summary>Deliver the items (<see cref="Deliver"/>), and a lodge for each unit of a lodge item of the facts file (inside the caller's transaction); the new rows' guids.</summary>
    long[] Give(Db con, IEnumerable<long> itemIds)
    {
        long[] ids = [.. itemIds];
        var guids = Deliver(con, ids, ItemInfo);
        foreach (var id in ids)
            if (facts.LodgeOfItem(id) is { } type)
                GrantLodge(con, id, type);
        return guids;
    }

    /// <summary>One new lodge of the layout, named for it, unlocked, empty, style 0: the two rows of a lodge (the list's and the single's) under the account's next lodge id.</summary>
    static void GrantLodge(Db con, long item, (long Engine, string Name, string Define) type)
    {
        var id = (long)con.Scalar("SELECT COALESCE(MAX(CAST(id AS INTEGER)), 0) + 1 FROM lodges WHERE account_id = $a")!;
        var row = new JsonObject
        {
            ["id"] = id, ["locked"] = false, ["lodge_engine_id"] = type.Engine, ["lodge_type_define"] = type.Define, ["lodge_type_id"] = item, ["name"] = type.Name, ["style_id"] = 0,
        };
        PlayerRows.AddLodge(con, LodgeList, id.ToString(), row);
        row["animal_slots"] = new JsonArray();
        row["weapon_slots"] = new JsonArray();
        PlayerRows.AddLodge(con, LodgeOne, id.ToString(), row);
    }

    /// <summary>How the game reads a lodge value (jsoncpp, no error handling: a value of another type closes the game while the lodge loads, for every visitor of the lodge too).</summary>
    enum Read { Unsigned, Signed, Number, Text, Object }

    static readonly Dictionary<string, Read> LodgeReads = new() { ["lodge_type_id"] = Read.Signed, ["lodge_engine_id"] = Read.Signed, ["style_id"] = Read.Signed, ["name"] = Read.Text };
    static readonly Dictionary<string, Read> AnimalReads = new() { ["slot_id"] = Read.Unsigned, ["trophy_id"] = Read.Unsigned, ["pose_id"] = Read.Signed, ["rotation"] = Read.Number, ["base_texture"] = Read.Text };
    static readonly Dictionary<string, Read> WeaponReads = new() { ["weapon_id"] = Read.Unsigned, ["slot_id"] = Read.Unsigned, ["rotation"] = Read.Number };
    static readonly Dictionary<string, Read> DetailReads = new()
    {
        ["species"] = Read.Unsigned, ["gender"] = Read.Unsigned, ["texture_id"] = Read.Unsigned, ["holed"] = Read.Unsigned, ["antlers_seed"] = Read.Signed, ["reserve_id"] = Read.Signed,
        ["antlers_score_percentage"] = Read.Number, ["scale"] = Read.Number, ["score"] = Read.Number, ["weight"] = Read.Number,
        ["base_texture"] = Read.Text, ["fur_texture"] = Read.Text, ["timestamp"] = Read.Text, ["additional_data"] = Read.Object,
    };
    static readonly Dictionary<string, Read> ExtraReads = new() { ["tail_feather_scale"] = Read.Number };

    /// <summary>A value as the game reads it, else null (a missing key or null reads safely, so a value that cannot be read is left out, not guessed). An integer kind takes an integer in range, text holding one
    /// (the original API sent numbers as text too: sent as the integer), or a real in range (the game cuts it: sent as the integer, so a stored `2.0` is 2); a number kind a finite number, or text holding a number (sent as the number);
    /// a text kind text, and for `timestamp` a number (Unix seconds) written as the server writes one; an object kind an object. A value that is returned unchanged is the same node.</summary>
    static JsonNode? Readable(JsonNode v, Read kind, string key)
    {
        if (kind == Read.Object) return v is JsonObject ? v : null;
        if (v is not JsonValue j || Py.IsBool(j)) return null;
        var (isText, isInt) = (Py.IsStr(j), Py.IsInt(j));
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        if (kind == Read.Text)
            return isText ? v : key == "timestamp" && Py.D(j) is > -62135596800 and < 253402300800 and var secs ? JsonValue.Create(RewardEvents.Iso((long)Math.Floor(secs))) : null;
        double d;
        if (!isText) d = Py.D(j);
        else if (!double.TryParse((string)j!, System.Globalization.NumberStyles.Float, inv, out d)) return null;
        if (!double.IsFinite(d)) return null;
        if (key == "trophy_id" && d % 1 != 0) return null;  // a fraction is no trophy id: it is not cut to another trophy's
        if (kind == Read.Number) return isText ? JsonValue.Create(d) : v;
        var (low, high) = kind == Read.Unsigned ? (0d, (double)uint.MaxValue) : (int.MinValue, int.MaxValue - 1d);
        if (d < low || d > high || isText && !long.TryParse((string)j!, System.Globalization.NumberStyles.AllowLeadingSign, inv, out _)) return null;  // text must hold an integer
        return isInt ? v : JsonValue.Create((long)d);
    }

    /// <summary>A lodge slot's `trophy_id` as the game can read it, else null (an empty slot): an integer 0..4294967295 stays, text holding one or a whole real (`7.0`) becomes that integer. A fraction is no id: it is not cut to another trophy's.</summary>
    internal static JsonNode? TrophyId(JsonNode? n) => n is null ? null : Readable(n, Read.Unsigned, "trophy_id")?.DeepClone();

    /// <summary>The keys of the object the game reads, each as <see cref="Readable"/>; one left out is logged (account, lodge, place, key; never the value).</summary>
    static void Sendable(JsonObject o, Dictionary<string, Read> reads, long account, string lodge, string place)
    {
        foreach (var (key, kind) in reads)
            if (o[key] is { } v && Readable(v, kind, key) is var sent)
            {
                if (sent is null)
                {
                    o.Remove(key);
                    Console.WriteLine($"lodges: account {account} lodge {lodge} {place}{key} left out of the reply (not a value the game reads)");
                }
                else if (!ReferenceEquals(sent, v)) o[key] = sent;
            }
    }

    /// <summary>One lodge row about to be sent: every value the game reads has the type it reads (<see cref="Readable"/>; the stored rows stay as they are), and `id` is the requested lodge's (else the row's own, read the same way).</summary>
    static void Sendable(long account, JsonObject lodge, int position, long? requested)
    {
        if (requested is { } asked) lodge["id"] = asked;
        else Sendable(lodge, new() { ["id"] = Read.Signed }, account, $"at position {position}", "");
        var label = lodge["id"]?.ToJsonString() ?? $"at position {position}";
        Sendable(lodge, LodgeReads, account, label, "");
        foreach (var (list, reads) in new[] { ("animal_slots", AnimalReads), ("weapon_slots", WeaponReads) })
            if (lodge[list] is JsonArray slots)
                for (var i = 0; i < slots.Count; i++)
                    if (slots[i] is JsonObject slot)
                    {
                        Sendable(slot, reads, account, label, $"{list}[{i}].");
                        if (slot["trophy_details"] is JsonObject details)
                        {
                            Sendable(details, DetailReads, account, label, $"{list}[{i}].trophy_details.");
                            if (details["additional_data"] is JsonObject extra) Sendable(extra, ExtraReads, account, label, $"{list}[{i}].trophy_details.additional_data.");
                        }
                    }
    }

    /// <summary>Every animal slot of a lodge row keeps only what <see cref="TrophyId"/> reads from its `trophy_id` (an unreadable id becomes null: an empty slot): what a restore stores.</summary>
    internal static void ReadableTrophyIds(JsonNode? lodge)
    {
        foreach (var slot in (lodge?["animal_slots"] as JsonArray ?? []).OfType<JsonObject>())
            if (slot["trophy_id"] is { } sent) slot["trophy_id"] = TrophyId(sent);
    }

    /// <summary>At start (community servers): <see cref="BackfillLodges(long)"/> for every account.</summary>
    public void BackfillLodges()
    {
        foreach (var account in Store.AccountIds())
            BackfillLodges(account);
    }

    /// <summary>An account that owns more units of a lodge item than it has lodges of that type (a purchase made before the store added lodges, or a restore's inventory)
    /// gets the missing lodges (<see cref="GrantLodge"/>). A lodge counts once by id, with the first usable `lodge_type_id` of its rows (the list's first; `780`, `780.0` or `"780"`).
    /// Run at start and after each restore. Idempotent: a second run finds none. An account whose data fails is left as it was (its transaction is dropped).</summary>
    public void BackfillLodges(long account)
    {
        try
        {
            using var con = Con(account);
            con.Begin();
            var types = new Dictionary<long, long>();  // lodge id -> type (0: none usable yet)
            foreach (var r in con.Rows("SELECT CAST(id AS INTEGER), node FROM lodges WHERE account_id = $a AND source IN (?, ?) ORDER BY source = ? DESC", LodgeList, LodgeOne, LodgeList))
            {
                var id = (long)r[0];  // the allocator's reading of an id: "03" and "3.0" are one lodge
                if (types.GetValueOrDefault(id) == 0)
                    types[id] = JsonNode.Parse((string)r[1]) is JsonObject node && (TryKey(node["lodge_type_id"], out var type) || Py.IsStr(node["lodge_type_id"]) && long.TryParse((string)node["lodge_type_id"]!, out type)) ? type : 0;
            }
            var have = types.Values.GroupBy(t => t).ToDictionary(g => g.Key, g => g.Count());
            foreach (var r in con.Rows("SELECT item_id, COUNT(*) FROM items WHERE account_id = $a GROUP BY item_id"))
                if (facts.LodgeOfItem((long)r[0]) is { } type)
                    for (var missing = (long)r[1] - have.GetValueOrDefault((long)r[0]); missing > 0; missing--)
                        GrantLodge(con, (long)r[0], type);
            FitStored(con);
            NoticeBigLodge(con);
            con.Commit();
        }
        catch (Exception e)  // restored rows are player uploads: whatever shape throws, only that account is skipped
        {
            Console.WriteLine($"lodges: account {account} left as it was ({e.Message})");
        }
    }

    /// <summary>The stored lodges of the account given the slot fields of <see cref="Fit"/> (rows saved before the server set them). A row that already has them is not written.</summary>
    void FitStored(Db con)
    {
        var rows = con.Rows("SELECT n, CAST(id AS INTEGER), node FROM lodges WHERE account_id = $a AND source IN (?, ?)", LodgeList, LodgeOne)
            .Select(r => (N: r[0], Id: (long)r[1], Node: JsonNode.Parse((string)r[2]) as JsonObject)).Where(r => r.Node is not null).ToList();
        var engines = new Dictionary<long, JsonNode?>();  // the list's row and the single's name the layout alike; either may lack it
        foreach (var r in rows)
            if (Py.IsNum(r.Node!["lodge_engine_id"])) engines.TryAdd(r.Id, r.Node["lodge_engine_id"]);
        foreach (var r in rows)
            if (Fit(r.Node!, engines.GetValueOrDefault(r.Id)))
                con.Exec("UPDATE lodges SET node = ? WHERE account_id = $a AND n = ?", Py.Dumps(r.Node!), r.N);
    }

    /// <summary>A lodge with this many mounted trophies or more gets its owner the inbox message of <see cref="NoticeBigLodge"/> (#974).</summary>
    internal const int BigLodge = 75;
    /// <summary>The message's opening words are the once-only marker (<see cref="NoticeBigLodge"/> looks for them in the notice sender's messages): never reword them, or every qualifying owner gets the message again. Words after them may change.</summary>
    const string BigLodgeNoticeStart = "Your trophy lodge ";
    const int NoticeNameChars = 60;

    /// <summary>
    /// The account owns a lodge with <see cref="BigLodge"/> mounted trophies or more: one inbox message from the notice sender, naming its largest such lodge (the lowest id on a tie). The game keeps a lodge's trophies in memory after the player
    /// leaves it, and with about 100 or more a hunt can run out of the 32-bit game's memory (docs/server.md, "Lodges and trophy visibility"). Once per account, ever: the message is its own marker (a restore keeps messages), so a later start, restore or save finds it and sends none.
    /// A mounted trophy is an animal slot with a `trophy_id`, counted once per id over the lodge's two rows. Nothing is limited or hidden: the lodge is sent whole. Inside the caller's transaction (start, restore, a lodge save).
    /// </summary>
    static void NoticeBigLodge(Db con)
    {
        // a notice is a courtesy: whatever its reading of restored rows throws, it is logged and the caller's work (a lodge save, the start's lodge pass) goes on
        try
        {
            if (con.Scalar("SELECT 1 FROM messages WHERE account_id = $a AND sender = ? AND content LIKE ?", SYSTEM_SENDER, BigLodgeNoticeStart + "%") is not null) return;
            var mounted = new Dictionary<long, HashSet<string>>();  // lodge id (as the allocator reads it) -> the trophy ids its slots hold
            var names = new Dictionary<long, string>();
            foreach (var r in con.Rows("SELECT CAST(id AS INTEGER), node FROM lodges WHERE account_id = $a AND source IN (?, ?) ORDER BY source = ? DESC, n", LodgeOne, LodgeList, LodgeOne))
            {
                if (JsonNode.Parse((string)r[1]) is not JsonObject node) continue;
                var id = (long)r[0];
                if (Py.IsStr(node["name"])) names.TryAdd(id, ((string)node["name"]!).Trim());
                if (!mounted.TryGetValue(id, out var held)) mounted[id] = held = [];
                foreach (var slot in (node["animal_slots"] as JsonArray ?? []).OfType<JsonObject>())
                    if (TrophyId(slot["trophy_id"]) is { } trophy) held.Add(Py.Str(trophy));  // only an id the game can read: another value in a stored slot is no trophy
            }
            var (largest, count) = mounted.OrderByDescending(m => m.Value.Count).ThenBy(m => m.Key).Select(m => (m.Key, m.Value.Count)).FirstOrDefault();
            if (count < BigLodge) return;
            var name = names.GetValueOrDefault(largest) is { Length: > 0 } n ? n : $"#{largest}";
            if (name.Length > NoticeNameChars) name = name[..(char.IsHighSurrogate(name[NoticeNameChars - 1]) ? NoticeNameChars - 1 : NoticeNameChars)] + "…";
            Uploads.Notify(con, $"{BigLodgeNoticeStart}{name} holds {count} trophies. The game keeps a lodge's trophies in memory after you leave it, and with about 100 or more it can close during the next hunt. "
                + "To avoid it: keep a lodge under about 60 trophies (move some to another lodge), or restart the game after visiting it before you hunt.");
        }
        catch (Exception e)
        {
            Console.WriteLine($"lodges: no big lodge notice ({e.Message})");
        }
    }

    /// <summary>The saved `lodge_contents` of a section save that was restored before it was read as lodges: kept whole in `extras` under this name.</summary>
    const string LodgeContentsExtra = "json_lodge_contents.json";

    /// <summary>`admin backfill-lodges`: for every account (or `only`) with <see cref="LodgeContentsExtra"/> in its extras, each listed lodge (a `/game/user/lodges` row) that has no `/game/user/lodge` row gets the
    /// saved contents as that row (the animals it mounts are shown as trophies at read time, <see cref="MountedRows"/>). A lodge that has contents is never touched, so a second run adds nothing. One line per
    /// account and lodge. Without `apply` the same rows are made and dropped: nothing is written.</summary>
    public List<string> BackfillLodgeContents(bool apply, long? only = null)
    {
        var lines = new List<string>();
        foreach (var account in only is { } one ? [one] : Store.AccountIds())
        {
            try
            {
                using var con = Con(account);
                con.Begin(apply);  // a dry run only reads: it never holds the write lock (#1199)
                var added = false;
                if (con.Scalar("SELECT body FROM extras WHERE account_id = $a AND path = ?", LodgeContentsExtra) is not string body || JsonNode.Parse(body) is not JsonObject saved) continue;
                var contents = saved.Where(kv => long.TryParse(kv.Key, out _) && kv.Value is JsonObject).ToLookup(kv => long.Parse(kv.Key), kv => (JsonObject)kv.Value!);
                var held = con.Rows("SELECT CAST(id AS INTEGER) FROM lodges WHERE account_id = $a AND source = ?", LodgeOne).Select(r => (long)r[0]).ToHashSet();
                foreach (var r in con.Rows("SELECT id, CAST(id AS INTEGER) FROM lodges WHERE account_id = $a AND source = ? ORDER BY 2, n", LodgeList))
                {
                    var (id, number) = ((string)r[0], (long)r[1]);
                    if (!held.Add(number) || contents[number].FirstOrDefault() is not { } lodge) continue;
                    if (apply)
                        PlayerRows.AddLodge(con, LodgeOne, id, lodge.DeepClone());
                    added = true;
                    var slots = ((lodge["animal_slots"] as JsonArray)?.Count ?? 0) + ((lodge["weapon_slots"] as JsonArray)?.Count ?? 0);
                    lines.Add($"account {account} lodge {number}: {(apply ? "added" : "would add")}, {slots} slots");
                }
                if (apply)
                {
                    if (added) Aggregates.Rebuild(con, account);  // the mounted animals are candidates of an account without saved bests: its Season 1 rows may change
                    con.Commit();
                }
            }
            catch (Exception e)  // restored rows are player uploads: whatever shape throws, only that account is skipped
            {
                lines.Add($"account {account}: left as it was ({e.Message})");
            }
        }
        return lines;
    }

    /// <summary>A reply of `/gameengine/trophylodge/<key>`; null for a key the facts file lacks.</summary>
    public byte[]? LodgeCatalogueReply(string key) => facts.LodgeCatalogue(key) is { } node ? Py.DumpBytes(node) : null;

    static readonly string[] AnimalSlotKeys = ["slot_id", "trophy_id", "pose_id", "rotation", "base_texture", "is_skull"];
    static readonly string[] WeaponSlotKeys = ["slot_id", "weapon_id", "rotation"];

    static readonly (string Key, Func<JsonNode?, JsonNode?> Check)[] SlotFields =
        [("name", Text), ("animal_slots", v => Slots(v, AnimalSlotKeys)), ("weapon_slots", v => Slots(v, WeaponSlotKeys))];

    static readonly (string Key, Func<JsonNode?, JsonNode?> Check)[] GameSaveFields = [SlotFields[1], SlotFields[2]];

    static readonly (string Key, Func<JsonNode?, JsonNode?> Check)[] SettingFields =
        [("name", Text), ("locked", v => Is(v, JsonValueKind.True, JsonValueKind.False)), ("style_id", v => v is null ? null : Is(v, JsonValueKind.Number))];  // no style: null

    /// <summary>A copy of a value of one of these kinds; anything else (null too) is a bad request.</summary>
    static JsonNode Is(JsonNode? v, params JsonValueKind[] kinds) =>
        v is JsonValue j && kinds.Contains(j.GetValueKind()) ? v.DeepClone() : throw new FormatException();

    static JsonNode Text(JsonNode? v) => Is(v, JsonValueKind.String) is var text && text.GetValue<string>().Length <= MaxText ? text : throw new FormatException();

    /// <summary>The slots of a lodge: at most MaxSlots objects with a numeric `slot_id`, each reduced to the slot's own keys; a value is a number, true or false
    /// (`base_texture` also a short text, the name of its texture).</summary>
    static JsonNode Slots(JsonNode? v, string[] keys)
    {
        var list = v as JsonArray ?? throw new FormatException();
        if (list.Count > MaxSlots) throw new FormatException();
        var copy = new JsonArray();
        foreach (var item in list)
        {
            if (item is not JsonObject slot || !Py.IsNum(slot["slot_id"])) throw new FormatException();
            var kept = new JsonObject();
            foreach (var key in keys)
                if (slot.TryGetPropertyValue(key, out var value))
                    kept[key] = value is null ? null : key == "base_texture" && value is JsonValue { } t && t.GetValueKind() == JsonValueKind.String ? Text(value)
                        : Is(value, JsonValueKind.Number, JsonValueKind.True, JsonValueKind.False);
            copy.Add(kept);
        }
        return copy;
    }

    /// <summary>Slot types (`type` of a `lodge/<layout>` animal slot) that show a trophy as a full body: round displays (4, 8) and platforms (6, 7, 9). The catalogue
    /// does not carry it; every restored lodge agrees with this table, the other types (wall plaques, bird plaque, skull mounts) hang a head.</summary>
    static readonly long[] FullBodyTypes = [4, 6, 7, 8, 9];

    /// <summary>The lodge's animal slots as the game needs them, from the slot's type (the layout's `lodge/<engine>` slot of the same id): `is_full_body` on every slot,
    /// `rotation: 0` on a mounted slot of a type that can rotate (`slot/animal` `can_rotate`) that has none. True when something changed. A layout or slot the
    /// facts lack is left alone.</summary>
    bool Fit(JsonObject lodge, JsonNode? engine)
    {
        if (!TryKey(engine, out var layoutNumber) || facts.LodgeCatalogue($"lodge/{layoutNumber}")?["animal_slots"] is not JsonArray layout || lodge["animal_slots"] is not JsonArray slots) return false;
        var types = new Dictionary<long, long>();  // slot id -> type
        foreach (var place in layout.OfType<JsonObject>())
            if (TryKey(place["id"], out var id) && TryKey(place["type"], out var type)) types.TryAdd(id, type);
        var rotates = (facts.LodgeCatalogue("slot/animal") as JsonArray ?? []).OfType<JsonObject>().Where(t => t["can_rotate"] is JsonValue v && v.TryGetValue(out bool can) && can)
            .Select(t => Py.L(t["id"])).ToHashSet();
        var changed = false;
        foreach (var slot in slots.OfType<JsonObject>())
            if (TryKey(slot["slot_id"], out var slotId) && types.TryGetValue(slotId, out var type))
            {
                var full = FullBodyTypes.Contains(type);
                if (slot["is_full_body"] is not JsonValue flag || !flag.TryGetValue(out bool stored) || stored != full) (slot["is_full_body"], changed) = (full, true);  // a stored 1 or "true" is no flag: rewritten
                if (slot["trophy_id"] is not null && rotates.Contains(type) && !slot.ContainsKey("rotation")) (slot["rotation"], changed) = (0, true);
            }
        return changed;
    }

    /// <summary>Give each new slot the keys it lacks from the stored slot of the same `slot_id` when it holds the same trophy or weapon (`trophy_details`).
    /// The game saves a lodge without them whenever the player leaves it.</summary>
    static void Carry(JsonArray slots, JsonArray stored)
    {
        foreach (var slot in slots.OfType<JsonObject>())
            if (stored.OfType<JsonObject>().FirstOrDefault(s => SameId(s["slot_id"], slot["slot_id"])) is { } old)
            {
                var same = SameId(old["trophy_id"], slot["trophy_id"]) && SameId(old["weapon_id"], slot["weapon_id"]);
                foreach (var (key, value) in old)
                    if (!slot.ContainsKey(key) && same)
                        slot[key] = value?.DeepClone();
            }
    }

    /// <summary>Two ids that are one number: a lodge restored before #1091 can store `"7"` where the game sends 7.</summary>
    static bool SameId(JsonNode? a, JsonNode? b) => Py.Eq(a, b) || IdOf(a) is { } x && x == IdOf(b);

    static long? IdOf(JsonNode? n) =>
        TryKey(n, out var k) ? k : Py.IsStr(n) && long.TryParse((string)n!, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out k) ? k : null;

    /// <summary>The stored slots with each one the game sent replaced by it (by `slot_id`, <see cref="Carry"/> having filled what it omits), then the sent slots the lodge had none of: a slot the game did not send stays.</summary>
    static JsonArray Merge(JsonArray sent, JsonArray stored)
    {
        var merged = new JsonArray();
        var used = new HashSet<JsonNode>();
        foreach (var old in stored)
            if (old is JsonObject o && sent.OfType<JsonObject>().FirstOrDefault(n => SameId(n["slot_id"], o["slot_id"])) is { } now) { merged.Add(now.DeepClone()); used.Add(now); }
            else merged.Add(old?.DeepClone());
        foreach (var now in sent.OfType<JsonObject>().Where(n => !used.Contains(n)))
            merged.Add(now.DeepClone());
        return merged;
    }

    /// <summary>Set `lodge_id`, `slot_id` and `pose_id` of each trophy row from the account's lodges: the slot that holds the trophy now, else (a row
    /// that named a lodge the account has) none, so a trophy taken down or moved shows where it is. A row of no lodge stays as it is.</summary>
    void Mount(long account, List<JsonNode?> trophies)
    {
        var lodges = Restored(account, "lodges", LodgeOne).Concat(Restored(account, "lodges", LodgeList)).OfType<JsonObject>().ToList();
        var mounts = new Dictionary<string, JsonObject>();
        foreach (var lodge in lodges)
            foreach (var slot in (lodge["animal_slots"] as JsonArray ?? []).OfType<JsonObject>())
                if (TrophyId(slot["trophy_id"]) is { } id)
                    mounts.TryAdd(Py.Str(id), new JsonObject { ["lodge_id"] = C(lodge["id"]), ["slot_id"] = C(slot["slot_id"]), ["pose_id"] = C(slot["pose_id"]) });
        var known = lodges.Select(l => Py.Str(l["id"])).ToHashSet();
        foreach (var row in trophies.OfType<JsonObject>())
            if (mounts.TryGetValue(Py.Str(row["id"]), out var at) || row["lodge_id"] is { } held && known.Contains(Py.Str(held)))
                foreach (var key in new[] { "lodge_id", "slot_id", "pose_id" })
                    row[key] = C(at?[key]);
    }

    /// <summary>`/game/user/<id>/lodges` of an account: its lodges, each animal slot with its `trophy_details`. <paramref name="shared"/>: another player reads them, so a lodge that is locked is left out (the selection page hides it too).
    /// A lodge is locked when either of its two rows (the list's and the contents') says so, since a restore or <see cref="BackfillLodgeContents"/> can leave them apart. Both rows are read by one statement, so the lodges returned and the locks
    /// decided on are one snapshot: a lodge locked while the reply is made is either in it as it was before the lock or not in it.</summary>
    public byte[] LodgesReply(long account, bool shared = false)
    {
        List<JsonNode?> list;
        HashSet<long> locked;
        using (var con = Con(account))
        {
            var rows = con.Rows("SELECT source, CAST(id AS INTEGER), node FROM lodges WHERE account_id = $a AND source IN (?, ?) ORDER BY n", LodgeList, LodgeOne)
                .Select(r => (Source: (string)r[0], Id: (long)r[1], Node: JsonNode.Parse((string)r[2]))).ToList();
            list = [.. rows.Where(r => r.Source == LodgeList).Select(r => r.Node)];
            locked = shared ? [.. rows.Where(r => Py.Truthy(r.Node?["locked"])).Select(r => r.Id)] : [];
        }
        return Py.DumpBytes(new JsonArray(WithTrophies(account, list).Where(l => !(shared && (Py.Truthy(l?["locked"]) || TryKey(l?["id"], out var id) && locked.Contains(id)))).ToArray()));
    }

    /// <summary>One lodge as `/game/user/<id>/lodges/<lodge>` sends it; null when the account has none with this id. The game draws the lodge's `weapon_slots` only when `weapon_slots_unlocked` is true. Every recorded original lodge
    /// that holds weapons has it true, and every flagged lodge on this server belongs to an account owning the gun rack item of its layout (the layout's `weapon_slots_item_define`), so the flag is taken to be that ownership (inferred)
    /// and set from the inventory here: a rack bought later, or a restored lodge that lacked the flag, shows its weapons, and a sold rack hides them. A lodge whose layout or rack item is unknown keeps what is stored.
    /// <paramref name="shared"/>: another player reads it; <paramref name="hidden"/> is then true, and the reply null, when either row of the lodge is locked (as <see cref="LodgesReply"/>), whether or not it has contents. The lock is read with the contents returned, in one statement, and the rows are matched by the id's number, as the list does (a restored `"03"` and `"3"` are one lodge).</summary>
    public byte[]? LodgeReply(long account, long id, bool shared, out bool hidden)
    {
        hidden = false;
        List<(string Source, JsonNode? Node)> rows;
        using (var con = Con(account))
            rows = [.. con.Rows("SELECT source, node FROM lodges WHERE account_id = $a AND source IN (?, ?) AND CAST(id AS INTEGER) = ? ORDER BY n", LodgeList, LodgeOne, id).Select(r => ((string)r[0], JsonNode.Parse((string)r[1])))];
        if (shared && rows.Any(r => Py.Truthy(r.Node?["locked"])))
        {
            hidden = true;
            return null;
        }
        if (rows.Find(r => r.Source == LodgeOne).Node is not { } contents) return null;
        if (WithTrophies(account, [contents], id).FirstOrDefault() is not { } node) return null;
        if (node is JsonObject lodge && RackOwned(account, lodge["lodge_engine_id"]) is { } unlocked) lodge["weapon_slots_unlocked"] = unlocked;
        return Py.DumpBytes(node);
    }

    public byte[]? LodgeReply(long account, long id) => LodgeReply(account, id, false, out _);

    /// <summary>Whether the account owns the gun rack item of the layout; null when the layout or its rack item is not known.</summary>
    bool? RackOwned(long account, JsonNode? engine)
    {
        if (!TryKey(engine, out var layout) || facts.LodgeCatalogue($"lodge/{layout}")?["weapon_slots_item_define"] is not JsonValue define || !Py.IsStr(define)) return null;
        if (items.Values.FirstOrDefault(i => Py.IsStr(i["define"]) && (string)i["define"]! == (string)define!) is not { } rack) return null;
        using var con = Con(account);
        return con.Scalar("SELECT 1 FROM items WHERE account_id = $a AND item_id = ? LIMIT 1", Py.L(rack["id"])) is not null;
    }

    /// <summary>Fill each mounted slot's `trophy_details` from the account's trophy row of that id (a hidden one too: the owner mounted it),
    /// unless the slot came with some; last, every lodge goes through <see cref="Sendable(long, JsonObject, int, long?)"/> (`requested`: the id of a single-lodge reply).</summary>
    List<JsonNode?> WithTrophies(long account, List<JsonNode?> lodges, long? requested = null)
    {
        Dictionary<string, JsonNode?>? trophies = null;
        foreach (var slot in lodges.SelectMany(l => l?["animal_slots"] as JsonArray ?? []).OfType<JsonObject>())
            if (TrophyId(slot["trophy_id"]) is { } id && slot["trophy_details"] is null)
            {
                if (trophies is null)
                {
                    trophies = [];
                    foreach (var row in TrophyRows(account, all: true))
                        trophies.TryAdd(Py.Str(row?["id"]), row);
                }
                slot["trophy_details"] = trophies.GetValueOrDefault(Py.Str(id))?.DeepClone();
            }
        for (var i = 0; i < lodges.Count; i++)
            if (lodges[i] is JsonObject lodge) Sendable(account, lodge, i, requested);
        return lodges;
    }

    /// <summary>`GET /account/lodges`: the account's lodges `{lodges: [{id, name, locked, lodge_type}]}`; `lodge_type` the display name of the lodge's type (null when the facts lack it).</summary>
    public JsonObject AccountLodges(long account) => new()
    {
        ["lodges"] = new JsonArray([.. Restored(account, "lodges", LodgeList).OfType<JsonObject>().Where(l => TryKey(l["id"], out _)).Select(l => (JsonNode?)new JsonObject
        {
            ["id"] = Py.L(l["id"]).ToString(), ["name"] = Py.IsStr(l["name"]) ? (string)l["name"]! : "", ["locked"] = l["locked"] is JsonValue v && v.TryGetValue(out bool locked) && locked,
            ["lodge_type"] = TryKey(l["lodge_type_id"], out var type) ? facts.LodgeOfItem(type)?.Name : null,
        })]),
    };

    /// <summary>`PUT lodges/<id>`: the slots (and name) of the account's lodge. 200; 400 for a body that is not as sent; 404 for a lodge the account has not.</summary>
    public int SaveLodge(long account, long id, byte[] body) => EditLodge(account, id, body, SlotFields);

    /// <summary>`POST lodges/<id>` of the game, on leaving a lodge or opening the editor. The game sends JSON `{name, style_id, animal_slots?, weapon_slots?}` of the lodge as it has it (an array only when it holds
    /// something), and the game web host's rewrite (<see cref="NewBuild.Rewrite"/>) hands it over as a form: each key a field, an array its JSON text. Only the slots are stored, as <see cref="SaveLodge"/> stores them: they carry
    /// the pose and rotation the player set in the lodge, which only the game knows (the editor sends the pose it loaded, and 0 for a trophy it places). `name` and `style_id` are what the game read when it loaded the lodge,
    /// so taking them would undo a rename or a style saved since (#604). A body with no slots changes nothing. The game sends only the items it managed to build (none for a trophy it has no details or model for),
    /// and inside a lodge it can neither remove nor move one: the slots it sends update the stored slots of the same `slot_id` (<see cref="Merge"/>) and the others stay; removing and moving are the editor's `PUT`. Statuses as <see cref="SaveLodge"/>.</summary>
    public int SaveLodgeOfGame(long account, long id, byte[] body)
    {
        var text = Encoding.UTF8.GetString(body).TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
        if (text.StartsWith('{')) return EditLodge(account, id, Encoding.UTF8.GetBytes(text), GameSaveFields, keep: true);  // the rewrite leaves a body without a length as the game sent it, JSON
        var form = Py.ParseQs(text);
        var sent = new JsonObject();
        try
        {
            foreach (var (key, _) in GameSaveFields)
                if (form.TryGetValue(key, out var field))
                    sent[key] = JsonNode.Parse(field[0]);
        }
        catch (JsonException)
        {
            return 400;
        }
        return EditLodge(account, id, Encoding.UTF8.GetBytes(sent.ToJsonString()), GameSaveFields, keep: true);
    }

    /// <summary>`PUT lodges/<id>/settings`: name, `locked` (hides the lodge from other players, in the game) and `style_id`. Statuses as <see cref="SaveLodge"/>.</summary>
    public int SaveLodgeSettings(long account, long id, byte[] body) => EditLodge(account, id, body, SettingFields);

    /// <summary>Set the keys of the body that are in fields on every stored row of the lodge (the list's and the single's); with <paramref name="keep"/> a slot list updates the stored one (<see cref="Merge"/>) instead of replacing it.</summary>
    int EditLodge(long account, long id, byte[] body, (string Key, Func<JsonNode?, JsonNode?> Check)[] fields, bool keep = false)
    {
        var edits = new List<(string Key, JsonNode? Value)>();
        try
        {
            if (JsonNode.Parse(body) is not JsonObject sent) return 400;
            foreach (var (key, check) in fields)
                if (sent.TryGetPropertyValue(key, out var value))
                    edits.Add((key, check(value)));
        }
        catch (Exception e) when (e is JsonException or FormatException)
        {
            return 400;
        }
        using var con = Con(account);
        con.Begin();
        StoreMounted(con, account);  // before the slots are rewritten
        var rows = con.Rows("SELECT n, node FROM lodges WHERE account_id = $a AND source IN (?, ?) AND id = ?", LodgeList, LodgeOne, id.ToString());
        var engine = rows.Select(r => (JsonNode.Parse((string)r[1]) as JsonObject)?["lodge_engine_id"]).FirstOrDefault(Py.IsNum);  // either row names the layout
        foreach (var r in rows)
            if (JsonNode.Parse((string)r[1]) is JsonObject node)
            {
                foreach (var (key, value) in edits)
                {
                    var fresh = value?.DeepClone();
                    if (fresh is JsonArray slots && node[key] is JsonArray stored)
                    {
                        Carry(slots, stored);
                        if (keep && (fresh = Merge(slots, stored)) is JsonArray { Count: > MaxSlots }) return 400;  // the merged list is capped like a saved one; the transaction is dropped, nothing is stored
                    }
                    node[key] = fresh;
                }
                Fit(node, engine);
                con.Exec("UPDATE lodges SET node = ? WHERE account_id = $a AND n = ?", Py.Dumps(node), r[0]);
            }
        NoticeBigLodge(con);
        con.Commit();
        return rows.Count > 0 ? 200 : 404;
    }

    /// <summary>`PUT trophies/<id>` `{hidden}`: show or hide one of the account's trophies (a restored row, an animal of a restored lodge, or a harvest made here) on its
    /// public views. Statuses as <see cref="SaveLodge"/>.</summary>
    public int HideTrophy(long account, long id, byte[] body)
    {
        JsonNode? sent;
        try
        {
            sent = JsonNode.Parse(body);
        }
        catch (JsonException)
        {
            return 400;
        }
        if (sent is not JsonObject o || o["hidden"] is not JsonValue v || !v.TryGetValue<bool>(out var hidden)) return 400;
        using var con = Con(account);
        con.Begin();
        StoreMounted(con, account);
        var found = con.Exec("UPDATE harvests SET hidden = ? WHERE account_id = $a AND kill_id = ?", hidden ? 1 : 0, id);
        foreach (var r in con.Rows("SELECT n, node FROM trophies WHERE account_id = $a AND source IN ('/game/user/trophies', '/v1/Trophy/list') AND id = ?", id.ToString()))
            if (JsonNode.Parse((string)r[1]) is JsonObject row)
            {
                row["hidden"] = hidden;
                con.Exec("UPDATE trophies SET node = ? WHERE account_id = $a AND n = ?", Py.Dumps(row), r[0]);
                found++;
            }
        if (found > 0) Aggregates.Rebuild(con, account);  // a hidden harvest leaves the boards at once, and the next best takes its place
        con.Commit();
        return found > 0 ? 200 : 404;
    }
}
