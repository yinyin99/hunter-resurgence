namespace Resurgence.Services.Mocks;

/// <summary>Hunter01 is the signed-in player (empty bars, gallery and trophies); any other handle is a top player with full bars. Mock "profile:photos" gives the signed-in player a gallery.
/// The kills of the own hunts 1 to 4 back show the taxidermy states (the older ones are too late); it is paid from <paramref name="wallet"/> (the circuit's, so the status bar follows).
/// Mock "taxidermy:late", "taxidermy:already" and "taxidermy:fail" make every purchase refused that way.</summary>
public sealed class MockProfileService(string? mock = null, IFriendsService? friends = null, MockWalletState? wallet = null) : IProfileService
{
    const string Own = "Hunter01";

    // friend and request state come from the shared friends mock, so the dropdown, this page and the friends tab agree
    public async Task<Profile?> ProfileAsync(string handle) =>
        handle == Own ? new(handle, 50, 200000, "Hunter", true, true, false)
        : friends is null ? new(handle, 115000, 1, "Hunter", false, false, handle.Length % 2 == 0, Ribbon: "elk")
        : new(handle, 115000, 1, "Hunter", false, false, (await friends.FriendsAsync()).Any(f => f.Handle == handle), (await friends.PendingAsync()).Contains(handle), Ribbon: "elk");

    static readonly string[] WeaponTypes = ["Lever Action Rifles", "Bolt Action Rifles", "Semi-Automatic Rifles", "Air Rifles", "Handguns", "Shotguns", "Bows", "Crossbows", "Muzzleloaders", "Revolvers"];
    static readonly string[] Collectables = ["Common Mushrooms", "Rare Mushrooms", "Treasures", "Feathers", "Fossils", "Pumpkins"];

    public Task<IReadOnlyList<RankBar>> RanksAsync(string handle, string kind)
    {
        var own = handle == Own;
        RankBar Bar(string name, int level, int total) => own ? new(name, kind == "collectables" && name == "Common Mushrooms" ? 1 : 0, 0, total) : new(name, level, total, total);
        IReadOnlyList<RankBar> bars = kind switch
        {
            "animals" => Names.Species.Select((s, i) => Bar(s.Name, 3 + i % 6, 100)).ToList(),
            "weapons" => Enumerable.Range(0, 40).Select(i => Bar($"{WeaponTypes[i % WeaponTypes.Length]} {(char)('A' + i / WeaponTypes.Length)}", 2 + i % 5, 100)).ToList(),
            "collectables" => Collectables.Select((c, i) => Bar(c, 1 + i % 3, 100)).ToList(),
            _ => [Bar("Hunter Score", 0, 115000), Bar("Animals", 0, 54), Bar("Weapons", 0, 40), Bar("Collectables", 0, 6)],
        };
        return Task.FromResult(bars);
    }

    public Task<AchievementSummary> AchievementSummaryAsync(string handle) => Task.FromResult(new AchievementSummary(
        [new("Animals", 0, 4, 54), new("Weapons", 0, 1, 100), new("Exploration", 0, 4, 16)], 29,
        [new("1 Moose", "1 Moose harvested in the reserve.", new(2026, 10, 20)), new("1 Water Buffalo", "1 Water Buffalo harvested in the reserve.", new(2026, 10, 20)),
         new("1 Rifle A (Standard)", "1 Rifle A (Standard) harvests in the reserve.", new(2026, 10, 20)), new("1 Sitka Deer", "1 Sitka Deer harvested in the reserve.", new(2026, 10, 19)),
         new("1 Wild Boar", "1 Wild Boar harvested in the reserve.", new(2026, 10, 19)), new("1 Red Fox", "1 Red Fox harvested in the reserve.", new(2026, 10, 18))]));

    // the texts are the catalogue's format strings, "%d" for a step's threshold
    static Milestone M(string title, int value, string stepTitle, string stepText, params int[] steps) => new(title, steps.Count(s => value >= s), steps, value, null, stepTitle, stepText);

