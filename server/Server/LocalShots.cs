// Local trophy shots (#637): the pictures the game saved on the player's own PC, sent back to put the kill pictures on the profile again. Nothing in a file proves the game made it, so each one
// has to carry what the game's encoder writes and no other program's does (<see cref="ShotJpeg"/>) and name a kill the account already has (its species, its reserve, and a time that fits the kill's
// under some time zone) that has no picture yet. A file that matches no kill is kept for the operator, never shown (`review shots`); a kill that has a picture is never given another.
// docs/server.md#local-trophy-shots.
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Resurgence.Restore;

namespace Resurgence.Server;

/// <summary>The one picture the game saves, recognised by what its encoder always writes and no other program's does: the segments in one order (a JFIF 1.1 header at 72 dpi with no thumbnail, two quantization tables, the frame, four
/// Huffman tables, the scan), the quantization tables of one quality, 8-bit 4:2:0 samples, the tables' ids and layout, well-formed entropy-coded data and nothing after the end marker: no Exif, no comment, no other application segment,
/// no restart interval. Every picture the game wrote that was checked, a trophy shot or a camera photo, a folder of them and thousands of gallery pictures that backups held, has it; the pictures of a camera, a phone, a paint program
/// or a browser, a screenshot tool and a JPEG written again by an image library do not. A file that has it is stored as it is: no byte lies outside the encoder's segments and the scan's data. The scan's data itself is not decoded (the server has no image library), so a program that writes the encoder's exact layout could hide a payload in it; what keeps that from being published is the kill the name has to fit. The pixels are not decoded: the server has no image library.</summary>
public static class ShotJpeg
{
    /// <summary>The window sizes the game's pictures have (the ones found are 640x480 to 1920x1080, 4:3 to 16:9): width 640 to 7680, height 360 to 4320, from 6:5 to 12:5.</summary>
    public const int MinWidth = 640, MinHeight = 360, MaxWidth = 7680, MaxHeight = 4320;
    const string NotGame = "It is not a trophy shot picture of the game.";

    static readonly byte[] Jfif = [0x4A, 0x46, 0x49, 0x46, 0, 1, 1, 1, 0, 72, 0, 72, 0, 0];  // JFIF 1.1, dots per inch, 72 x 72, no thumbnail
    internal static readonly byte[] Luma = [0, 8, 6, 6, 7, 6, 5, 8, 7, 7, 7, 9, 9, 8, 10, 12, 20, 13, 12, 11, 11, 12, 25, 18, 19, 15, 20, 29, 26, 31, 30, 29, 26, 28, 28, 32, 36, 46, 39, 32, 34, 44, 35, 28, 28, 40, 55, 41, 44, 48, 49, 52, 52, 52, 31, 39, 57, 61, 56, 50, 60, 46, 51, 52, 50];
    internal static readonly byte[] Chroma = [1, 9, 9, 9, 12, 11, 12, 24, 13, 13, 24, 50, 33, 28, 33, 50, .. Enumerable.Repeat((byte)50, 49)];
    static readonly byte[] Components = [3, 1, 0x22, 0, 2, 0x11, 1, 3, 0x11, 1];  // three components: Y 2x2 with table 0, Cb and Cr 1x1 with table 1
    static readonly byte[] Scan = [3, 1, 0x00, 2, 0x11, 3, 0x11, 0, 63, 0];  // the three components, DC and AC tables 0, 1 and 1, the whole spectrum
    static readonly byte[] Order = [0xE0, 0xDB, 0xDB, 0xC0, 0xC4, 0xC4, 0xC4, 0xC4, 0xDA];
    static readonly byte[] HuffmanIds = [0x00, 0x10, 0x01, 0x11];  // DC and AC of the luma, DC and AC of the chroma

