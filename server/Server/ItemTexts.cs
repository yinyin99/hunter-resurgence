// Item names, variants and descriptions in the player's language (docs/server.md, "Item texts"): display only, the rules and the purchases always read the English ones.
// The folder is laid out like the missions' (MissionTexts): per language the original's texts, then ours, else English; the keys are `i<item id>.name|variant|desc` and `b<bundle id>.name|desc`.
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace Resurgence.Server;

public sealed class ItemTexts(MissionTexts texts)
{
    /// <summary>No texts at all: every item stays English.</summary>
    public static ItemTexts None => new(MissionTexts.None);

    readonly ConditionalWeakTable<byte[], ConcurrentDictionary<string, byte[]>> localized = [];

    /// <summary>The texts of the folder `item_texts_dir` (game text: not in the repository); a missing folder or file means English for it, as for <see cref="MissionTexts.Load"/>.</summary>
    public static ItemTexts Load(string dir, TextWriter? log = null) => new(MissionTexts.Load(dir, log, "item"));

    // the fields of an item and of a bundle that have a text, with the end of their keys
    static readonly (string Field, string Key)[] ItemFields = [("name", "name"), ("variationname", "variant"), ("description", "desc")], BundleFields = [("name", "name"), ("description", "desc")];

    string? Of(string? lang, string key, JsonNode? english) =>
        english is JsonValue v && v.TryGetValue<string>(out var text) ? texts.Text(lang, key, text) : null;

    /// <summary>The item's `name` in the language, as a new node (the English one, or null, when there is no text).</summary>
    public JsonNode? Name(string? lang, JsonObject item) => Node(lang, item, "i", "name", item["name"]);

    /// <summary>The item's `variationname` in the language.</summary>
    public JsonNode? Variant(string? lang, JsonObject item) => Node(lang, item, "i", "variant", item["variationname"]);

    /// <summary>The item's `description` in the language.</summary>
    public JsonNode? Description(string? lang, JsonObject item) => Node(lang, item, "i", "desc", item["description"]);

    /// <summary>The bundle's `name` in the language.</summary>
    public JsonNode? BundleName(string? lang, JsonObject bundle) => Node(lang, bundle, "b", "name", bundle["name"]);

    /// <summary>The bundle's `description` in the language.</summary>
    public JsonNode? BundleDescription(string? lang, JsonObject bundle) => Node(lang, bundle, "b", "desc", bundle["description"]);

    JsonNode? Node(string? lang, JsonObject owner, string kind, string suffix, JsonNode? english) =>
        Py.IsNum(owner["id"]) && Of(lang, $"{kind}{Py.L(owner["id"])}.{suffix}", english) is { } text && text != (string?)english ? JsonValue.Create(text) : english?.DeepClone();

    /// <summary>The catalogue's items and bundles (their names, variants and descriptions) in the language, in place. The ids and everything else stay as they are.</summary>
    public bool Apply(JsonObject catalogue, string? lang)
    {
        var changed = false;
        void Set(JsonObject o, string kind, (string Field, string Key)[] fields)
        {
            if (!Py.IsNum(o["id"])) return;
            foreach (var (field, key) in fields)
                if (Of(lang, $"{kind}{Py.L(o["id"])}.{key}", o[field]) is { } text && text != (string?)o[field])
                    (o[field], changed) = (text, true);
        }
        foreach (var i in (catalogue["items"] as JsonArray ?? []).OfType<JsonObject>())
            Set(i, "i", ItemFields);
        foreach (var b in (catalogue["bundles"] as JsonArray ?? []).OfType<JsonObject>())
            Set(b, "b", BundleFields);
        return changed;
    }

    /// <summary>A recorded catalogue reply in the language (kept for the next request of that language); the reply itself when no text of it differs: English, or a language without texts.</summary>
    public byte[] Localize(byte[] reply, string? lang) =>
        localized.GetOrCreateValue(reply).GetOrAdd(MissionTexts.Code(lang) ?? "", code =>
        {
            try
            {
                return JsonNode.Parse(reply) is JsonObject catalogue && Apply(catalogue, code) ? Py.DumpBytes(catalogue) : reply;
            }
            catch (System.Text.Json.JsonException)
            {
                return reply;  // not a plain JSON reply (a callback around it): left as it is
            }
        });
}