    public Task<IReadOnlyList<Milestone>> MilestonesAsync(string handle, string kind)
    {
        int[] six = [1, 25, 100, 250, 500, 1000];
        IReadOnlyList<Milestone> rows = kind switch
        {
            "animals" => [M("Total", 0, "%d animals", "%d animals harvested in the reserve.", 50, 250, 500, 1000, 2000, 4000, 8000, 16000, 32000), .. Names.Species.Select(s => M(s.Name, 0, $"%d {s.Name}", $"%d {s.Name} harvested in the reserve.", six))],
            "weapons" => [M("Total", 0, "%d harvests", "%d harvests in the reserve.", 50, 250, 500, 1000, 2000, 4000, 8000, 16000, 32000), .. Enumerable.Range(0, 40).Select(i => WeaponTypes[i % WeaponTypes.Length] + " " + (char)('A' + i / WeaponTypes.Length)).Select(w => M(w, 0, $"%d {w}", $"%d {w} harvests in the reserve.", six))],
            "exploration" => [M("Distance", 80, "%d km", "%d km travelled in total.", 10, 42, 233, 522, 1185, 1987, 5851, 40076), M("Duration", 30, "%d hours", "%d total hours spent hunting.", 1, 24, 48, 72, 168, 336, 720, 8760)],
            _ => [M("Easy missions", 0, "%d easy missions", "%d easy missions completed.", 1, 25, 50, 100, 250), M("Medium missions", 0, "%d medium missions", "%d medium missions completed.", 1, 10, 25, 50, 100), M("Hard missions", 0, "%d hard missions", "%d hard missions completed.", 1, 5, 10, 25, 50)],
        };
        return Task.FromResult(rows);
    }

    public Task<IReadOnlyList<Challenge>> ChallengesAsync(string handle) => Task.FromResult<IReadOnlyList<Challenge>>(
    [
        new("Quick Draw", "Kill three animals within 5 minutes"), new("Truffle Hunter", "Find five mushrooms in one hunt"), new("Rainy Day", "Kill three ducks with the same shot"),
        new("Far and Away", "Harvest a rabbit shot from over 250m"), new("Fast Food", "Harvest 10 elk within 5 minutes"), new("Triple Score", "Kill three land animals with the same shot"),
        new("Pincushion", "Hit the same animal five or more times with arrows"), new("Early Bird", "Harvest an animal within a minute of starting"),
    ]);

    public Task<IReadOnlyList<Skill>> SkillsAsync(string handle, string kind) => Task.FromResult<IReadOnlyList<Skill>>(kind == "weapons"
        ? Enumerable.Range(0, 30).Select(i => new Skill($"Weapon {(char)('A' + i % 26)}{i / 26 + 1} (Standard)", WeaponTypes[i / 3], [new("Shooting", 1, 0)],
            Finishes: i == 0 ? ["Winter", "Engraved", "Weapon Falcon (Camo)", "Weapon Ember (Oriental)", "Black Walnut", "Gilded", "Midnight", "Dune Camo", "Hunter Orange", "Glacier"] : i % 3 == 0 ? ["Winter", "Engraved", "Weapon Falcon (Camo)", "Weapon Ember (Oriental)", "Black Walnut"] : i % 3 == 1 ? ["Winter"] : null)).ToList()
        : Names.Species.Select(s => new Skill(s.Name, null, [new("Spotting", 1, 0), new("Tracking", 1, 0)])).ToList());

    static Page<T> Slice<T>(IReadOnlyList<T> all, int page, int size)
    {
        var pages = Math.Max(1, (all.Count + size - 1) / size);
        var n = Math.Clamp(page, 1, pages);
        return new(all.Skip((n - 1) * size).Take(size).ToList(), n, pages);
    }

    // the own gallery starts empty (as captured), with the hook "profile:photos" it has 30 pictures; deleting changes the list. The second is a trophy shot of another member's kill (#1041): his, linked to his kill
    readonly List<Photo> own = mock == "profile:photos" ? [.. Photos()] : [];

    static IEnumerable<Photo> Photos() => Enumerable.Range(0, 30).Select(i => new Photo(5000000 + i, i switch { 1 => "Mule Deer (Typical)", 2 => "Mule Deer (Non-Typical)", _ => Names.Species[i * 3 % Names.Species.Length].Name }, 10.5 + i * 1.25, $"https://example.test/gallery/{5000000 + i}.jpg",
        Kill: i == 1 ? 1107254527 : null, Hunter: i == 1 ? "Hunter02" : null));

