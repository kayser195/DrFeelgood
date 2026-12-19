using System.Reflection;
using System.Text.RegularExpressions;
using DrFeelgood;
using DrFeelgood.Core;
using Meitou.Modding;
using static CoreTests.Fake;

namespace CoreTests;

/// <summary>
/// Version 2.2: the grouping of list and field conflicts, code-mod overrides moved to "changes by code mods", the report's order (also in the
/// game's top conflicts), known stand-ins, the "probably needs" filter, and the plain-language summary (verdicts, sentence templates, caps, the
/// game page's rows).
/// </summary>
static class SummaryTests
{
    public static readonly (string Name, Action<Checks> Run)[] All =
    [
        ("2.2 groups: a set shaped like a real report, card counts before and after, every entry kept", RealShape),
        ("2.2 groups: list conflicts one card per mods, record type and list, with per-entry values", ListCards),
        ("2.2 groups: field conflicts one card per set of mods, the fields listed, winner and original values kept", FieldCards),
        ("2.2 groups: code overrides are changes by code mods, merged per code mod and field; not real conflicts", CodeMove),
        ("2.2 groups: grouping a grouped result again changes nothing (a 2.1 report upgrades)", Idempotent),
        ("2.2 order: put back first, then gameplay conflicts; code mods and cosmetic last; the game page's top 10 alike", Ranking),
        ("2.2 stand-ins: 90% of missing files for absent mods is no action needed, listed after real problems", StandIns),
        ("2.2 notices: generic \"probably needs\" phrases dropped unless the log confirms; titles and ids kept", Notices),
        ("2.2 notices: from a scan, with a description and the game's log", NoticesScanned),
        ("summary: the three verdicts with the 2.2.1 severity, and the plain counts", Verdicts),
        ("summary: each \"fix these\" sentence template", Templates),
        ("summary: at most 10 problems and 5 points worth a look, the rest counted", Caps),
        ("summary: the ignore counts match the cards; no jargon", IgnoreAndJargon),
        ("summary: first in the HTML report, the JSON and the text; the game page's first group", Placement),
        ("summary: the game page's summary is at most 3 pages of rows of at most 30 characters", PageRows),
        ("summary: no two items share a sentence; the same problem in several mods is one line", Repeats),
        ("2.2.1 stand-ins: the HTML card lists the first 30 files and counts the rest; the totals stay", StandInCap),
        ("2.2.1 patch line: an installed patch for a pair is named on its cards, never hiding them", PatchLine),
    ];

    static ScannedMod M(string name, int order) => new() { Name = name, Order = order };

    static Finding ListEntry(string a, string b, string type, string list, int i, Importance imp = Importance.Gameplay) => new()
    {
        Id = $"list:{a}:{b}:{list}:{i}", Category = Category.ListConflict, Importance = imp, Kind = "list-entry",
        Title = $"Rec {i}: list \"{list}\", entry Thing {i}", Text = $"{a} and {b} change the same list entry.",
        Advice = $"If you want {a}'s version, load it after {b} (lower in the mod list). If both should apply, a patch that combines them is needed.",
        Mods = [a, b], Record = $"{i}-{a}.mod", RecordName = $"Rec {i}", RecordType = type, Field = $"list \"{list}\", entry Thing {i}",
        BaseValue = "in the list (1, 0, 0)", Values = [new(a, 1, $"in the list (1, 1, {i})"), new(b, 2, $"in the list (1, 0, {i + 1})")], Winner = b, Overridden = [a],
    };

    static Finding Field(string a, string b, string type, string field, int i, Importance imp = Importance.Balance) => new()
    {
        Id = $"field:{a}:{b}:{field}:{i}", Category = Category.RealConflict, Importance = imp, Kind = "field", Title = $"Rec {i}: {field}",
        Text = $"{a} and {b} both change Rec {i}'s {field}.", Advice = $"If you want {a}'s version, load {a} after {b} (lower in the mod list).",
        Mods = [a, b], Record = $"{i}-{a}.mod", RecordName = $"Rec {i}", RecordType = type, Field = field, BaseValue = $"{i}",
        Values = [new(a, 1, $"{i + 1}"), new(b, 2, $"{i + 2}")], Winner = b, Overridden = [a],
    };

    static Finding Code(string code, string other, string field, int i, string? record = null) => new()
    {
        Id = $"code:{other}:{field}:{i}", Category = Category.RealConflict, Importance = Importance.Gameplay, Kind = "code-override",
        Title = $"Race {i}: {field} (changed by code)", Text = $"{other} sets Race {i}'s {field} to 3, but the code mod {code} changes it to 30 when the game starts.",
        Mods = [other, code], Record = record ?? $"{i}-{other}.mod", RecordName = $"Race {i}", RecordType = "race", Field = field,
        Values = [new(other, 1, "3"), new(code, 9, "30")], Winner = code, Overridden = [other],
    };

    static Finding PutsBack(string fixer, string[] others, int i) => new()
    {
        Id = $"back:{i}", Category = Category.RealConflict, Importance = Importance.Gameplay, Kind = "puts-back", Title = $"Unit {i}: playable",
        Text = $"{string.Join(" and ", others)} change Unit {i}'s playable, but {fixer} loads later and sets it back to the original value false, undoing the change.",
        Mods = [.. others, fixer], Record = $"{i}-x.mod", RecordName = $"Unit {i}", RecordType = "race", Field = "playable", BaseValue = "false",
        Values = [.. others.Select((o, k) => new ModValue(o, k + 1, "true")), new(fixer, 9, "false")], Winner = fixer, Overridden = [.. others],
    };

    static Finding Can(string kind, string mod, string title = "", string text = "", string advice = "", Importance imp = Importance.Critical, List<string>? mods = null) => new()
    {
        Id = $"{kind}:{mod}", Category = Category.CantLoad, Importance = imp, Kind = kind, Title = title.Length > 0 ? title : $"{mod}: {kind}",
        Text = text, Advice = advice, Mods = mods ?? [mod],
    };

    static Finding Simple(Category cat, string kind, Importance imp, params string[] mods) => new()
    {
        Id = $"{kind}:{string.Join("+", mods)}:{cat}:{imp}", Category = cat, Importance = imp, Kind = kind, Title = $"{kind} {cat} {imp}",
        Text = "x.", Mods = [.. mods], RecordName = "Thing", RecordType = "town", Winner = mods[^1], Overridden = [.. mods[..^1]],
    };

    static readonly string[] Names =
    [
        "LivingWorld", "New Weapons Dissemination Mod", "Trade Prices", "Economy and Food", "Hiver_Expansion", "DialoguePlus", "Dialogue Expanded",
        "Let's Talk", "KlsRockPolish", "FASTR", "shoppingecon", "MeitouBetterBuilding", "MeitouPathfinding", "Forgotten Buildings",
        "Hydroponics Plus", "Storm Walls", "Advanced Camping", "Crab Raiders", "radiantfacesskeletonpatch", "Animation Pack", "RadiantFacesFixes", "RadiantFaces",
    ];

    static List<ScannedMod> Mods() => [.. Names.Select((n, i) => M(n, i + 1)), .. Enumerable.Range(0, 120).Select(i => M($"Small {i}", 100 + i))];