    /// <summary>Null when `b` is a picture the game wrote; else why not.</summary>
    public static string? Refuse(byte[] b)
    {
        if (b.Length < 4 || b[0] != 0xFF || b[1] != 0xD8) return NotGame;
        var pos = 2;
        for (var n = 0; n < Order.Length; n++)
        {
            if (pos + 4 > b.Length || b[pos] != 0xFF || b[pos + 1] != Order[n]) return NotGame;
            var len = b[pos + 2] << 8 | b[pos + 3];
            if (len < 2 || pos + 2 + len > b.Length) return NotGame;
            var body = b.AsSpan(pos + 4, len - 2);
            if (n switch
            {
                0 => !body.SequenceEqual(Jfif),
                1 => !body.SequenceEqual(Luma),
                2 => !body.SequenceEqual(Chroma),
                3 => body.Length != 15 || body[0] != 8 || !body[5..].SequenceEqual(Components),
                < 8 => body.Length < 17 || body[0] != HuffmanIds[n - 4] || body.Length != 17 + body[1..17].ToArray().Sum(c => c),
                _ => !body.SequenceEqual(Scan),
            }) return NotGame;
            if (n == 3)
            {
                int height = body[1] << 8 | body[2], width = body[3] << 8 | body[4];
                if (width is < MinWidth or > MaxWidth || height is < MinHeight or > MaxHeight || width * 5 < height * 6 || width * 5 > height * 12)
                    return $"The picture is {width} x {height}: a trophy shot has the size of a game window.";
            }
            pos += 2 + len;
        }
        // the entropy-coded data of the scan, then the end marker as the file's last two bytes
        var start = pos;
        while (pos < b.Length)
        {
            if (b[pos] != 0xFF) { pos++; continue; }
            var next = pos + 1 < b.Length ? b[pos + 1] : -1;
            if (next == 0 || next is >= 0xD0 and <= 0xD7) pos += 2;
            else if (next == 0xFF) pos++;
            else break;
        }
        return pos > start && pos + 2 == b.Length && b[pos + 1] == 0xD9 ? null : NotGame;
    }
}

public sealed partial class State
{
    /// <summary>The largest file taken: the game's pictures are a few hundred KB, a 4K one under 2 MB.</summary>
    public const int ShotMaxBytes = 6 << 20;
    /// <summary>The files one account may send in a day, whatever became of them (in memory: <see cref="ShotAllowed"/>), the files it may have waiting for the operator, and the files it may be sending at the same moment.</summary>
    public const int ShotsPerDay = 300, ShotReviewMax = 30, ShotsAtOnce = 2;
    // the time of a file's name (the PC's clock) against the kill's (UTC): the file is named when the player accepts the picture, a few minutes at most after the kill, and the kill's own time can be
    // a little later than the picture's; the zone is any a PC can have (whole hours, and the half and three-quarter hours of a few countries), which is all the time tells apart
    const int ShotBefore = 180, ShotAfter = 600;
    static readonly int[] ShotZones = [.. Enumerable.Range(-12, 27).Select(h => h * 60), -570, -210, 210, 270, 330, 345, 390, 525, 570, 630, 765];
    static readonly TimeSpan ShotCacheFor = TimeSpan.FromSeconds(60);

    /// <summary>What a file's name says: `YYYY-MM-DD HHMM - &lt;reserve&gt; - &lt;species&gt; (&lt;score&gt;).jpg`, the PC's local time to the minute. The score is not kept: it is the game's own figure, not the kill's stored score.</summary>
    public sealed record ShotName(DateTime Local, string Reserve, string Species);