    public Task<Page<Photo>> GalleryAsync(string handle, int page) => Task.FromResult(Slice<Photo>(handle == Own ? own : [.. Photos()], page, 24));

    public Task<Result> DeleteGalleryImageAsync(long id) => Task.FromResult(own.RemoveAll(p => p.Id == id) > 0 ? Result.Success : Result.Fail("Mis.Failed"));

    // a small real zip of the pictures' names, so the browser has a file to save
    public Task<byte[]> GalleryZipAsync(string handle)
    {
        using var ms = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, true))
        using (var w = new StreamWriter(zip.CreateEntry("gallery.txt").Open()))
            foreach (var p in handle == Own ? own : Photos()) w.WriteLine($"{p.Id} {p.Animal} {p.Score}");
        return Task.FromResult(ms.ToArray());
    }

    public Task<Page<Trophy>> TrophiesAsync(string handle, int page) => Task.FromResult(Slice<Trophy>(
        handle == Own ? [] : Enumerable.Range(0, 26).Select(i => i % 3 == 0 ? new Trophy($"Competition Trophy {i}", new(2026, 9, 1 + i), 100 + i, $"Competition {i}") : new Trophy($"Trophy {i}", new(2026, 9, 1 + i), null, null)).ToList(), page, 24));

    public Task<IReadOnlyList<Dog>> DogsAsync(string handle) => Task.FromResult<IReadOnlyList<Dog>>(handle == Own ? []
        : [new(622, "Rex", "Hound", "Brown", 3, 64, [new("LOYALTY_STAMINA", "Loyalty Stamina", "loyalty", 2), new("TRACK_BLOOD", "Track Blood", "scent", 2), new("TRACK_SPEED", "Track Speed", "scent", 1)], 2),
           new(501, "", "Retriever", "Golden", 1, 10, [new("LOYALTY_STAMINA", "Loyalty Stamina", "loyalty", 1), new("RETRIEVE_RABBIT", "Retrieve Rabbit", "retrieving", 1)], 0),
           new(842, "Pip", "Pointer", "Orange", 1, 0, [], 0)]);

    public async Task<Page<ProfileFriend>> FriendsAsync(string handle, int page) => Slice<ProfileFriend>(handle == Own
        ? (friends is null ? ["Ranger_Test", "Moss_Walker", "Hunter02"] : (await friends.FriendsAsync()).Select(f => f.Handle)).Select(h => new ProfileFriend(h, h switch { "Ranger_Test" => 100, "Moss_Walker" => 115000, "Hunter02" => 7000, _ => h.Length * 311 })).ToList()
        : Enumerable.Range(1, 45).Select(i => new ProfileFriend($"Friend_{i:00}", i * 311 % 9000)).ToList(), page, 20);

    static SheetRow R(string label, string key, double? a, double? b) => new(label, a, b, a is { } x && b is { } y ? Math.Round(Math.Abs(x - y), 4) : null, key);

    public Task<ScoreSheet?> SheetAsync(string handle, string kind, long id)
    {
        var when = new DateTime(2026, 10, 2, 13, 42, 0);
        if (kind == "antler")
            return Task.FromResult<ScoreSheet?>(new("antler", "Axis Deer", [],
                [new("1. Length of Main Beam", 40.0, 40.0, 80.0, "score_length_of_main_beam", "1."), new("2.1 Length of Typical Tines T-1", 12.0, 12.0, 24.0, "tine:1", "2.1"), new("2.2 Length of Typical Tines T-2", 10.0, 10.0, 20.0, "tine:2", "2.2"),
                 new("2.3 Length of Typical Tines T-3", 1.0, 1.0, 2.0, "tine:3", "2.3"), new("3. Circumference of Burr", 6.0, 6.0, 12.0, "burr", "3."), new("4. Circumference of Main Beam", 6.0, 6.0, 12.0, "beam_circumference", "4."),
                 new("5. Inside Span of Main Beams", null, null, 45.0, "inside_span", "5.")], [], [], "", false, "", 0, "", "", "", "", 0, "Common (M)", 0, 100, "Place B (2000, 3000)", 0, when.AddYears(-1), 100000050, 97.5, null, Gender: "male", Texture: "common"));
        var typical = new ScoreSheet("score", "Mule Deer (Typical)", [new("A. No. Points on Right Antler", 5, "score_deer_a"), new("No. Points on Left Antler", 5, "score_deer_no_points_on_left_antler"), new("B. Tip to Tip Spread", 20.0, "score_deer_b"),
             new("C. Greatest Spread", 24.0, "score_deer_c"), new("D. Inside Spread of Main Beams", 22.0, "score_deer_d")],
            [new("E. Total of Lengths of Abnormal Points", null, null, 0.0, "score_deer_e"), R("F. Length of Main Beam", "score_deer_f", 22.0, 24.0), R("G-1. Length of First Point, if Present", "score_deer_g1", 4.0, 4.0), R("G-2. Length of Second Point", "score_deer_g2", 18.0, 17.0), R("G-3. Length of Third Point, if Present", "score_deer_g3", 13.0, 13.0),
             R("G-4. Length of Fourth Point, if Present", "score_deer_g4", 14.0, 14.0), R("H-1. Circumference at Smallest Place Between Burr and First Point", "score_deer_h1", 4.5, 4.5),
             R("H-2. Circumference at Smallest Place Between First and Second Points", "score_deer_h2", 4.0, 4.5), R("H-3. Circumference at Smallest Place Between Main Beam and Third Point", "score_deer_h3", 4.5, 4.0),
             R("H-4. Circumference at Smallest Place Between Second and Fourth Points", "score_deer_h4", 4.0, 4.0), new("Total", 88.0, 89.0, 4.0, "score_total")],
            [(0, 0), (0, 0), (0, 0), (0, 0), (0, 0), (0, 0)],
            [new("Column 1", 22.0, "score_column:1"), new("Column 2", 88.0, "score_column:2"), new("Column 3", 89.0, "score_column:3"), new("Subtotal", 199.0, "score_subtotal"), new("Subtract Column 4", 4.0, "score_deer_subtract_column_4"), new("Total", 195.0, "score_total")],
            "Rifle A", true, "Ammo Type 1", 60.0, "Idle", "Body (Right Lung, Shoulder Blade)", "Prone", "None", 130.0, "Common (M)", 6.0, 100, "Place A (1000, 2000)", 3, when, 100000060, 195.0, 90.0, Gender: "male", Reserve: 2, Hits: [new(1, 30, 70, 43, 58), new(2, 30, 70, 44, 57), new(3, 34, 67, 45, 56)], Photo: TrophyShot,
            ShotRows: [new(1, "Rifle B", "", "Ammo Type 2", 58.25, "Walking", "Body (Heart)", "Standing", "None", "animal_state_walking", ["animal_body_part_body"], ["animal_organ_heart"], "pose_stand", "score_none"),
                       new(2, "Rifle A", "Scope A", "Ammo Type 1", 59.5, "Idle", "Body (Left Lung)", "Prone", "None", "animal_state_idle", ["animal_body_part_body"], ["animal_organ_leftlung"], "pose_prone", "score_none"),
                       new(3, "Rifle A", "Scope A", "Ammo Type 1", 60.0, "Idle", "Body (Right Lung, Shoulder Blade)", "Prone", "None", "animal_state_idle", ["animal_body_part_body"], ["animal_organ_rightlung", "animal_organ_shoulder_blade"], "pose_prone", "score_none")],
            Sponsors: [new(1, "Ammo Type 1", "nosler_logo.jpg")], IntegrityExact: 97.532, Texture: "common");
        return Task.FromResult<ScoreSheet?>(id switch
        {
            100000061 => Deer(typical, "Roosevelt Elk"),
            100000062 => Deer(typical, "Whitetail Deer (Non-Typical)"),
            100000063 => Moose(typical),
            100000064 => Bison(typical),
            _ => typical,
        });
    }

    static double R4(double x) => Math.Round(x, 4);

    /// <summary>The sheet of an elk or a non-typical rack (invented measurements, worked as the server works them): the abnormal and crown points, and the columns' sums.</summary>
    static ScoreSheet Deer(ScoreSheet s, string species)
    {
        var elk = species.Contains("Elk");
        (string Label, string Key, double A, double B)[] lines =
        [
            ("F. Length of Main Beam", "score_deer_f", 35.4331, 34.6457), ("G-1. Length of First Point", "score_whitetail_g1", 11.811, 11.4173), ("G-2. Length of Second Point", "score_whitetail_g2", 11.811, 12.2047),
            ("G-3. Length of Third Point", "score_whitetail_g3", 9.8425, 10.2362), ("G-4. Length of Fourth Point, if Present", "score_whitetail_g4", 7.874, 8.2677), ("G-5. Length of Fifth Point, if Present", "score_whitetail_g5", 5.9055, 0),
            ("G-6. Length of Sixth Point, if Present", "score_whitetail_g6", 0, 0), ("G-7. Length of Seventh Point, if Present", "score_whitetail_g7", 0, 0),
            ("H-1. Circumference at Smallest Place Between Burr and First Point", "score_whitetail_h1", 5.9055, 6.1024), ("H-2. Circumference at Smallest Place Between First and Second Points", "score_whitetail_h2", 5.9055, 5.9055),
            ("H-3. Circumference at Smallest Place Between Second and Third Points", "score_whitetail_h3", 5.5118, 5.5118), ("H-4. Circumference at Smallest Place Between Third and Fourth Points", "score_whitetail_h4", 5.1181, 5.315),
        ];
        if (elk) lines = [.. lines.Select(l => (l.Label, l.Key.Replace("whitetail", "elk"), l.A, l.B))];
        var rows = lines.Select(l => new SheetRow(l.Label, l.A, l.B, R4(Math.Abs(l.A - l.B)), l.Key)).ToList();
        (double R, double L)[] abnormal = elk ? [(3.937, 0), (1.9685, 0)] : [(2.3622, 2.1654), (1.9685, 1.7717), (1.5748, 0)];
        (double R, double L)[] crown = [(7.874, 8.2677), (0, 3.5433)];
        double c1 = 31.4961, c2 = R4(lines.Sum(l => l.A)), c3 = R4(lines.Sum(l => l.B)), diff = R4(rows.Sum(r => r.C!.Value)), e = R4(abnormal.Sum(a => a.R + a.L)), crowns = elk ? R4(crown.Sum(c => c.R + c.L)) : 0;
        var subtotal = R4(c1 + c2 + c3 + crowns);
        var subtract = elk ? R4(diff + e) : diff;
        List<SheetFact> sums = [new("Column 1", c1, "score_column:1"), new("Column 2", c2, "score_column:2"), new("Column 3", c3, "score_column:3")];
        if (elk) sums.Add(new("Total I", crowns, "score_total_suffix:I"));
        sums.AddRange([new("Subtotal", subtotal, "score_subtotal"), new("Subtract Column 4", subtract, "score_deer_subtract_column_4")]);
        if (elk) sums.Add(new("Total", R4(subtotal - subtract), "score_total"));
        else sums.AddRange([new("Subtotal", R4(subtotal - subtract), "score_subtotal"), new("Add line E. Total", e, "score_deer_add_abnormal"), new("Total", R4(subtotal - subtract + e), "score_total")]);
        if (elk) rows.Insert(0, new("E. Total of Lengths of Abnormal Points", null, null, e, "score_deer_e"));
        rows.Add(new("Total", c2, c3, subtract, "score_total"));
        return s with { Species = species, Rows = rows, Abnormal = abnormal, Crown = elk ? crown : null, Sums = sums, Score = sums[^1].Value };
    }

    /// <summary>The moose's sheet: counts of abnormal points, a spread, and the palm and beam rows.</summary>
    static ScoreSheet Moose(ScoreSheet s)
    {
        (string Label, string Key, double A, double B)[] lines = [("C. Number of Normal Points", "score_moose_c", 6, 5), ("D. Width of Palm", "score_moose_d", 11.811, 12.2047), ("E. Length of Palm Including Brow Palm", "score_moose_e", 33.4646, 32.6772), ("F. Circumference of Beam at Smallest Place", "score_moose_f", 7.874, 7.4803)];
        List<SheetRow> rows = [new("B. Number of Abnormal Points on Both Antlers", null, null, 3, "score_moose_b"), .. lines.Select(l => new SheetRow(l.Label, l.A, l.B, R4(Math.Abs(l.A - l.B)), l.Key))];
        double spread = 51.1811, c2 = lines.Sum(l => l.A), c3 = lines.Sum(l => l.B), column4 = R4(rows.Sum(r => r.C!.Value));
        rows.Add(new("Total", R4(c2), R4(c3), column4, "score_total"));
        var subtotal = R4(spread + c2 + c3);
        return s with
        {
            Kind = "moose",
            Species = "Moose (Typical)",
            Facts = [new("A. Greatest Spread", spread, "score_moose_a")],
            Rows = rows,
            Abnormal = [(2, 1)],
            Sums = [new("Column 1", spread, "score_column:1"), new("Column 2", R4(c2), "score_column:2"), new("Column 3", R4(c3), "score_column:3"), new("Subtotal", subtotal, "score_subtotal"),
                    new("Subtract Column 4", column4, "score_deer_subtract_column_4"), new("Total", R4(subtotal - column4), "score_total")],
            Score = R4(subtotal - column4),
        };
    }

    /// <summary>The bison's sheet: the two spreads that are not added, the horn's length and four circumferences with their places, and the columns' sums.</summary>
    static ScoreSheet Bison(ScoreSheet s)
    {
        (string Label, string Key, double A, double B)[] lines =
        [
            ("C. Length of Horn", "score_bison_length", 35.4331, 36.0236), ("D-1. Circumference at Base", "score_bison_horn_circumference_base", 20.4724, 20.2756), ("D-2. Circumference at First Quarter", "score_bison_horn_circumference_two", 17.3228, 17.5197),
            ("D-3. Circumference at Second Quarter", "score_bison_horn_circumference_three", 13.7795, 13.3858), ("D-4. Circumference at Third Quarter", "score_bison_horn_circumference_four", 7.874, 8.2677),
        ];
        var rows = lines.Select((l, i) => new SheetRow(l.Label, l.A, l.B, R4(Math.Abs(l.A - l.B)), l.Key, Location: i > 1 ? R4(36.0236 / 4 * (i - 1)) : null)).ToList();
        double c1 = R4(lines.Sum(l => l.A)), c2 = R4(lines.Sum(l => l.B)), diffs = R4(rows.Sum(r => r.C!.Value));
        return s with
        {
            Kind = "horn",
            Species = "Bison",
            Facts = [new("A. Greatest Spread (not added to score)", 47.2441, "score_bison_greatest_spread"), new("B. Tip to Tip Spread (not added to score)", 39.3701, "score_bison_tip_spread")],
            Rows = rows,
            Abnormal = [],
            Sums = [new("Column 1", c1, "score_column:1"), new("Column 2", c2, "score_column:2"), new("Subtotal", R4(c1 + c2), "score_subtotal"),
                new("Subtract Column 3", diffs, "score_subtract_column_three"), new("FINAL SCORE", R4(c1 + c2 - diffs), "score_final_score")],
            Score = R4(c1 + c2 - diffs),
        };
    }

    /// <summary>The trophy shot of the mock sheet: a drawn stand-in (a data link, so it needs no file).</summary>
    const string TrophyShot = "data:image/svg+xml;utf8,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 160 90'%3E%3Crect width='160' height='90' fill='%23566b3d'/%3E%3Crect y='62' width='160' height='28' fill='%233d4b2a'/%3E%3Ccircle cx='108' cy='34' r='14' fill='%23c9a46a'/%3E%3Crect x='96' y='44' width='26' height='24' fill='%23c9a46a'/%3E%3Ctext x='8' y='16' fill='white' font-size='10'%3ETrophy shot%3C/text%3E%3C/svg%3E";

    static readonly string[] Reserves = ["Reserve 01", "Reserve 02", "Reserve 03"], Lodges = ["Lodge A", "Lodge B", "Lodge C"];
    const long Latest = 100000100;

    static readonly WeaponStat[] WeaponStats =
    [
        new("Rifle A", "Ammo Type 1", 20, 80, 16, 100, 120.0), new("Rifle B", "Ammo Type 2", 10, 50, 5, 100, 150.0), new("Rifle C", "Ammo Type 3", 1, 100, 0, 0, null),
        new("Rifle D", "Ammo Type 4", 2, 50, 1, 100, 90.0), new("Shotgun A", "Ammo Type 5", 1, 100, 1, 100, 80.0),
    ];

    public Task<Totals> TotalsAsync(string handle) => Task.FromResult(new Totals(WeaponStats,
        [.. Names.Species.Take(22).Select((s, i) => new SpeciesStat(s.Name, i * 7 % 6, i * 5 % 21, i * 3 % 11)), new("Mule Deer (Typical)", 4, 3, 2), new("Mule Deer (Non-Typical)", 2, 1, 1)],
        [new("Treasure Chest", 2, 6.5, 4.25), new("Common Mushroom", 1, 12.345, 12.345)], 2005.0, 903 * 3600, 12.5, 5 * 3600));

    Expedition Make(long id, int n)
    {
        // the latest expedition is empty (profile:ongoing: in progress, with what its events have made so far, no distance and no achievement); the others have shots and kills
        var start = new DateTime(2026, 10, 22, 11, 16, 0).AddHours(-n * 9).AddMinutes(-n * 7);
        var open = id == Latest && mock == "profile:ongoing";
        if (id == Latest && !open) return new(id, Reserves[0], Lodges[0], start, start.AddMinutes(2), [], [], [], [], 0, 90, [], []);
        var species = n switch { 1 => "Mule Deer (Typical)", 2 => "Mule Deer (Non-Typical)", _ => Names.Species[(n * 5) % Names.Species.Length].Name };
        return new(id, Reserves[n % 3], n % 5 == 3 || n % 7 == 5 ? "" : Lodges[n % 3], start, open ? null : start.AddMinutes(38 + n), [WeaponStats[n % 5]], [new(species, 2, 1, 1)], [new Pickup("Common Mushroom", 12.5, start.AddMinutes(10))],
            open ? [] : [new Achievement("Hunter", "Harvest 1 " + species, DateOnly.FromDateTime(start), "0/7_90", 1), new Achievement("Long shot", "Hit an animal at 100 m", DateOnly.FromDateTime(start), "1/2_90", 100)], open ? 0 : 3.2 + n, (38 + n) * 60 + n * 17 % 60, [new ShedAntler(species, n % 2 == 0, 40.5, Define(species), start.AddMinutes(25))],
            [new(100000200 + n, species, WeaponStats[n % 5].Weapon, WeaponStats[n % 5].Ammo, 120.0 + n, 100.0 + n, 85.0 + n, start.AddMinutes(20), HarvestValue: 62.5 + n, Shots: 1 + n % 3, Define: Define(species), Gender: n % 2 == 0 ? "male" : "female", Texture: n % 4 == 1 ? "albino" : "common", ScoreType: n % 3 == 0 ? "T" : "",
                WeaponsUsed: [.. new[] { WeaponStats[n % 5].Weapon, WeaponStats[(n + 1) % 5].Weapon }.Take(1 + n % 2)])], LodgeUnknown: n % 7 == 5,
            CollectableTypes: open ? [] : [new("Common Mushroom", 2, 25.4, 14.2, "mushroom"), new("Easter Egg Gold", 1, 3, 3, "easter_egg"), new("Skull Rare", 1, 20, 20, "skull"), new("Byzantine Coin", 1, 1, 1, "artifact")]);
    }

    // the picture name of a species as the server sends it: "Mule Deer (Typical)" is mule_deer
    static string Define(string species) => species.Split(" (")[0].ToLowerInvariant().Replace(' ', '_');

    const int TaxidermyEms = 10, TaxidermyGms = 2000;
    const long FirstKill = 100000200;
    readonly Dictionary<long, string> taxidermized = [];

    // the own hunts 1 to 4 back: allowed with 71 h left and a skull, allowed with 2 h left and no skull, taxidermized, skull mounted; the older ones are past the 72 hours
    TaxidermyOffer? Offer(int n, long kill) => taxidermized.GetValueOrDefault(kill) is { } done ? new(DateTime.UtcNow, TaxidermyEms, TaxidermyGms, n % 2 == 1, done) : n switch
    {
        1 => new(DateTime.UtcNow.AddHours(71.5), TaxidermyEms, TaxidermyGms, true),
        2 => new(DateTime.UtcNow.AddHours(2.5), TaxidermyEms, TaxidermyGms),
        3 => new(DateTime.UtcNow.AddHours(40), TaxidermyEms, TaxidermyGms, true, "taxidermy"),
        4 => new(DateTime.UtcNow.AddHours(10), TaxidermyEms, TaxidermyGms, true, "skull"),
        _ => null,
    };

    public Task<Expedition?> ExpeditionAsync(string handle, long? id)
    {
        // an id outside the made-up history (the captured one is a real id) shows the nearest entry
        var n = id is null ? 0 : (int)Math.Clamp(Latest - id.Value, 0, 54);
        var e = Make(id ?? Latest, n);
        if (handle == Own) e = e with { Kills = [.. e.Kills.Select(k => k with { Taxidermy = Offer((int)(k.Id - FirstKill), k.Id) })] };
        return Task.FromResult<Expedition?>(e);
    }

    public Task<Result<TaxidermyDone>> TaxidermizeAsync(long killId, string product, string currency)
    {
        var n = (int)(killId - FirstKill);
        var state = wallet ??= new();
        if (mock == "taxidermy:late") return Task.FromResult(Result<TaxidermyDone>.Fail("Taxidermy.TooLate"));
        if (mock == "taxidermy:already" || taxidermized.ContainsKey(killId) || n is 3 or 4) return Task.FromResult(Result<TaxidermyDone>.Fail("Taxidermy.Already"));
        if (n >= 5) return Task.FromResult(Result<TaxidermyDone>.Fail("Taxidermy.TooLate"));
        if (mock == "taxidermy:fail" || n is not (1 or 2) || product == "skull" && n % 2 == 0) return Task.FromResult(Result<TaxidermyDone>.Fail("Taxidermy.Failed"));
        var gms = currency == "gms";
        if (!state.Spend(gms, gms ? TaxidermyGms : TaxidermyEms, "Taxidermy (immediate)")) return Task.FromResult(Result<TaxidermyDone>.Fail(gms ? "Taxidermy.NotEnoughGms" : "Taxidermy.NotEnoughEms"));
        taxidermized[killId] = product;
        return Task.FromResult(Result<TaxidermyDone>.Success(new(product, state.Ems, state.Gms)));
    }

    public Task<Page<HistoryRow>> HistoryAsync(string handle, int page)
    {
        var all = Enumerable.Range(0, 55).Select(n => Make(Latest - n, n)).Select(e => new HistoryRow(e.Id, e.Start, e.Seconds, e.Reserve, e.Lodge, e.Collectables.Count, e.Kills.Count, e.LodgeUnknown)).ToList();
        var n = Math.Clamp(page, 1, 2);
        return Task.FromResult(new Page<HistoryRow>(all.Skip((n - 1) * 40).Take(40).ToList(), n, 2));
    }

    // the own bests show only the disabled box; another hunter's bests are made up. Season 3 is queued then building then done, season 4 building then done: each read goes a step on
    readonly Dictionary<int, int> reads = [];

    public Task<PersonalBest> BestAsync(string handle, int season)
    {
        if (handle == Own) return Task.FromResult(new PersonalBest("disabled", []));
        var step = reads[season] = reads.GetValueOrDefault(season) + 1;
        if (season == 5) return Task.FromResult(new PersonalBest("empty", []));
        if (season == 3 && step == 1) return Task.FromResult(new PersonalBest("queued", []));
        if (season == 3 && step == 2 || season == 4 && step == 1) return Task.FromResult(new PersonalBest("building", []));
        return Task.FromResult(new PersonalBest("done", Names.Species.Take(12).Select((s, i) => new BestRow(s.Name, 8.5 + i * 1.3, 60 + i * 11.7, WeaponStats[i % 5].Weapon, new DateTime(2026, 10, 2, 13, 42, 0).AddDays(-i * 3), 100000200 + i)).ToList()));
    }

    public Task<Progress> ProgressAsync() => Task.FromResult(new Progress(50, 100, 12, new("Achievement One", "Placeholder description of the achievement.", new(2026, 7, 9))));
    public Task<int> ExpeditionCountAsync() => Task.FromResult(42);
}