    /// <summary>A raw (ungrouped) set shaped like the 2.1 report's numbers: 138 list entries, 111 fields, 22 lone and 46 grouped code overrides, 6 put back.</summary>
    static List<Finding> Shape()
    {
        var f = new List<Finding>();
        f.AddRange(Enumerable.Range(0, 67).Select(i => ListEntry("LivingWorld", "New Weapons Dissemination Mod", "character", "weapons", i)));
        f.AddRange(Enumerable.Range(100, 15).Select(i => ListEntry("Trade Prices", "Economy and Food", "items culture", "trade prices", i)));
        f.AddRange(Enumerable.Range(200, 5).Select(i => ListEntry("New Weapons Dissemination Mod", "Hiver_Expansion", "character", "weapons", i)));
        f.AddRange(Enumerable.Range(0, 51).Select(i => ListEntry($"Small {i}", $"Small {i + 60}", "character", "weapons", 300 + i)));
        string[] types = ["dialogue", "dialogue line", "squad template"];
        f.AddRange(Enumerable.Range(0, 19).Select(i => Field("DialoguePlus", "Dialogue Expanded", types[i % 3], $"setting {i % 6}", i)));
        f.AddRange(Enumerable.Range(100, 14).Select(i => Field("Let's Talk", "Dialogue Expanded", "dialogue", "repetition limit", i)));
        f.AddRange(Enumerable.Range(200, 14).Select(i => Field("KlsRockPolish", "FASTR", "foliage mesh", "material type", i, Importance.Cosmetic)));
        f.AddRange(Enumerable.Range(300, 10).Select(i => Field("shoppingecon", "LivingWorld", "character", "wages", i)));
        f.AddRange(Enumerable.Range(0, 54).Select(i => Field($"Small {i}", $"Small {i + 1}", "character", "strength", 400 + i)));
        // The lone overrides of the real report (22), and the big sets that were groups in 2.1 (46).
        void Codes(string code, string other, string field, int n, int from) => f.AddRange(Enumerable.Range(from, n).Select(i => Code(code, other, field, i)));
        Codes("MeitouBetterBuilding", "Forgotten Buildings", "match slope", 2, 0);
        Codes("MeitouBetterBuilding", "Hydroponics Plus", "match slope", 2, 10);
        Codes("MeitouBetterBuilding", "Forgotten Buildings", "above ground", 1, 20);
        Codes("MeitouPathfinding", "Crab Raiders", "pathfind footprint radius", 3, 30);
        Codes("MeitouPathfinding", "Hiver_Expansion", "pathfind acceleration", 3, 40);
        Codes("MeitouPathfinding", "Hiver_Expansion", "pathfind footprint radius", 3, 50);
        Codes("MeitouPathfinding", "radiantfacesskeletonpatch", "pathfind acceleration", 3, 60);
        Codes("MeitouPathfinding", "radiantfacesskeletonpatch", "pathfind footprint radius", 3, 70);
        Codes("MeitouBetterBuilding", "Storm Walls", "vertical position tolerance", 2, 80);
        Codes("MeitouBetterBuilding", "Advanced Camping", "match slope", 6, 100);
        Codes("MeitouBetterBuilding", "Forgotten Buildings", "vertical position tolerance", 10, 200);
        Codes("MeitouPathfinding", "Animation Pack", "pathfind footprint radius", 15, 300);
        Codes("MeitouPathfinding", "Animation Pack", "pathfind acceleration", 15, 400);
        f.AddRange(Enumerable.Range(0, 6).Select(i => PutsBack("RadiantFacesFixes", ["RadiantFaces", $"Small {i}"], i)));
        return f;
    }

    static int Total(List<Finding> findings, Category c) => Report.Counts(new ScanResult { Findings = findings })[c].Values.Sum();

    static void RealShape(Checks c)
    {
        var raw = Shape();
        int listBefore = raw.Count(f => f.Category == Category.ListConflict), realBefore = raw.Count(f => f.Category == Category.RealConflict);
        var r = Grouping.Apply(raw, Mods());
        int ListCards = r.Count(f => f.Category == Category.ListConflict), RealCards = r.Count(f => f.Category == Category.RealConflict);
        c.That(listBefore == 138 && ListCards == 3 + 51, "list conflicts: 138 cards before, 54 after", ListCards.ToString());
        c.That(realBefore == 111 + 68 + 6 && RealCards == 4 + 54 + 6, "real conflicts: 185 cards before, 64 after",
            RealCards.ToString());
        c.That(Total(r, Category.ListConflict) == 138, "every list entry still counted", Total(r, Category.ListConflict).ToString());
        c.That(Total(r, Category.RealConflict) == 111 + 6, "real conflicts count 117: no code override among them", Total(r, Category.RealConflict).ToString());
        c.That(Total(r, Category.CodeChanges) == 68, "the 68 code overrides are changes by code mods", Total(r, Category.CodeChanges).ToString());
        var ids = raw.Where(f => f.Kind is "list-entry" or "field" or "code-override").Select(f => f.Record + "|" + f.Field).ToHashSet();
        var kept = r.SelectMany(f => f.Items is { } items && f.Grouped > 0
            ? items.Select(i => i.Record + "|" + (f.Kind == "list-entry" ? $"list \"{Grouping.ListOf(f.Field + ", entry x")?.List}\", {i.Field}" : i.Field ?? f.Field))
            : [f.Record + "|" + f.Field]).ToHashSet();
        c.That(ids.All(kept.Contains), "every entry is kept inside a card", string.Join(", ", ids.Where(x => !kept.Contains(x)).Take(5)));
        c.That(r.Count < raw.Count / 2, "far fewer cards", $"{raw.Count} -> {r.Count}");
    }

    static void ListCards(Checks c)
    {
        var r = Grouping.Apply([.. Enumerable.Range(0, 68).Select(i => ListEntry("LivingWorld", "New Weapons Dissemination Mod", "character", "weapons", i)),
            ListEntry("LivingWorld", "New Weapons Dissemination Mod", "character", "clothing", 900)], Mods());
        var g = r.Single(f => f.Grouped > 0);
        c.That(g.Title == "LivingWorld vs New Weapons Dissemination Mod: 68 entries in the character \"weapons\" lists, New Weapons Dissemination Mod wins",
            "the title says who, how many, which list and who wins", g.Title);
        c.That(g is { Category: Category.ListConflict, Kind: "list-entry", Winner: "New Weapons Dissemination Mod" } && g.Items!.Count == 68, "one card of 68");
        var first = g.Items![0];
        c.That(first.Field == "entry Thing 0" && first.Values!.Count == 2 && first.BaseValue == "in the list (1, 0, 0)" && first.Importance == Importance.Gameplay,
            "each entry keeps its values, original value and importance", $"{first.Field} {first.BaseValue}");
        c.That(r.Count(f => f.Grouped == 0) == 1, "another list of the same mods is its own card");
        var mixed = Grouping.Apply([ListEntry("A", "B", "character", "weapons", 1), ListEntry("A", "B", "character", "weapons", 2) is var x ? Swap(x) : x], Mods());
        c.That(mixed.Single().Winner is null && mixed.Single().Items!.All(i => i.Note!.EndsWith(" wins")), "different winners: each entry says who wins");
    }

    static Finding Swap(Finding f)
    {
        f.Winner = f.Mods[0];
        f.Overridden = [f.Mods[1]];
        return f;
    }

    static void FieldCards(Checks c)
    {
        string[] types = ["dialogue", "dialogue line"];
        var r = Grouping.Apply([.. Enumerable.Range(0, 19).Select(i => Field("DialoguePlus", "Dialogue Expanded", types[i % 2], $"setting {i % 3}", i)),
            Field("Other A", "Other B", "race", "playable", 50)], Mods());
        var g = r.Single(f => f.Grouped > 0);
        c.That(g.Title == "DialoguePlus vs Dialogue Expanded: 3 fields on 19 records, Dialogue Expanded wins", "one card for the pair", g.Title);
        c.That(g.Text.Contains("setting 0, setting 1 and setting 2") && g.Text.Contains("(dialogue and dialogue line)"), "the fields and types listed", g.Text);
        c.That(g.Items!.All(i => i.Field is not null && i.BaseValue is not null && i.Values!.Count == 2 && i.Type is not null), "each record's field, values and original value");
        c.That(g.Importance == Importance.Balance && g.Winner == "Dialogue Expanded", "importance and winner kept");
        var one = Grouping.Apply([.. Enumerable.Range(0, 3).Select(i => Field("A", "B", "character", "wages", i))], Mods()).Single();
        c.That(one.Title == "A vs B: wages on 3 character records, B wins" && one.Field == "wages", "a single field is named in the title", one.Title);
    }