    static readonly Regex ShotFile = new(@"\A([0-9]{4}-[0-9]{2}-[0-9]{2}) ([0-9]{2})([0-9]{2}) - ([^\\/:*?""<>|\p{Cc}]+?) - ([^\\/:*?""<>|\p{Cc}]+) \([^()]*\)\.jpe?g\z",
                                         RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>The name without its format characters (zero width and direction marks, which can make a name read as another) and line or paragraph separators; letters, digits and the rest stay.</summary>
    internal static string CleanShotName(string name) => string.Concat(name.Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) is not (UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)));

    public static ShotName? ParseShotName(string name) =>
        name.Length <= 200 && ShotFile.Match(name) is { Success: true } m
        && DateTime.TryParseExact($"{m.Groups[1].Value} {m.Groups[2].Value}:{m.Groups[3].Value}", "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local)
            ? new(local, m.Groups[4].Value.Trim(), m.Groups[5].Value.Trim()) : null;

    /// <summary>A name as the two sides are compared: its letters and digits, lower case (an apostrophe or a space of the file may differ from the catalogue's).</summary>
    static string ShotKey(string s) => string.Concat(s.Where(char.IsLetterOrDigit)).ToLowerInvariant();

    /// <summary>The species a name can mean: all of it, and without a trailing bracket ("Mule Deer (Typical)" is "Mule Deer" in a file's name).</summary>
    static string[] ShotSpecies(string name) => name.IndexOf('(') is > 0 and var cut && ShotKey(name[..cut]) is { Length: > 0 } plain ? [ShotKey(name), plain] : [ShotKey(name)];

    /// <summary>The seconds from a kill (Unix seconds, UTC) to the picture of a file named `local`, when the two fit under a time zone; null when they fit under none.</summary>
    internal static long? ShotDelay(DateTime local, long killTs)
    {
        var secs = new DateTimeOffset(DateTime.SpecifyKind(local, DateTimeKind.Utc)).ToUnixTimeSeconds() - killTs;
        foreach (var zone in ShotZones)
            if (secs - zone * 60L is var d and >= -ShotBefore and <= ShotAfter) return d;
        return null;
    }

    /// <summary>A kill the account has: made here (`Played`, its `individual` and harvest as <see cref="KillPhoto"/> takes them) or saved in a restored hunt (`Photo` as saved, `Label` its score).</summary>
    sealed record ShotKill(long Id, string Name, string[] Species, string Reserve, long Ts, bool Played, object? Individual, string Harvest, string? Photo, string Label);

    readonly Dictionary<long, (double At, string Sig, List<ShotKill> Kills)> shotKills = [];
    readonly Dictionary<long, object> shotLocks = [];

    object ShotLock(long account)
    {
        lock (shotLocks)
            return shotLocks.TryGetValue(account, out var l) ? l : shotLocks[account] = new();
    }

    string ShotsDir => Path.Combine(Path.GetDirectoryName(photosDir) ?? "", "shots");

    /// <summary>Count one file of the account: false, nothing counted, past <see cref="ShotsPerDay"/> in the last day.</summary>
    public bool ShotAllowed(long account) => Take(account, Cap.Shot, ShotsPerDay, 86400);

    /// <summary>The kills the account has with their times and names, made here (the harvests) and saved in the hunts a restore stored (the kill of a hunt the backup did not save is not here). A kill made here wins over a saved one of the same id.</summary>
    List<ShotKill> ShotKills(Db con, long account)
    {
        // read again when the minute has passed or the account has another number of kills or saved hunts (a game played, a restore)
        var counts = con.Rows("SELECT (SELECT COUNT(*) FROM kills WHERE account_id = $a), (SELECT COUNT(*) FROM extras WHERE account_id = $a AND path LIKE 'Public!_user!_expedition%' ESCAPE '!')")[0];
        var sig = $"{counts[0]}/{counts[1]}";
        lock (shotKills)
        {
            var now = Clock();
            foreach (var old in shotKills.Where(e => now - e.Value.At >= ShotCacheFor.TotalSeconds).Select(e => e.Key).ToList()) shotKills.Remove(old);
            if (shotKills.TryGetValue(account, out var cached) && cached.Sig == sig) return cached.Kills;
        }
        var kills = new List<ShotKill>();
        var reserves = con.Rows("SELECT id, reserve FROM expeditions WHERE account_id = $a AND reserve IS NOT NULL").ToDictionary(r => (long)r[0], r => Convert.ToInt64(r[1]));
        foreach (var r in con.Rows("SELECT k.kill_id, k.individual, k.harvest, h.body FROM kills k JOIN harvests h ON h.account_id = $a AND h.kill_id = k.kill_id WHERE k.account_id = $a"))
        {
            var (e3, page) = (Parse(r[2]), Parse(r[3]));
            if (!Py.IsStr(page["timestamp"]) || !DateTime.TryParseExact((string)page["timestamp"]!, "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                                                                         DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var at)) continue;
            var name = BoardName(Py.IsNum(e3["extended_species"]) ? e3["extended_species"] : page["species"]);
            var reserve = page["reserve_id"];
            if (reserve is null && Py.IsNum(page["expedition_id"]) && reserves.TryGetValue(Py.L(page["expedition_id"]), out var rid)) reserve = JsonValue.Create(rid);
            kills.Add(new((long)r[0], name, ShotSpecies(name), ShotKey(ReserveName(reserve)), new DateTimeOffset(at).ToUnixTimeSeconds(), true, Py.FromSql(r[1]), (string)r[2], null, Py.Str(page["score"])));
        }
        var seen = kills.Select(k => k.Id).ToHashSet();
        foreach (var body in con.Rows("SELECT body FROM extras WHERE account_id = $a AND path LIKE 'Public!_user!_expedition%' ESCAPE '!'"))
        {
            if (JsonNode.Parse((string)body[0]) is not JsonObject reply || reply["kills"] is not JsonArray saved) continue;
            foreach (var k in saved.OfType<JsonObject>())
            {
                var info = k["kill"] as JsonObject;
                var (id, ts) = (Integer(k["id"]), Integer(info?["confirmTs"]));
                if (id <= 0 || ts <= 0 || !Py.IsStr(k["speciesName"]) || !seen.Add(id)) continue;
                var hunt = (k["expedition"] as JsonArray)?.FirstOrDefault() as JsonObject ?? reply["expedition"] as JsonObject;
                var name = (string)k["speciesName"]!;
                kills.Add(new(id, name, ShotSpecies(name), ShotKey(ReserveName(hunt?["reserve"])), ts > 100_000_000_000 ? ts / 1000 : ts, false, null, "",
                              Py.IsStr(info?["photo"]) ? (string)info!["photo"]! : null, Py.IsNum(info?["score"]) ? Py.Str(info!["score"]) : ""));
            }
        }
        lock (shotKills)
            shotKills[account] = (Clock(), sig, kills);
        return kills;
    }

    /// <summary>Whether the kill shows a picture now: a trophy shot of this account (made here, or restored with the kill's id), or a kill photo the backup brought. Read at each decision, never cached.</summary>
    bool HasShotPicture(Db con, long account, ShotKill k)
    {
        if (k.Played) return KillPhoto(con, account, k.Individual, k.Harvest, k.Id) is not null;
        return con.Scalar($"SELECT 1 FROM photos WHERE account_id = $a AND file IS NOT NULL AND photo_type = {TrophyShot} AND CAST(json_extract(saved, '$.kill_id') AS TEXT) = ?", k.Id.ToString(CultureInfo.InvariantCulture)) is not null
               || (k.Photo is not null && Importer.MediaPath("kills", k.Photo) is { } path && File.Exists(Path.Combine(AccountPhotos(account), Importer.CleanName(path))));
    }

    /// <summary>The photo a record `attached` names, when it is still that picture: the row exists and its file is the very bytes the record holds (the SHA-256). A photo id is reused once the newest photo is deleted, so the id alone
    /// proves nothing; the bytes do. Null for a photo that is gone, replaced by a restore, or another picture under the same id.</summary>
    long? ShotPhoto(Db con, long account, object? photo, string sha)
    {
        if (photo is not long id || con.Scalar("SELECT file FROM photos WHERE account_id = $a AND id = ?", id) is not string file) return null;
        var path = Path.Combine(AccountPhotos(account), file);
        return File.Exists(path) && Restorer.Sha256(path) == sha ? id : null;
    }

    /// <summary>The kill a file named `shot` is the picture of: the nearest of the account's kills (same animal, same reserve, a fitting time) that has no picture; Kill is null with the reason in Why: it fits none, it fits two equally, or the kill it fits has a picture
    /// (`HasPicture`).</summary>
    (ShotKill? Kill, bool HasPicture, string Why) FitShot(Db con, long account, ShotName shot)
    {
        var wanted = ShotSpecies(shot.Species);
        var fits = ShotKills(con, account).Select(k => (Kill: k, Delay: ShotDelay(shot.Local, k.Ts)))
            .Where(c => c.Delay is not null && c.Kill.Reserve == ShotKey(shot.Reserve) && c.Kill.Species.Intersect(wanted).Any()).ToList();
        var free = fits.Where(c => !HasShotPicture(con, account, c.Kill)).OrderBy(c => Math.Abs(c.Delay!.Value)).ToList();
        if (fits.Count > 0 && free.Count == 0) return (null, true, "");
        if (free.Count > 0 && (free.Count == 1 || Math.Abs(free[0].Delay!.Value) != Math.Abs(free[1].Delay!.Value))) return (free[0].Kill, false, "");
        return (null, false, free.Count > 0 ? "It fits two of your kills equally." : "It fits none of your kills.");
    }

    /// <summary>The room for one more file today, without counting it: the route asks before it reads the body.</summary>
    public bool ShotRoom(long account) => Room(account, Cap.Shot, ShotsPerDay, 86400);

    readonly Dictionary<long, int> shotsInFlight = [];

    /// <summary>One more file of the account is being received: false at <see cref="ShotsAtOnce"/>. <see cref="LeaveShot"/> ends it.</summary>
    public bool EnterShot(long account)
    {
        lock (shotsInFlight)
        {
            var n = shotsInFlight.GetValueOrDefault(account);
            if (n >= ShotsAtOnce) return false;
            shotsInFlight[account] = n + 1;
            return true;
        }
    }

    public void LeaveShot(long account)
    {
        lock (shotsInFlight)
            if (shotsInFlight.GetValueOrDefault(account) is var n and > 1) shotsInFlight[account] = n - 1;
            else shotsInFlight.Remove(account);
    }

    /// <summary>One file of the player's folder: its name and its bytes. The answer is the outcome of that file, kind `attached` (it is the picture of one of the player's kills now), `has_picture` (the kill it names has one: nothing is stored),
    /// `review` (it names no kill of the account, or two the same: kept for the operator, never shown), `already` (the same picture was sent before), `invalid` (not a name or a picture the game makes), `too_large`,
    /// `full` (too many files wait for the operator) or `limit` (too many files today).</summary>
    public UploadOutcome AddLocalShot(long account, string name, byte[] data)
    {
        if (!ShotAllowed(account)) return new(429, "limit", $"At most {ShotsPerDay} files a day. Send the rest tomorrow.");
        if (data.Length > ShotMaxBytes) return new(413, "too_large", $"A trophy shot is at most {ShotMaxBytes >> 20} MB.");
        name = CleanShotName(name);  // the name is shown to the operator: no character that hides or reorders text
        if (ParseShotName(name) is not { } shot) return new(400, "invalid", "The file name is not a trophy shot's: `date time - reserve - animal (score).jpg`.");
        if (ShotJpeg.Refuse(data) is { } why) return new(400, "invalid", why);
        var sha = Convert.ToHexStringLower(SHA256.HashData(data));  // its segments are the game's encoder's: it is stored as it is
        lock (ShotLock(account))
        {
            using var con = Con(account);
            try
            {
                // the same picture twice is one; a picture whose photo is gone (deleted, or replaced by a restore) is sent again like a new one, but not one the operator removed
                var known = con.Rows("SELECT state, photo_id FROM local_shots WHERE account_id = ? AND sha256 = ?", account, sha).FirstOrDefault(r => (string)r[0] != "attached" || ShotPhoto(con, account, r[1], sha) is not null);
                if (known is not null)
                    return (string)known[0] == "removed" ? new(400, "invalid", "The operator removed this picture.") : new(200, "already", "This picture was sent already.");
                con.Exec("DELETE FROM local_shots WHERE account_id = ? AND sha256 = ? AND state = 'attached'", account, sha);
                var (kill, hasPicture, reason) = FitShot(con, account, shot);
                if (hasPicture) return new(200, "has_picture", "The kill this picture shows has a picture already.");
                if (kill is null) return Keep(con, account, data, sha, name, reason);
                return Attach(con, account, kill, data, sha, name, null) ? new(200, "attached", $"It is the picture of your {kill.Name} kill.")
                                                                         : new(200, "has_picture", "The kill this picture shows has a picture already.");
            }
            catch (Microsoft.Data.Sqlite.SqliteException e) when (e.SqliteErrorCode == 19)  // a constraint: the account was deleted while its file was being stored
            {
                return new(404, "invalid", "The account is gone.");
            }
        }
    }

    /// <summary>After a restore or a claim (the account has kills now it had not): each file kept for the operator is matched again, and the one that fits a kill with no picture becomes its picture. A file that fits none stays kept.</summary>
    public void RematchShots(long account)
    {
        lock (ShotLock(account))
        {
            lock (shotKills) shotKills.Remove(account);
            using var con = Con(account);
            foreach (var r in con.Rows("SELECT id, sha256, name FROM local_shots WHERE account_id = ? AND state = 'review' ORDER BY id", account))
                try
                {
                    var (id, sha, name) = ((long)r[0], (string)r[1], (string)r[2]);
                    var path = Path.Combine(ShotsDir, sha + ".jpg");
                    if (!File.Exists(path) || ParseShotName(name) is not { } shot || FitShot(con, account, shot).Kill is not { } kill) continue;
                    if (Attach(con, account, kill, File.ReadAllBytes(path), sha, name, id)) DropShotFile(sha);
                }
                catch (Exception e)
                {
                    // it runs after the restore has committed: a file that cannot be read or stored must not make the restore fail; it stays kept, and the next restore tries it again
                    Console.Error.WriteLine($"local shots of account {account}: file {r[0]} stays kept: {e.Message}");
                }
        }
    }

    /// <summary>Make `clean` the trophy shot of the kill, in one transaction that sees the kill has none yet; the row `at` (a kept file) becomes the record of it, else a new row is written. False: the kill has one.
    /// A file written for a transaction that does not commit is deleted again.</summary>
    bool Attach(Db con, long account, ShotKill kill, byte[] clean, string sha, string name, long? at)
    {
        con.Begin();
        string? written = null;
        try
        {
            if (HasShotPicture(con, account, kill))
            {
                con.Rollback();
                return false;
            }
            var saved = kill.Played ? null : Py.Dumps(new JsonObject { ["label"] = kill.Label, ["animal"] = kill.Name, ["kill_id"] = kill.Id.ToString(CultureInfo.InvariantCulture) });
            var photo = con.Insert("INSERT INTO photos (account_id, photo_type, kill_id, saved) VALUES ($a, ?, ?, ?)", TrophyShot, kill.Played ? (long?)kill.Id : null, saved);
            var file = PhotoName(account, photo, TrophyShot.ToString(CultureInfo.InvariantCulture));
            con.Exec("UPDATE photos SET file = ? WHERE account_id = $a AND id = ?", file, photo);
            Directory.CreateDirectory(AccountPhotos(account));
            written = Path.Combine(AccountPhotos(account), file);
            File.WriteAllBytes(written, clean);
            if (at is { } row) con.Exec("UPDATE local_shots SET state = 'attached', photo_id = ? WHERE id = ?", photo, row);
            else con.Exec("INSERT INTO local_shots (account_id, ts, sha256, name, state, photo_id, size) VALUES (?, ?, ?, ?, 'attached', ?, ?)", account, (long)Clock(), sha, name, photo, clean.Length);
            con.Commit();
            return true;
        }
        catch
        {
            if (written is not null) File.Delete(written);
            throw;  // the connection's dispose rolls the transaction back
        }
    }

    /// <summary>Keep a file that names no kill for the operator: `shots/&lt;sha&gt;.jpg` and a `review` row. The same picture of two accounts is one file.</summary>
    UploadOutcome Keep(Db con, long account, byte[] clean, string sha, string name, string why)
    {
        if ((long)con.Scalar("SELECT COUNT(*) FROM local_shots WHERE account_id = ? AND state = 'review'", account)! >= ShotReviewMax)
            return new(429, "full", $"{ShotReviewMax} of your files wait for the operator already. They are not published until he has looked at them.");
        // the record first: an account that is gone fails here, and no file is left behind; a file that cannot be written takes its record with it
        var row = con.Insert("INSERT INTO local_shots (account_id, ts, sha256, name, state, size) VALUES (?, ?, ?, ?, 'review', ?)", account, (long)Clock(), sha, name, clean.Length);
        try
        {
            Directory.CreateDirectory(ShotsDir);
            File.WriteAllBytes(Path.Combine(ShotsDir, sha + ".jpg"), clean);
        }
        catch
        {
            con.Exec("DELETE FROM local_shots WHERE id = ?", row);
            throw;
        }
        return new(200, "review", $"{why} It is kept for the operator and is not published.");
    }

    /// <summary>A file kept for the operator, or a picture the operator can remove (`State`: review, attached or removed).</summary>
    public sealed record ShotRow(long Id, long Account, string? Handle, long Ts, string Name, string State, long Size);

    /// <summary>The files waiting for review of every account, oldest first; with `account` all its rows, whatever their state.</summary>
    public List<ShotRow> ListShots(long? account)
    {
        using var con = Store.Open();
        object?[] args = account is { } a ? [a] : [];
        return [.. con.Rows($"SELECT s.id, s.account_id, a.handle, s.ts, s.name, s.state, s.size FROM local_shots s JOIN accounts a ON a.id = s.account_id WHERE {(account is null ? "s.state = 'review'" : "s.account_id = ?1")} ORDER BY s.id",
                            args).Select(r => new ShotRow((long)r[0], (long)r[1], (string)r[2], (long)r[3], (string)r[4], (string)r[5], (long)r[6]))];
    }

    /// <summary>The operator gives a kept file to a kill of its account, whatever its name says (a kill the account has that shows no picture). Null: done; else the reason it is not.</summary>
    public string? AttachShot(long id, long killId)
    {
        using var row = Store.Open();
        if (row.Rows("SELECT account_id, sha256, name FROM local_shots WHERE id = ? AND state = 'review'", id).FirstOrDefault() is not { } r) return $"no file waits for review as {id}";
        var account = (long)r[0];
        var path = Path.Combine(ShotsDir, (string)r[1] + ".jpg");
        if (!File.Exists(path)) return "the kept file is gone";
        lock (ShotLock(account))
        {
            using var con = Con(account);
            lock (shotKills) shotKills.Remove(account);
            if (ShotKills(con, account).FirstOrDefault(k => k.Id == killId) is not { } kill) return $"account {account} has no kill {killId}";
            if (!Attach(con, account, kill, File.ReadAllBytes(path), (string)r[1], (string)r[2], id)) return $"kill {killId} has a picture already";
        }
        DropShotFile((string)r[1]);
        return null;
    }

    /// <summary>The operator removes a file: a kept one is deleted, a published one is deleted from the gallery too; the row stays as `removed`, so the same picture is not sent again. False: no such row, or removed already.</summary>
    public bool RemoveShot(long id)
    {
        using var row = Store.Open();
        if (row.Rows("SELECT account_id, sha256, state, photo_id FROM local_shots WHERE id = ? AND state <> 'removed'", id).FirstOrDefault() is not { } r) return false;
        var (account, sha, state) = ((long)r[0], (string)r[1], (string)r[2]);
        if (state == "attached")
        {
            using var mine = Con(account);
            if (ShotPhoto(mine, account, r[3], sha) is { } photo) DeletePhoto(account, photo);  // the picture the record holds, never another one that took the id after it
        }
        row.Exec("UPDATE local_shots SET state = 'removed', photo_id = NULL WHERE id = ?", id);
        DropShotFile(sha);
        return true;
    }

    /// <summary>The kept file of a picture no review row names any more is deleted.</summary>
    void DropShotFile(string sha)
    {
        using var con = Store.Open();
        if (con.Scalar("SELECT 1 FROM local_shots WHERE sha256 = ? AND state = 'review'", sha) is null)
            DeleteKept(sha);
    }

    /// <summary>Delete the kept file of a picture; none, or no `shots/` folder yet, is nothing to delete.</summary>
    void DeleteKept(string sha)
    {
        var path = Path.Combine(ShotsDir, sha + ".jpg");
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>A kept file of the operator's for `review shots <id> <file>`: its path; null for none.</summary>
    public string? ShotPath(long id)
    {
        using var con = Store.Open();
        return con.Scalar("SELECT sha256 FROM local_shots WHERE id = ? AND state = 'review'", id) is string sha && Path.Combine(ShotsDir, sha + ".jpg") is var path && File.Exists(path) ? path : null;
    }

    /// <summary>With the account (<see cref="Uploads.Delete"/>, before its rows go): the kept files only it had are deleted.</summary>
    internal void DropShotFiles(long account)
    {
        using var con = Store.Open();
        var mine = con.Rows("SELECT sha256 FROM local_shots WHERE account_id = ? AND state = 'review'", account).Select(r => (string)r[0]).ToList();
        foreach (var sha in mine)
            if (con.Scalar("SELECT 1 FROM local_shots WHERE sha256 = ? AND state = 'review' AND account_id <> ?", sha, account) is null)
                DeleteKept(sha);
    }
}