    static void CodeMove(Checks c)
    {
        var mods = Mods();
        var r = Grouping.Apply([.. Shape().Where(f => f.Kind == "code-override")], mods);
        c.That(r.All(f => f.Category == Category.CodeChanges), "all are changes by code mods", string.Join(" | ", r.Select(f => f.Category + " " + f.Title)));
        string Key(Finding f) => $"{f.Winner}|{f.Field ?? "*"}|{f.Grouped}";
        var keys = r.Select(Key).OrderBy(k => k).ToList();
        string[] want = ["MeitouBetterBuilding|above ground|0", "MeitouBetterBuilding|match slope|10", "MeitouBetterBuilding|vertical position tolerance|12",
            "MeitouPathfinding|pathfind acceleration|21", "MeitouPathfinding|pathfind footprint radius|24"];
        c.That(keys.SequenceEqual(want), "merged into the group of the same code mod and field", string.Join(" ; ", keys));
        var slope = r.Single(f => f.Field == "match slope");
        c.That(slope.Overridden.SequenceEqual(["Forgotten Buildings", "Hydroponics Plus", "Advanced Camping"]) && slope.Text.Contains("This is what MeitouBetterBuilding does"),
            "the group names every other mod and keeps the explanation", slope.Text);
        c.That(r.Single(f => f.Grouped == 0).Advice.StartsWith("Nothing to do if you want MeitouBetterBuilding's change", StringComparison.Ordinal), "a lone one keeps its explanation");

        // Lone overrides of several fields of one code mod, with no group to join: one group per code mod.
        var lone = Grouping.Apply([Code("Fixer", "A", "speed", 1), Code("Fixer", "B", "range", 2), Code("Other Code", "A", "speed", 3)], [M("A", 1), M("B", 2), M("Fixer", 3), M("Other Code", 4)]);
        var fixer = lone.Single(f => f.Winner == "Fixer");
        c.That(fixer is { Grouped: 2, Field: null } && fixer.Title == "Fixer changes 2 fields on 2 race records" && fixer.Items!.All(i => i.Field is not null),
            "a group per code mod, the fields per record", fixer.Title);

        var result = new ScanResult { Mods = mods, Findings = Grouping.Apply(Shape(), mods) };
        var shown = new Snapshot(result);
        c.That(shown.Notice.Contains(shown.Plain.Headline) && !shown.Notice.Contains("Real conflicts"), "the game's notice says the verdict", shown.Notice);
        c.That(Report.Summary(result).Contains("Real conflict: 117 in"), "the counts: 117 real conflicts", Report.Summary(result));
    }

    static void Idempotent(Checks c)
    {
        var mods = Mods();
        var once = Grouping.Apply(Shape(), mods);
        var twice = Grouping.Apply(once, mods);
        string Sig(List<Finding> l) => string.Join("\n", l.Select(f => $"{f.Category}|{f.Title}|{f.Grouped}").OrderBy(x => x));
        c.That(Sig(once) == Sig(twice), "the same cards", $"{once.Count} / {twice.Count}");

        // A 2.1 report: code overrides grouped the old way, lists and fields single.
        var old = new ScanResult { Format = 3, Mods = mods };
        old.Findings.AddRange(Shape().Where(f => f.Kind != "code-override"));
        var bigOld = Enumerable.Range(300, 15).Select(i => Code("MeitouPathfinding", "Animation Pack", "pathfind footprint radius", i)).ToList();
        old.Findings.Add(new Finding
        {
            Category = Category.CodeChanges, Kind = "code-changes", Importance = Importance.Gameplay, Title = "MeitouPathfinding changes pathfind footprint radius on 15 race records",
            Mods = ["Animation Pack", "MeitouPathfinding"], Field = "pathfind footprint radius", RecordType = "race", Winner = "MeitouPathfinding", Overridden = ["Animation Pack"],
            Count = 15, Grouped = 15, Items = [.. bigOld.Select(f => new Item { Record = f.Record, Name = f.RecordName, Values = f.Values, Importance = f.Importance })],
        });
        old.Findings.AddRange(Enumerable.Range(30, 3).Select(i => Code("MeitouPathfinding", "Crab Raiders", "pathfind footprint radius", i)));
        var now = Report.Upgrade(old);
        var radius = now.Findings.Single(f => f.Category == Category.CodeChanges && f.Field == "pathfind footprint radius");
        c.That(now.Format == new ScanResult().Format && radius.Grouped == 18 && radius.Overridden.SequenceEqual(["Crab Raiders", "Animation Pack"]), "the old group takes in the lone ones",
            $"{radius.Grouped} {string.Join(",", radius.Overridden)}");
        c.That(now.Findings.Count(f => f.Category == Category.ListConflict) == 54, "list conflicts grouped on upgrade");
        c.That(Scan.Sorted(now.Findings).SequenceEqual(now.Findings), "sorted in today's order");
    }

    static void Ranking(Checks c)
    {
        var standIn = Can("missing-files", "Pack", imp: Importance.Gameplay);
        standIn.StandIn = true;
        var findings = new List<Finding>
        {
            Simple(Category.Expected, "patch", Importance.Gameplay, "A", "B"),
            Simple(Category.SameValue, "same-value", Importance.Gameplay, "A", "B"),
            Simple(Category.CodeChanges, "code-changes", Importance.Critical, "A", "Code"),
            standIn,
            Simple(Category.RealConflict, "field", Importance.Cosmetic, "A", "B"),
            Simple(Category.ListConflict, "list-entry", Importance.Balance, "A", "B"),
            Simple(Category.Notice, "described-need", Importance.Gameplay, "A"),
            Simple(Category.ListConflict, "list-entry", Importance.Gameplay, "A", "B"),
            Simple(Category.RealConflict, "field", Importance.Critical, "A", "B"),
            Simple(Category.DeletedAndEdited, "deleted-and-edited", Importance.Gameplay, "A", "B"),
            Simple(Category.RealConflict, "puts-back", Importance.Balance, "A", "B"),
            Simple(Category.Notice, "log-said", Importance.Gameplay, "A"),
            Can("code-version", "Old Code"),
        };
        var order = Scan.Sorted(findings).Select(f => f.Kind + "/" + f.Importance).ToList();
        string[] want = ["code-version/Critical", "log-said/Gameplay", "puts-back/Balance", "deleted-and-edited/Gameplay", "field/Critical", "list-entry/Gameplay",
            "described-need/Gameplay", "list-entry/Balance", "field/Cosmetic", "missing-files/Gameplay", "code-changes/Critical", "same-value/Gameplay", "patch/Gameplay"];
        c.That(order.SequenceEqual(want), "the report's order", string.Join(" | ", order));

        var big = Simple(Category.RealConflict, "field", Importance.Gameplay, "C", "D");
        big.Grouped = 20;
        var small = Simple(Category.RealConflict, "field", Importance.Gameplay, "A", "B");
        c.That(Scan.Sorted([small, big]).First() == big, "within a rank, the bigger group first");

        var result = new ScanResult { Mods = [M("A", 1), M("B", 2), M("C", 3), M("D", 4)], Findings = [.. Scan.Sorted(findings)] };
        var shown = new Snapshot(result);
        Category[] serious = [Category.RealConflict, Category.ListConflict, Category.DeletedAndEdited, Category.ReplacedWhole];
        var html = result.Findings.Where(f => serious.Contains(f.Category) && f.Importance != Importance.Cosmetic).Select(f => Lines.Wrap(f.Title)[0]).ToList();
        var game = shown.Conflicts.Select(p => p.Lines[1]).ToList();
        c.That(game.SequenceEqual(html), "the game's top conflicts in the report's order", string.Join(" | ", game) + " // " + string.Join(" | ", html));
        c.That(shown.ConflictsWithCosmetic.Last().Lines[1] == "field RealConflict Cosmetic", "cosmetic last when shown");
    }

    static Finding Missing(string mod, int standIns, int own, string? maker = null, int byMaker = 0)
    {
        var items = new List<Item>();
        for (int i = 0; i < standIns; i++) items.Add(new Item { Name = $"R{i}", Field = "mesh", File = $"mods/Gone {i % 3}/m{i}.mesh", Note = $"it is in the mod \"Gone {i % 3}\", which is not installed" });
        for (int i = 0; i < byMaker; i++) items.Add(new Item { Record = $"{i}-{maker}.mod", Name = $"S{i}", Field = "mesh", File = $"data/x/s{i}.mesh", Note = "no such file in the game or any enabled mod" });
        for (int i = 0; i < own; i++) items.Add(new Item { Record = $"{i}-{mod}.mod", Name = $"O{i}", Field = "icon", File = $"mods/{mod}/o{i}.png", Note = "the file is not in that mod's folder" });
        return new Finding
        {
            Id = $"assets:{mod}", Category = Category.CantLoad, Importance = Importance.Gameplay, Kind = "missing-files", Title = $"{mod}: {items.Count} missing files",
            Text = "...", Advice = "Install and turn on the mod named above, which holds these files.", Mods = [mod], Count = items.Count, Items = items,
        };
    }

    static void StandIns(Checks c)
    {
        var enabled = new HashSet<string> { "Pack", "Own Mod" };
        c.That(Grouping.StandIns(Missing("Pack", 90, 10), enabled), "90 of 100 for absent mods: stand-ins");
        c.That(!Grouping.StandIns(Missing("Pack", 89, 11), enabled), "89 of 100: not");
        c.That(Grouping.StandIns(Missing("Pack", 50, 5, "Absent Maker", 45), enabled), "records made by a mod that is not enabled count too");
        c.That(!Grouping.StandIns(Missing("Pack", 50, 5, "Pack Old", 45), enabled), "the mod's own records (an older file name) do not");
        c.That(!Grouping.StandIns(Missing("Pack", 50, 5, "Own Mod", 45), enabled), "records of an enabled mod do not");
        c.That(!Grouping.StandIns(Missing("Own Mod", 0, 3), enabled), "a few files missing from the mod's own folder: a real problem");

        var r = Grouping.Apply([Missing("Pack", 95, 5), Missing("Own Mod", 0, 2), Can("code-version", "Old Code", text: "built for Meitou >=0.28.0 <0.30.0; this is 0.35.0")],
            [M("Pack", 1), M("Own Mod", 2), M("Old Code", 3)]);
        var pack = r.Single(f => f.Mods[0] == "Pack");
        c.That(pack is { StandIn: true, Importance: Importance.Cosmetic, Category: Category.CantLoad } && pack.Title.EndsWith("(known stand-ins, no action needed)")
            && pack.Advice.StartsWith("Nothing to do"), "marked: no action needed, cosmetic", pack.Title + " / " + pack.Advice);
        c.That(r.Single(f => f.Mods[0] == "Own Mod").StandIn is null, "the real problem is not marked");
        var order = Scan.Sorted(r).Select(f => f.Mods[0]).ToList();
        c.That(order.SequenceEqual(["Old Code", "Own Mod", "Pack"]), "real problems first", string.Join(" | ", order));
        var sum = PlainSummary.Of(new ScanResult { Mods = [M("Pack", 1), M("Own Mod", 2), M("Old Code", 3)], Findings = r });
        c.That(sum.Fix.Count == 2 && sum.Fix.All(p => p.Mod != "Pack") && sum.Ignore.Any(l => l.StartsWith("100 missing files in Pack are stand-ins")),
            "the summary: not a problem, counted under ignore", string.Join(" | ", sum.Ignore));
        c.That(Grouping.Apply(r, [M("Pack", 1), M("Own Mod", 2), M("Old Code", 3)]).Single(f => f.Mods[0] == "Pack").Title.Split("stand-ins").Length == 2, "marked once");
    }

    static Finding Need(string mod, string label, string id, bool off = false) => new()
    {
        Id = $"described:{mod}:{id}", Category = Category.Notice, Importance = Importance.Gameplay, Kind = "described-need", Mods = [mod],
        Title = $"{mod} probably needs {label}",
        Text = $"{mod}'s description says it needs {label} (Steam Workshop {id}), which is {(off ? "installed but turned off" : "not installed")}. "
            + "Its file does not list it as a requirement, so this is read from the text and may be wrong.",
    };

    static Finding LogSaid(string mod, string what) => new()
    {
        Id = $"log:{mod}:1", Category = Category.Notice, Importance = Importance.Gameplay, Kind = "log-said", Mods = [mod], Title = $"{mod} reported a problem",
        Text = $"In its last session the game logged for {mod}: \"{what}\"", Advice = "Follow what the message says; it comes from the mod itself.",
    };

    static void Notices(Checks c)
    {
        c.That(Grouping.Generic("compatibility patch") && Grouping.Generic("this mod") && Grouping.Generic("Here") && Grouping.Generic(""), "generic phrases");
        c.That(!Grouping.Generic("Vanilla Style Music Expanded") && !Grouping.Generic("GROUNDED: Basic Attack Animations") && !Grouping.Generic("Patch Pack"),
            "mod names are not");
        var said = LogSaid("Rotation", "\"Vanilla Style Music Expanded\" is not enabled: it holds the songs this mod plays. Subscribe to it (Steam Workshop 1000000001) and enable it in the launcher.");
        var findings = new List<Finding>
        {
            Need("Holy Mines", "\"compatibility patch\"", "1000000002"),
            Need("Rotation", "\"Vanilla Style Music Expanded\"", "1000000001"),
            Need("NWDM", "Workshop item 1000000003", "1000000003"),
            Need("Holy Villages", "\"compatibility patch\"", "1000000004", off: true),
            Need("Patched Mod", "\"compatibility patch\"", "1234567"),
            LogSaid("Patched Mod", "the compatibility patch (Steam Workshop 1234567) is missing"),
            said,
        };
        var r = Grouping.Apply(findings, [M("Holy Mines", 1), M("Rotation", 2), M("NWDM", 3), M("Holy Villages", 4), M("Patched Mod", 5)]);
        var needs = r.Where(f => f.Kind == "described-need").Select(f => f.Mods[0]).OrderBy(x => x).ToList();
        c.That(!needs.Contains("Holy Mines"), "\"compatibility patch\" dropped", string.Join(", ", needs));
        c.That(needs.Contains("Rotation"), "\"Vanilla Style Music Expanded\" kept (a real title; the log confirms it too)");
        c.That(needs.Contains("NWDM"), "a bare Workshop id kept");
        c.That(needs.Contains("Holy Villages"), "an installed mod (turned off) resolves: kept");
        c.That(needs.Contains("Patched Mod"), "a generic phrase the log confirms: kept");
        c.That(r.Count(f => f.Kind == "log-said") == 2, "every log line kept");
        c.That(Grouping.KeepNeed(Need("Rotation", "\"compatibility patch\"", "1000000001"), [said]), "a generic phrase whose Workshop id the log names: kept");
    }

    static void NoticesScanned(Checks c)
    {
        using var g = new Fake();
        string folder = g.Mod("Holy Mines", [Int(FoodStore, "floors", 1)]);
        File.WriteAllText(Path.Combine(folder, "workshop_description.txt"),
            "Requires the [url=https://steamcommunity.com/sharedfiles/filedetails/?id=1000000002]compatibility patch[/url] for other mods.");
        string other = g.Mod("Music Rotation", [Int(Hut, "floors", 1, "Hut")]);
        File.WriteAllText(Path.Combine(other, "workshop_description.txt"),
            "You need [url=https://steamcommunity.com/sharedfiles/filedetails/?id=1000000001]Vanilla Style Music Expanded[/url] for the songs.");
        string bare = g.Mod("Weapons", [Int(Bread, "value", 3, "Bread")]);
        File.WriteAllText(Path.Combine(bare, "workshop_description.txt"), "Requires https://steamcommunity.com/sharedfiles/filedetails/?id=1000000003 to work.");
        g.Enable("Holy Mines", "Music Rotation", "Weapons");
        string log = Path.Combine(g.Library, "log.txt");
        File.WriteAllLines(log, ["mod       Music Rotation: \"Vanilla Style Music Expanded\" is not enabled: it holds the songs this mod plays."]);
        var r = g.Scan(log: log);
        var needs = r.Findings.Where(f => f.Kind == "described-need").Select(f => f.Title).ToList();
        c.That(needs.Count == 2 && needs.Any(t => t.Contains("Vanilla Style Music Expanded")) && needs.Any(t => t.Contains("Workshop item 1000000003"))
            && !needs.Any(t => t.Contains("compatibility patch")), "compatibility patch dropped; the music pack and the bare id kept", string.Join(" | ", needs));
        c.That(r.Findings.Count(f => f.Kind == "log-said") == 1, "the log line kept");
    }

    static ScanResult Result(params Finding[] findings) => new()
    {
        Mods = [.. findings.SelectMany(f => f.Mods).Distinct().Select((m, i) => M(m, i + 1))], Findings = [.. findings],
        LoadOrder = new OrderAdvice(),
    };

    static Finding Delete(string deleter, string other, string type, string name, bool again) => new()
    {
        Id = $"del:{deleter}:{other}:{name}", Category = Category.DeletedAndEdited, Importance = Importance.Gameplay, Kind = "deleted-and-edited",
        Mods = again ? [deleter, other] : [other, deleter], RecordType = type, RecordName = name,
        Text = again ? $"{deleter} deletes the {type} {name}, but {other} loads later and makes it again with only its own values: everything else is lost."
            : $"{deleter} deletes the {type} {name}, which {other} changes. {deleter} loads last, so the record is gone.",
    };

    /// <summary>One missing file: its kind from its name and field, where it should be by its note, gameplay when it is a model or collision file.</summary>
    static Finding OneFile(string mod, string file, string field, string note = "the file is not in that mod's folder")
    {
        bool heavy = field.Contains("mesh") || field.Contains("collision") || file.EndsWith(".mesh");
        return new()
        {
            Id = $"assets:{mod}", Category = Category.CantLoad, Importance = heavy ? Importance.Gameplay : Importance.Cosmetic, Kind = "missing-files",
            Title = $"{mod}: 1 missing file", Text = "...", Mods = [mod], Count = 1, Items = [new Item { Name = "R", Field = field, File = file, Note = note }],
        };
    }

    static readonly string Old = "MeitouClient will not run Old's code: built for Meitou >=0.28.0 <0.30.0; this is 0.35.0.";

    static void Verdicts(Checks c)
    {
        var fine = PlainSummary.Of(Result(Simple(Category.SameValue, "same-value", Importance.Gameplay, "A", "B"),
            Simple(Category.RealConflict, "field", Importance.Balance, "A", "B")));
        c.That(fine is { Verdict: Verdict.Fine, Headline: "Your mods look fine to play." } && fine.Fix.Count == 0 && fine.Look.Count == 0, "fine", fine.Headline);
        c.That(fine.Reason == "Nothing found stops your game from working. The notes below are harmless.", "fine: its reason", fine.Reason);
        c.That(PlainSummary.Of(Result()).Reason == "Nothing was found.", "nothing at all");

        var look = PlainSummary.Of(Result(PutsBack("Fixes", ["A", "B"], 1), PutsBack("Fixes", ["A"], 2), Simple(Category.ListConflict, "list-entry", Importance.Gameplay, "C", "D")));
        c.That(look is { Verdict: Verdict.WorthALook, Headline: "Your mods should work, but 2 things are worth a look." }, "worth a look", look.Headline);
        c.That(look.Reason == "1 mod undoes other mods' changes. 1 set of mods changes the same things.", "worth a look: plain counts per kind", look.Reason);
        c.That(look.Look[0].Mod == "Fixes" && look.Look[0].What.StartsWith("Fixes puts 2 things back the way the original game has them", StringComparison.Ordinal)
            && look.Look[0].Do == "Nothing needed if you want what Fixes puts back. If you prefer the other mods' changes, put Fixes higher in the launcher, above them.",
            "put back: one point per mod, first", look.Look[0].What);
        c.That(look.Look[1].What == "C and D both change the same town, and D's version is used." && look.Look[1].Do == "Nothing needed if you like D's version. If you prefer C's, put it below D in the launcher.",
            "a conflict: who, what, whose version", look.Look[1].What + " / " + look.Look[1].Do);

        // The new severity: only these three kinds (and the other can't-load kinds that stop a mod) are problems.
        var fix = PlainSummary.Of(Result(Can("code-version", "Old", text: Old), LogSaid("Rotation", "\"Music\" is not enabled"),
            OneFile("Camping", "mods/Camping/tent.xml", "xml collision"), OneFile("FASTR", "data/water.dds", "turbulence map", "no such file in the game or any enabled mod"),
            Delete("Remover", "Patch", "town", "Ark", true), PutsBack("Fixes", ["A"], 1)));
        c.That(fix is { Verdict: Verdict.NeedsFixing, Headline: "3 problems need fixing before you play." } && fix.Fix.Count == 3 && fix.Look.Count == 3, "needs fixing: 3 problems",
            fix.Headline + " " + fix.Look.Count);
        c.That(fix.Reason == "1 mod will not work. 1 mod is missing something it needs. 1 mod has a missing file.", "needs fixing: plain counts per kind", fix.Reason);
        c.That(fix.Look.Any(p => p.Mod == "FASTR") && fix.Look.Any(p => p.Mod == "Remover and Patch"), "a missing picture and a deletion are worth a look, not problems");

        var cosmetic = PlainSummary.Of(Result(OneFile("FASTR", "data/water.dds", "turbulence map", "no such file in the game or any enabled mod"), Delete("Changer", "Dialogue Mod", "dialogue line", "line \"No thanks\"", false)));
        c.That(cosmetic is { Verdict: Verdict.WorthALook, Headline: "Your mods should work, but 2 things are worth a look." }, "only a missing picture and a deletion: worth a look", cosmetic.Headline);
        c.That(cosmetic.Reason == "1 mod removes something another mod changes. 1 mod has a missing picture or similar file.", "its counts", cosmetic.Reason);

        var model = PlainSummary.Of(Result(OneFile("Houses", "mods/Houses/hut.mesh", "mesh")));
        c.That(model.Verdict == Verdict.NeedsFixing && model.Headline == "1 problem needs fixing before you play." && model.Reason == "1 mod has a missing file.", "a missing model is a problem", model.Reason);
        var standIn = Missing("Pack", 95, 5);
        standIn.StandIn = true;
        c.That(PlainSummary.Of(Result(standIn)).Verdict == Verdict.Fine, "missing models that are stand-ins are not");
        var one = PlainSummary.Of(Result(Can("missing-mod", "Gone")));
        c.That(one.Headline == "1 problem needs fixing before you play." && one.Reason == "1 mod will not work.", "one problem", one.Reason);
        var cancelled = Result(Can("missing-mod", "Gone"));
        cancelled.Cancelled = true;
        c.That(PlainSummary.Of(cancelled).Reason.StartsWith("The scan was stopped before the end", StringComparison.Ordinal), "a cancelled scan says so");
    }

    static void Templates(Checks c)
    {
        void Is(Finding f, string what, string todo)
        {
            var p = PlainSummary.FixPoint(f);
            c.That(p.What == what && p.Do == todo, $"template {f.Kind}", $"{p.What} / {p.Do}");
            c.That(p.Short.Length > 0 && p.Title.StartsWith(f.Mods[0], StringComparison.Ordinal), $"template {f.Kind}: a short action and a title", p.Short + " / " + p.Title);
        }
        Is(Can("code-version", "Old", text: Old), "It was made for an older MeitouClient, so the game does not run it.", "Look for an update, or turn it off.");
        Is(Can("code-version", "New", text: "MeitouClient will not run New's code: built for Meitou >=0.40.0; this is 0.35.0."),
            "It was made for a newer MeitouClient, so the game does not run it.", "Update MeitouClient, or turn it off until you do.");
        Is(Can("requirement-missing", "Child", title: "Child needs Parent Mod"), "It needs Parent Mod, which is not installed.",
            "Subscribe to Parent Mod on the Workshop and enable it, or turn this mod off.");
        Is(Can("requirement-off", "Child", title: "Child needs Parent Mod"), "It needs Parent Mod, which is turned off.", "Turn Parent Mod on in the launcher, above this mod.");
        Is(Can("requirement-later", "Child", mods: ["Child", "Parent Mod"]), "It needs Parent Mod, but Parent Mod loads after it.", "Put Parent Mod above it in the launcher.");
        Is(Can("missing-mod", "Gone"), "It is turned on in the launcher but is not installed.", "Subscribe to it again on the Workshop, or turn it off in the launcher.");
        Is(Can("plugin", "Kenshi Plugin", advice: "Use the MeitouClient port \"Better Plugin\" by someone (Steam Workshop 1) instead, and turn Kenshi Plugin off."),
            "It needs RE_Kenshi, which MeitouClient does not run.", "Use \"Better Plugin\" from the Workshop instead, and turn it off.");
        Is(Can("same-file-twice", "One", mods: ["One", "Two"]), "The same mod is turned on twice under different names.", "Keep one of One and Two turned on and turn the others off.");
        Is(Can("something-new", "Odd"), "Something in it may not work.", "See its card in the full report for what to do.");

        // The code-version point says what it is once, and the action once (no repeated phrase).
        var code = PlainSummary.FixPoint(Can("code-version", "Old", text: Old));
        c.That(Regex.Matches(code.What + " " + code.Do, "older MeitouClient").Count == 1, "the code-version point does not repeat itself", code.What + " " + code.Do);

        // Missing files: each item names its own file and kind.
        string Line(params Finding[] f) => PlainSummary.Of(Result(f)) is var s && s.Fix.Concat(s.Look).Single() is var p ? $"{p.Mod}: {p.What} {p.Do}" : "";
        c.That(Line(OneFile("Advanced Camping", "mods/Advanced Camping/Exterior_TRIGGER.xml", "xml collision")) ==
            "Advanced Camping: Its collision file \"Exterior_TRIGGER.xml\" is missing from its folder, so an object may not work. "
            + "Unsubscribe and subscribe again to get a fresh copy; if the collision file is still missing, tell its author.", "template missing collision file",
            Line(OneFile("Advanced Camping", "mods/Advanced Camping/Exterior_TRIGGER.xml", "xml collision")));
        string game = "no such file in the game or any enabled mod";
        c.That(Line(OneFile("FASTR", "./data/water - Flowing.dds", "turbulence map", game)) ==
            "FASTR: Its picture file \"water - Flowing.dds\" is in neither the game nor your mods, so something may look wrong. "
            + "Have Steam verify the game's files (Properties, Installed Files, Verify); if that does not help, tell its author.", "template missing picture",
            Line(OneFile("FASTR", "./data/water - Flowing.dds", "turbulence map", game)));
        // The same kind of file in two mods: said once.
        string both = Line(OneFile("FASTR", "./data/water.dds", "turbulence map", game), OneFile("yundao_hair_conversion", @".\data\hair\Head_LO.dds", "head texture", game));
        c.That(both == "FASTR and yundao_hair_conversion: Each is missing 1 picture file that is in neither the game nor your mods (\"water.dds\" and \"Head_LO.dds\"), "
            + "so some things may look wrong. Have Steam verify the game's files (Properties, Installed Files, Verify); if that does not help, tell the mods' authors.",
            "the same kind of missing file in two mods, in one line", both);
        var two = PlainSummary.Of(Result(OneFile("FASTR", "./data/water.dds", "turbulence map", game), OneFile("yundao", "x/Head.dds", "head texture", game)));
        c.That(two.Headline == "Your mods should work, but 2 things are worth a look." && two.Look.Count == 1 && two.Reason == "2 mods have missing pictures or similar files.",
            "a merged line still counts both mods", two.Headline + " / " + two.Reason);
        // Different kinds of file are not merged.
        var apart = PlainSummary.Of(Result(OneFile("A", "a.dds", "icon", game), OneFile("B", "b.mesh", "mesh", game)));
        c.That(apart.Fix.Count == 1 && apart.Look.Count == 1, "a model and a picture stay two items");
        var many = Missing("Many", 0, 3);
        many.Importance = Importance.Cosmetic;
        c.That(Line(many) == "Many: 3 files it uses (3 pictures) are missing from its folder, so some things may look wrong. "
            + "Unsubscribe and subscribe again to get a fresh copy; if the picture files are still missing, tell its author.", "template several own files", Line(many));
        var oneMod = Missing("Needs One", 2, 0);
        foreach (var i in oneMod.Items!) i.Note = "it is in the mod \"Big Pack\", which is not installed";
        c.That(Line(oneMod) == "Needs One: 2 files it uses (2 models) are in Big Pack, which you do not have, so some objects may not work. "
            + "Subscribe to Big Pack on the Workshop and enable it, or turn this mod off.", "template files of one absent mod", Line(oneMod));
        var off = Missing("Uses Off", 2, 0);
        foreach (var i in off.Items!) i.Note = "it is in the mod \"Off Mod\", which is turned off";
        c.That(Line(off) == "Uses Off: 2 files it uses (2 models) are in Off Mod, which is turned off, so some objects may not work. Turn Off Mod on in the launcher.",
            "template files of a mod turned off", Line(off));
        c.That(Line(Missing("Needs Files", 3, 0)) == "Needs Files: 3 files it uses (3 models) belong to mods you do not have, most of them to Gone 0, so some objects may not work. "
            + "Subscribe to the mods it needs (the card in the full report lists them), or turn this mod off.", "template files of several absent mods", Line(Missing("Needs Files", 3, 0)));

        // Log lines, one per mod; deletions, one per pair of mods, worth a look, with "small effect" for a single thing or dialogue lines.
        var s = PlainSummary.Of(Result(
            LogSaid("Rotation", "\"Vanilla Style Music Expanded\" is not enabled: it holds the songs this mod plays."),
            LogSaid("Rotation", "the songs were not found after 2 minutes"),
            Delete("Remover", "Patch", "town", "Ark", true), Delete("Remover", "Patch", "town", "Tower", true),
            Delete("Dialogue Mod", "Changer", "dialogue line", "line \"No thanks\"", false)));
        var log = s.Fix.Single(p => p.Mod == "Rotation");
        c.That(log.What == "Last time you played, the game said it needs \"Vanilla Style Music Expanded\", which it could not find."
            && log.Do == "Subscribe to \"Vanilla Style Music Expanded\" on the Workshop and enable it, or turn this mod off.", "template log-said, one per mod", log.What);
        var three = PlainSummary.Of(Result(new Finding { Category = Category.DeletedAndEdited, Importance = Importance.Gameplay, Kind = "deleted-and-edited",
            Mods = ["Remover", "Middle", "Patch"], RecordType = "town", RecordName = "Ark",
            Text = "Remover deletes the town Ark, but Patch loads later and makes it again with only its own values: everything else is lost." })).Look.Single();
        c.That(three.Mod == "Remover and Patch" && three.What == "Remover removes the town \"Ark\", and Patch, which loads later, brings back only part of it. Only this one town is affected, a small effect.",
            "template deleted: only the mod that makes it again is named", three.Mod + " / " + three.What);
        var two2 = s.Look.Single(p => p.Mod == "Remover and Patch");
        c.That(two2.What == "Remover removes 2 things that Patch, which loads later, brings back only in part (for example the town \"Ark\")."
            && two2.Do == "Turn off Remover or Patch, or look for a version of one made to work with the other.", "template deleted (made again), one per pair", two2.What + " / " + two2.Do);
        var line = s.Look.Single(p => p.Mod == "Dialogue Mod and Changer");
        c.That(line.What == "Dialogue Mod removes the dialogue line \"No thanks\", so Changer's change to it does nothing. Only one dialogue line is affected, a small effect.", "template deleted (gone), small effect", line.What);
        c.That(s.Fix.Count == 1 && s.Look.Count == 2 && s.Headline == "1 problem needs fixing before you play.", "deletions are worth a look", s.Headline);
    }

    /// <summary>The sentences of a summary's points (split at ". " and the end).</summary>
    static IEnumerable<string> Sentences(PlainSummary s) => s.Fix.Concat(s.Look)
        .SelectMany(p => Regex.Split(p.What + " " + p.Do, @"(?<=[.!?])\s+(?=[A-Z""])")).Where(x => x.Length > 0);

    static void Repeats(Checks c)
    {
        // Every kind of point at once: no sentence is said by two different items.
        string game = "no such file in the game or any enabled mod";
        var s = PlainSummary.Of(Result(Can("code-version", "Old", text: Old), Can("code-version", "Old2", text: Old.Replace("Old's", "Old2's")),
            Can("missing-mod", "Gone"), Can("missing-mod", "Gone2"), Can("requirement-missing", "Child", title: "Child needs Parent"),
            LogSaid("Rotation", "\"Music\" is not enabled"), LogSaid("Rotation2", "\"Songs\" is not enabled"),
            OneFile("Camping", "mods/Camping/tent.xml", "xml collision"), OneFile("Houses", "mods/Houses/hut.mesh", "mesh"),
            OneFile("FASTR", "data/water.dds", "turbulence map", game), OneFile("yundao", "x/Head.dds", "head texture", game), OneFile("Icons", "mods/Icons/i.png", "icon"),
            Delete("Remover", "Patch", "town", "Ark", true), Delete("Dialogue Mod", "Changer", "dialogue line", "line \"No\"", false), Delete("Cage", "Buildings", "research", "Prison", true),
            PutsBack("Fixes", ["A"], 1), PutsBack("Other Fixes", ["B"], 2),
            Simple(Category.ListConflict, "list-entry", Importance.Gameplay, "C", "D"), Simple(Category.ListConflict, "list-entry", Importance.Gameplay, "E", "F")));
        var dup = Sentences(s).GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        c.That(dup.Count == 0, "no two items share a sentence", string.Join(" | ", dup) + "\n" + s.Text());
        c.That(s.Fix.Count(p => p.Mod == "Old and Old2") == 1 && s.Fix.Count(p => p.Mod == "Gone and Gone2") == 1, "the same problem in two mods is one line");
        var merged = s.Fix.Single(p => p.Mod == "Old and Old2");
        c.That(merged.What == "Each was made for an older MeitouClient, so the game runs none of them." && merged.Do == "Look for an update of each, or turn them off.",
            "the merged code-version line", merged.What + " / " + merged.Do);
        c.That(s.Headline == "9 problems need fixing before you play.", "a merged line counts each mod", s.Headline);
        c.That(s.Reason == "2 mods will not work. 2 mods are missing something they need. 2 mods have missing files.".Replace("2 mods will not work", "4 mods will not work")
            .Replace("2 mods are missing something they need", "3 mods are missing something they need"), "its counts", s.Reason);
        // Each "fix these" title and short action fits the game page's one line idea: no sentence, short.
        foreach (var p in s.Fix.Concat(s.Look)) c.That(p.Short.Length is > 0 and <= 40 && !p.Short.EndsWith('.'), "a short action, not a sentence", p.Short);
    }
    static void Caps(Checks c)
    {
        var many = Enumerable.Range(0, 13).Select(i => Can("requirement-missing", $"Gone {i:00}", title: $"Gone {i:00} needs Base {i:00}")).ToArray();
        var s = PlainSummary.Of(Result(many));
        c.That(s.Fix.Count == PlainSummary.FixMax && s.FixMore == 3 && s.Headline == "13 problems need fixing before you play.", "10 listed, 3 more", $"{s.Fix.Count} {s.FixMore}");
        c.That(s.Text().Contains("And 3 more: see the full list."), "the text says how many more");
        c.That(s.Fix.Count == PlainSummary.FixMax, "the HTML and text summary keep 10");
        var looks = Enumerable.Range(0, 8).Select(i => Simple(Category.RealConflict, "field", Importance.Gameplay, $"A{i}", $"B{i}")).ToArray();
        var l = PlainSummary.Of(Result(looks));
        c.That(l.Look.Count == PlainSummary.LookMax && l.LookMore == 3 && l.Headline == "Your mods should work, but 8 things are worth a look.", "5 listed, 3 more");
        var shown = new Snapshot(Result([.. many, .. looks]));
        string all = string.Join(" ", shown.PlainPages.SelectMany(p => p.Lines));
        c.That(all.Contains("5. Gone 04") && !all.Contains("Gone 05") && all.Contains("And 8 more: see the report."), "the game page lists 5 and counts the rest", all);
    }

    static readonly Regex Jargon = new(@"\b(record|records|field|fields|override|overrides|overridden|patch record|plugin|plugins|hash)\b", RegexOptions.IgnoreCase);

    static void IgnoreAndJargon(Checks c)
    {
        var mods = Mods();
        var findings = Grouping.Apply([.. Shape(), Missing("Animation Pack", 95, 5), Simple(Category.SameValue, "same-value", Importance.Gameplay, "A", "B"),
            Simple(Category.SameValue, "same-value", Importance.Gameplay, "C", "D"), Simple(Category.Expected, "patch", Importance.Gameplay, "E", "F"),
            Simple(Category.Notice, "described-need", Importance.Gameplay, "G")], mods);
        var result = new ScanResult { Mods = mods, Findings = [.. Scan.Sorted(findings)], LoadOrder = new OrderAdvice() };
        var s = PlainSummary.Of(result);
        int Cards(Bucket b) => result.Findings.Count(f => PlainSummary.BucketOf(f) == b);
        c.That(s.Ignore.Contains("2 notes are only about mods that make the same change. Nothing is lost."), "same values counted", string.Join(" | ", s.Ignore));
        c.That(s.Ignore.Contains("1 note is about mods that are meant to work together, one made for the other."), "meant to work together counted");
        c.That(s.Ignore.Contains($"{Cards(Bucket.Code)} notes are about settings that MeitouBetterBuilding and MeitouPathfinding change on purpose when the game starts. That is what they are made for."),
            "the code mods named", string.Join(" | ", s.Ignore));
        c.That(s.Ignore.Contains("100 missing files in Animation Pack are stand-ins for mods you do not have. Nothing to do."), "stand-ins counted");
        c.That(s.Ignore.Contains($"{Cards(Bucket.Other)} notes are smaller differences between mods (numbers, names or looks) or hints that may be wrong."), "the rest counted");
        int all = Enum.GetValues<Bucket>().Sum(Cards);
        c.That(all == result.Findings.Count, "every card is in exactly one part of the summary", $"{all} / {result.Findings.Count}");
        c.That(s.LoadOrder == "Your load order is fine.", "load order fine");
        c.That(PlainSummary.OrderLine(new OrderAdvice { Moves = [new OrderMove { Mod = "A" }, new OrderMove { Mod = "B" }] }) == "Moving 2 mods would help: see Load order. Nothing is moved for you.",
            "load order moves");
        c.That(PlainSummary.OrderLine(null).Contains("scan again"), "no advice in an old result");

        // No jargon: the summary's own words (the mods' and things' names aside).
        var everything = Result(Can("missing-mod", "M1"), Can("code-version", "M2", text: "built for Meitou >=0.28.0 <0.30.0; this is 0.35.0"), Can("plugin", "M3"),
            Can("requirement-missing", "M4", title: "M4 needs M5"), Can("requirement-off", "M6", title: "M6 needs M7"), Can("requirement-later", "M8", mods: ["M8", "M9"]),
            Can("empty-mod", "M10"), Can("damaged-file", "M11"), Can("code-refused", "M12"), Can("code-dll-missing", "M13"), Can("built-in", "M14"), Can("two-copies", "M15"),
            Missing("M16", 0, 1), Missing("M17", 3, 0), LogSaid("M18", "\"Thing\" is not enabled"), PutsBack("M19", ["M20"], 1),
            Simple(Category.ListConflict, "list-entry", Importance.Gameplay, "M21", "M22"), Simple(Category.DeletedAndEdited, "deleted-and-edited", Importance.Gameplay, "M23", "M24"));
        var texts = new List<string> { PlainSummary.Of(everything).Text(), PlainSummary.Of(result).Text() };
        foreach (string text in texts)
        {
            string plain = Regex.Replace(text, @"\b(M\d+|Rec \d+|Unit \d+|Race \d+)\b", "");
            var bad = Jargon.Matches(plain).Select(m => m.Value).Distinct().ToList();
            c.That(bad.Count == 0, "no jargon in the summary", string.Join(", ", bad) + "\n" + text);
        }
    }

    static void Placement(Checks c)
    {
        using var g = new Fake();
        g.Mod("Mod A", [Int(FoodStore, "storage size width", 4)]);
        g.Mod("Mod B", [Int(FoodStore, "storage size width", 8)]);
        g.Enable("Mod A", "Mod B", "Gone");
        var r = g.Scan();
        string folder = Path.Combine(g.Library, "report");
        string html = File.ReadAllText(Report.Write(r, folder));
        string json = File.ReadAllText(Path.Combine(folder, Report.JsonFile));
        var s = PlainSummary.Of(r);
        c.That(s.Headline == "1 problem needs fixing before you play.", "the scan's verdict", s.Headline);
        c.That(html.IndexOf("id=\"summary\"", StringComparison.Ordinal) is > 0 and var at && at < html.IndexOf("class=\"limits\"", StringComparison.Ordinal)
            && at < html.IndexOf("class=\"bar\"", StringComparison.Ordinal), "the summary box comes first in the page");
        c.That(html.Contains(s.Headline) && html.Contains("\"sum\":"), "the page carries the summary");
        c.That(html.Contains("@media print") && html.Contains("prefers-color-scheme: dark"), "prints, and has a dark mode");
        var back = Report.Read(Path.Combine(folder, Report.JsonFile))!;
        c.That(back.Summary?.Headline == s.Headline && json.Contains("\"headline\""), "the JSON keeps the summary");
        c.That(Report.Summary(r).StartsWith("SUMMARY\n" + s.Headline, StringComparison.Ordinal) && Report.Summary(r).Contains("COUNTS"), "the text output starts with it",
            Report.Summary(r));
        c.That(!Directory.EnumerateFiles(folder).Any(f => f.EndsWith(".txt", StringComparison.Ordinal)), "no new text file in the report folder");

        var rows = new List<(string Prop, string SubGroup)>();
        foreach (var p in typeof(Page).GetProperties())
            if (p.GetCustomAttribute<SettingAttribute>() is { } a && a.SubGroup.Length > 0) rows.Add((p.Name, a.SubGroup));
        c.That(rows.Count > 0 && rows[0].SubGroup == "Summary" && rows[0].Prop == "PlainAt", "the game page's first group is the summary", rows.FirstOrDefault().ToString());
    }

    static void PageRows(Checks c)
    {
        string longName = "Economy and Food Rebalance with More Regional Pricing and Extras and Even More";
        var findings = new List<Finding> { Can("missing-mod", longName), Can("code-version", "Supercalifragilisticexpialidocious_Unbroken_Mod_Name_Too", text: "built for Meitou >=0.28.0 <0.30.0; this is 0.35.0") };
        findings.AddRange(Enumerable.Range(0, 12).Select(i => Can("requirement-missing", $"{longName} {i}", title: $"{longName} {i} needs Base {i}")));
        findings.AddRange(Enumerable.Range(0, 7).Select(i => Simple(Category.ListConflict, "list-entry", Importance.Gameplay, $"Long Named Mod A{i}", $"Long Named Mod B{i}")));
        findings.AddRange([Simple(Category.SameValue, "same-value", Importance.Gameplay, "A", "B"), Simple(Category.Expected, "patch", Importance.Gameplay, "E", "F")]);
        var shown = new Snapshot(Result([.. findings]));
        var pages = shown.PlainPages;
        var lines = pages.SelectMany(p => p.Lines).ToList();
        c.That(lines.All(l => l.Length <= Lines.Max), "every summary row is at most 30 characters", lines.MaxBy(l => l.Length));
        c.That(pages.All(p => p.Lines.Count <= Snapshot.DetailRows), "at most one page of rows each", string.Join(",", pages.Select(p => p.Lines.Count)));
        c.That(pages.Count == 3 && pages[0].Position == "Summary page 1 of 3", "three pages, with Previous and Next", pages.Count + " " + pages[0].Position);
        var s = shown.Plain;
        c.That(pages[0].Lines[0] == Lines.Wrap(s.Headline)[0] && string.Concat(pages[0].Lines).Replace(" ", "").Contains(s.LoadOrder.Replace(" ", "")),
            "page 1: the verdict first, then the counts and the load order");
        c.That(s.Counts.All(l => string.Concat(pages[0].Lines).Replace(" ", "").Contains(l.Replace(" ", ""))), "page 1 has the counts");
        c.That(pages[1].Lines[0] == "FIX THESE" && pages[1].Lines.Count(l => Regex.IsMatch(l, @"^\d+\. ")) is > 0 and <= PlainSummary.PageMax
            && pages[1].Lines.Any(l => l.StartsWith("And ", StringComparison.Ordinal) && l.Contains("more")), "page 2: at most 5 problems, then how many more", string.Join("\n", pages[1].Lines));
        c.That(!string.Concat(pages[1].Lines).Contains("Workshop"), "page 2: one short action each, not the long wording");
        c.That(pages[2].Lines[0] == "WORTH A LOOK" && pages[2].Lines.Contains("YOU CAN IGNORE") && pages[2].Lines.Any(l => l.StartsWith("Same change: ", StringComparison.Ordinal)),
            "page 3: worth a look titles and the ignore counts", string.Join("\n", pages[2].Lines));
        c.That(pages[2].Lines.Count(l => Regex.IsMatch(l, @"^\d+\. ")) <= PlainSummary.PageMax, "page 3: at most 5 titles");
        c.That(!string.Concat(pages[2].Lines).Contains("Nothing needed"), "page 3: titles only");

        // Fewer pages when there is less to say, never more than three.
        c.That(new Snapshot(Result()).PlainPages is [{ Position: "Summary" }], "nothing found: one page");
        var lookOnly = new Snapshot(Result(PutsBack("Fixes", ["A"], 1)));
        c.That(lookOnly.PlainPages.Count == 2 && lookOnly.PlainPages[1].Lines[0] == "WORTH A LOOK", "nothing to fix: no fix page", lookOnly.PlainPages.Count.ToString());
        var huge = new Snapshot(Result([.. Enumerable.Range(0, 40).Select(i => Can("missing-mod", $"A very long mod name number {i} with words")),
            .. Enumerable.Range(0, 40).Select(i => Simple(Category.ListConflict, "list-entry", Importance.Gameplay, $"A very long mod name {i}", $"Another long mod name {i}"))]));
        c.That(huge.PlainPages.Count <= 3 && huge.PlainPages.All(p => p.Lines.Count <= Snapshot.DetailRows && p.Lines.All(l => l.Length <= Lines.Max)), "many points: still three pages that fit");
    }

    static void StandInCap(Checks c)
    {
        var pack = Missing("Animation Pack", 95, 5);
        pack.StandIn = true;
        var small = Missing("Small Pack", 20, 0);
        small.StandIn = true;
        var r = Result(pack, small);
        string html = Report.Html(r);
        string data = html[html.IndexOf("\"sum\":", StringComparison.Ordinal)..];
        c.That(Regex.Matches(html, @"m\d+\.mesh").Count == Report.StandInShown + 20, "a stand-ins card lists only its first 30 files", Regex.Matches(html, @"m\d+\.mesh").Count.ToString());
        c.That(html.Contains("\"im\":100") && html.Contains("and ${f.im - f.it.length} more"), "and says how many more");
        c.That(html.Contains("\"g\":100"), "the full count stays");
        var s = PlainSummary.Of(r);
        c.That(s.Ignore.Any(l => l.StartsWith("120 missing files in Animation Pack and Small Pack", StringComparison.Ordinal)), "the summary's totals stay", string.Join(" | ", s.Ignore));
        var real = Missing("Own Mod", 0, 40);
        c.That(Regex.Matches(Report.Html(Result(real)), @"o\d+\.png").Count == 40, "a card that is not a stand-in keeps every file");
        string folder = Path.Combine(Path.GetTempPath(), "df-cap-" + Environment.ProcessId);
        Report.Write(r, folder);
        var back = Report.Read(Path.Combine(folder, Report.JsonFile))!;
        c.That(back.Findings.Single(f => f.Mods[0] == "Animation Pack").Items!.Count == 100, "the JSON keeps every file");
        Directory.Delete(folder, true);
        _ = data;
    }

    static OrderAdvice Rules(params (string Before, string After, string Source)[] rules) =>
        new() { Rules = [.. rules.Select(r => new OrderRule { Before = r.Before, After = r.After, Source = r.Source, Reason = "x" })] };

    static void PatchLine(Checks c)
    {
        var list = ListEntry("LivingWorld", "New Weapons Dissemination Mod", "character", "weapons", 1);
        var field = Field("LivingWorld", "New Weapons Dissemination Mod", "character", "wages", 2);
        var other = Field("LivingWorld", "Trade Prices", "character", "wages", 3);
        var r = new ScanResult
        {
            Mods = [M("LivingWorld", 1), M("New Weapons Dissemination Mod", 2), M("NWDM LW Patch", 3), M("Trade Prices", 4)],
            Findings = [list, field, other],
            LoadOrder = Rules(("LivingWorld", "NWDM LW Patch", "requirement, creator, patch-name"), ("New Weapons Dissemination Mod", "NWDM LW Patch", "requirement")),
        };
        Grouping.MarkPatches(r);
        c.That(list.Patch == "NWDM LW Patch" && field.Patch == "NWDM LW Patch", "a patch for the pair is named on its list and field cards", list.Patch + " / " + field.Patch);
        c.That(other.Patch is null, "not on a pair the patch is not for");
        c.That(r.Findings.Count == 3, "the finding is not hidden");
        string html = Report.Html(r);
        c.That(html.Contains("\"pt\":\"NWDM LW Patch\"") && html.Contains("A patch for this pair is installed: ${esc(f.pt)}."), "the HTML card says it");
        var shown = new Snapshot(r);
        string all = string.Concat(shown.Conflicts.SelectMany(p => p.Lines)).Replace(" ", "");
        c.That(all.Contains("Apatchforthispairisinstalled:NWDMLWPatch."), "the game's card says it", all);
        c.That(PlainSummary.Of(r).Look.Any(p => p.What.Contains("A patch for them is installed: NWDM LW Patch.")), "the summary says it too");

        // A requirement alone is not a patch; a patch that is not enabled is not installed; a patch named for one mod only does not cover the pair.
        r.LoadOrder = Rules(("LivingWorld", "NWDM LW Patch", "requirement"), ("New Weapons Dissemination Mod", "NWDM LW Patch", "requirement"));
        Grouping.MarkPatches(r);
        c.That(list.Patch is null, "two requirements alone: no patch line");
        r.LoadOrder = Rules(("LivingWorld", "Absent Patch", "patch-name"), ("New Weapons Dissemination Mod", "Absent Patch", "patch-name"));
        Grouping.MarkPatches(r);
        c.That(list.Patch is null, "a patch that is not installed: no line");
        r.LoadOrder = Rules(("LivingWorld", "NWDM LW Patch", "patch-name"));
        Grouping.MarkPatches(r);
        c.That(list.Patch is null, "a patch for only one of the pair: no line");
        // A scan marks it; an older report gets it when loaded.
        var old = new ScanResult { Format = 4, Mods = r.Mods, Findings = [ListEntry("LivingWorld", "New Weapons Dissemination Mod", "character", "weapons", 5)],
            LoadOrder = Rules(("LivingWorld", "NWDM LW Patch", "patch-name"), ("New Weapons Dissemination Mod", "NWDM LW Patch", "requirement")) };
        c.That(Report.Upgrade(old).Findings.Single().Patch == "NWDM LW Patch", "a 2.2.0 report gets the line when read");
    }
}
