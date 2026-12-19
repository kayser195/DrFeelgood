using DrFeelgood;
using DrFeelgood.Core;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;
using static CoreTests.Fake;

namespace CoreTests;

/// <summary>
/// Grouping of repeated findings (<see cref="Grouping"/>), the old-copy rule for code-mod overrides, and the report's smaller page data.
/// </summary>
static class GroupTests
{
    public static readonly (string Name, Action<Checks> Run)[] All =
    [
        ("groups: a code mod's change of one field on 4+ records is one 'changes by code mods' finding", CodeGroup),
        ("groups: a lone code-mod override is a change by code mods (not a real conflict), worded by what it means", CodeSingles),
        ("groups: per code mod and field, whatever the other mods", CodeKeys),
        ("groups: an old copy of another mod's record is expected (maker not enabled, or loading later)", OldCopies),
        ("groups: code mods' changes seen in the running game are grouped end to end", CodeLive),
        ("groups: same values are one finding per set of mods, counted as their records", SameValues),
        ("groups: expected findings are one per mods, winner and kind", Expected),
        ("report: each advice once, no finding ids, no absolute paths, group lists as data", PageData),
        ("report: same value and expected are hidden by default, code-mod groups shown", DefaultView),
        ("page: the report's order in the top conflicts, no by-design groups; the counts count groups", PageRanks),
        ("report: a result from the first version is shown grouped (the cache at the next start)", Upgrade),
    ];

    static ScannedMod M(string name, int order, params string[] requires) => new() { Name = name, Order = order, Requires = [.. requires] };

    /// <summary>A code-mod override as CodeEdits makes it.</summary>
    static Finding Override(string code, string other, string field, string record, string name = "Rec") => new()
    {
        Category = Category.RealConflict, Importance = Importance.Balance, Kind = "code-override", Title = $"{name}: {field} (changed by code)",
        Text = $"{other} sets {name}'s {field} to 3, but the code mod {code} changes it to 30 when the game starts.",
        Advice = "If you want it, check the settings for an option that turns this change off.",
        Mods = [other, code], Record = record, RecordName = name, RecordType = "race", Field = field,
        Values = [new(other, 1, "3"), new(code, 9, "30")], Winner = code, Overridden = [other],
    };

    static readonly List<ScannedMod> Mods = [M("Holder", 1), M("Other", 2), M("Maker", 3), M("Early", 0), M("Pathing", 9), M("Building", 10)];

    static void CodeGroup(Checks c)
    {
        var findings = Enumerable.Range(0, 6).Select(i => Override("Pathing", "Holder", "pathfind radius", $"{i}-Gone.mod", $"Race {i}")).ToList();
        var r = Grouping.Apply(findings, Mods);
        c.That(r.Count == 1 && r[0] is { Category: Category.CodeChanges, Grouped: 6, Kind: "code-changes" }, "one group of 6", string.Join(" | ", r.Select(f => f.Category + " " + f.Title)));
        var g = r[0];
        c.That(g.Text.StartsWith("Pathing changes pathfind radius on 6 race records over Holder's values (all of them are old copies", StringComparison.Ordinal),
            "the plain sentence with the old copies", g.Text);
        c.That(g.Text.Contains("This is what Pathing does") && !g.Advice.Contains("settings"), "what it means, not a settings hint", g.Advice);
        c.That(g.Items!.Count == 6 && g.Items.All(i => i.Values!.Count == 2 && i.Note!.StartsWith("old copy")), "the records listed with both values");
    }

    static void CodeSingles(Checks c)
    {
        var r = Grouping.Apply([Override("Pathing", "Holder", "pathfind radius", "0-Holder.mod")], Mods);
        c.That(r.Count == 1 && r[0] is { Category: Category.CodeChanges, Grouped: 0, Kind: "code-override" }, "a lone one is a single change by code mods",
            string.Join(" | ", r.Select(f => f.Category.ToString())));
        c.That(r[0].Advice.StartsWith("Nothing to do if you want Pathing's change", StringComparison.Ordinal) && !r[0].Advice.Contains("settings"),
            "advice says what it means", r[0].Advice);
        var three = Grouping.Apply([.. Enumerable.Range(0, 3).Select(i => Override("Pathing", "Holder", "pathfind radius", $"{i}-Holder.mod"))], Mods);
        c.That(three.Count == 1 && three[0] is { Category: Category.CodeChanges, Grouped: 3 }, "three of one field are one group");
        c.That(three.All(f => f.Category != Category.RealConflict), "none is a real conflict");
    }

    static void CodeKeys(Checks c)
    {
        var findings = new List<Finding>();
        for (int i = 0; i < 4; i++)
        {
            findings.Add(Override("Pathing", "Holder", "radius", $"{i}-Holder.mod"));
            findings.Add(Override("Pathing", "Holder", "acceleration", $"{i}-Holder.mod"));
            findings.Add(Override("Building", "Holder", "radius", $"{i}-Holder.mod"));
            findings.Add(Override("Pathing", "Other", "radius", $"{i}-Other.mod"));
        }
        var r = Grouping.Apply(findings, Mods);
        c.That(r.Count == 3 && r.All(f => f.Category == Category.CodeChanges), "three groups: Pathing's radius, Pathing's acceleration, Building's radius",
            string.Join(" | ", r.Select(f => f.Title)));
        var radius = r.Single(f => f.Winner == "Pathing" && f.Field == "radius");
        c.That(radius.Grouped == 8 && radius.Overridden.SequenceEqual(["Holder", "Other"]) && radius.Text.Contains("over the values of Holder and Other"),
            "one code mod's field over two other mods is one group naming both", radius.Text);
        c.That(r.All(f => !f.Text.Contains("old copies")), "own records are not old copies");
    }

    static void OldCopies(Checks c)
    {
        var by = Mods.ToDictionary(m => m.Name);
        string? Why(string record, string holder = "Holder") => Grouping.OldCopy(Override("Pathing", holder, "radius", record), by);
        c.That(Why("5-Gone.mod")?.Contains("not enabled") == true, "a maker that is not enabled: old copy");
        c.That(Why("5-Maker.mod")?.Contains("loads after it") == true, "a maker that loads later: old copy");
        c.That(Why("5-Early.mod") is null, "a maker that loads earlier: not (the copy overrides it on purpose or by mistake)");
        c.That(Why("5-Holder.mod") is null && Why("5-Holder 10.mod") is null && Why("5-Holder - Old House.mod") is null, "the holder's own records, also under older file names");
        c.That(Why("5-gamedata.base") is null && Why("5-rebirth.mod") is null, "core records are not copies");
        var needs = new Dictionary<string, ScannedMod>(by) { ["Holder"] = M("Holder", 1, "Gone") };
        c.That(Grouping.OldCopy(Override("Pathing", "Holder", "radius", "5-Gone.mod"), needs) is null, "a holder that requires the maker: not a copy");

        var r = Grouping.Apply([Override("Pathing", "Holder", "radius", "5-Gone.mod"), Override("Pathing", "Holder", "speed", "6-Holder.mod")], Mods);
        var copy = r.Single(f => f.Field == "radius");
        c.That(copy is { Category: Category.Expected, WouldBe: Category.RealConflict } && copy.Reason!.Contains("Gone") && copy.Text.Contains("This is meant"),
            "a single old-copy override is expected", copy.Category + " " + copy.Text);
        c.That(r.Single(f => f.Field == "speed").Category == Category.CodeChanges, "its own record is a change by code mods");
    }

    static void CodeLive(Checks c)
    {
        // The running game: the code mod changed the width of 5 buildings Data Mod made, and 2 fields of the Hut.
        static List<FcsRecord> Buildings(int width) => [.. Enumerable.Range(1, 5).Select(i =>
            Record($"{i}-Data Mod.mod", $"Shed {i}", FcsRecordType.Building, r => r.Ints["width"] = width, whole: width == 20))];
        using var live = new Fake();
        live.Mod("Data Mod", [.. Buildings(20), Int(Hut, "floors", 2, "Hut")]);
        live.Mod("Code Mod", [.. Buildings(30), Int(Hut, "floors", 3, "Hut")]);
        live.Enable("Data Mod", "Code Mod");
        var running = GameDatabase.Load(LoadOrder.FromInstall(GameInstall.Open(live.Root)));

        using var g = new Fake();
        g.Mod("Data Mod", [.. Buildings(20), Int(Hut, "floors", 2, "Hut")]);
        string code = g.Mod("Code Mod", []);
        File.WriteAllText(Path.Combine(code, "meitou.json"), """{ "id": "code.mod", "apiVersion": 9, "assemblies": ["Code Mod.dll"], "entry": "C.Mod" }""");
        File.WriteAllBytes(Path.Combine(code, "Code Mod.dll"), [0]);
        g.Enable("Data Mod", "Code Mod");
        var r = Scan.Run(new ScanOptions { GameRoot = g.Root, MeitouVersion = "0.33.0", Live = running });
        var group = r.Findings.Where(f => f.Category == Category.CodeChanges && f.Grouped > 0).ToList();
        c.That(group.Count == 1 && group[0].Grouped == 5 && group[0].Field == "width", "the 5 widths are one group",
            string.Join(" | ", r.Findings.Select(f => $"{f.Category} {f.Title}")));
        c.That(r.Findings.Count(f => f.Kind == "code-override" && f.Category == Category.CodeChanges) == 1, "the Hut's floors stays single, as a change by code mods");
        var counts = Report.Counts(r);
        c.That(counts[Category.CodeChanges].Values.Sum() == 6 && counts[Category.RealConflict].Values.Sum() == 0, "counted as their records, none a real conflict");
    }

    static void SameValues(Checks c)
    {
        using var g = new Fake();
        g.Mod("Mod A", [Int(FoodStore, "storage size width", 20), Int(Hut, "floors", 2, "Hut"), Int(Bread, "value", 12, "Bread")]);
        g.Mod("Mod B", [Int(FoodStore, "storage size width", 20), Int(Hut, "floors", 2, "Hut"), Int(Bread, "value", 12, "Bread")]);
        g.Mod("Mod C", [Int(Rope, "value", 7, "Rope")]);
        g.Mod("Mod D", [Int(Rope, "value", 7, "Rope")]);
        g.Enable("Mod A", "Mod B", "Mod C", "Mod D");
        var r = g.Scan();
        var same = r.Findings.Where(f => f.Category == Category.SameValue).ToList();
        c.That(same.Count == 2, "one per pair of mods", string.Join(" | ", same.Select(f => f.Title)));
        var ab = same.FirstOrDefault(f => f.Mods.SequenceEqual(["Mod A", "Mod B"]));
        c.That(ab is { Grouped: 3 } && ab.Text.StartsWith("Mod A and Mod B both set the same values on 3 records", StringComparison.Ordinal) && ab.Items!.Count == 3,
            "A and B: 3 records", ab?.Text);
        c.That(same.Any(f => f.Grouped == 0 && f.Mods.SequenceEqual(["Mod C", "Mod D"])), "a single record stays single");
        c.That(Report.Counts(r)[Category.SameValue].Values.Sum() == 4 && Report.CountText(r, Category.SameValue) == "4 in 1 group", "counted as before",
            Report.CountText(r, Category.SameValue));
    }

    static void Expected(Checks c)
    {
        using var g = new Fake();
        g.Mod("Big Mod", [Int(FoodStore, "storage size width", 4), Int(Hut, "floors", 2, "Hut")]);
        g.Mod("Compat", [Int(FoodStore, "storage size width", 8), Int(Hut, "floors", 3, "Hut")], requires: ["Big Mod.mod"]);
        g.Enable("Big Mod", "Compat");
        var r = g.Scan();
        var f = r.Findings.Where(x => x.Category == Category.Expected).ToList();
        c.That(f.Count == 1 && f[0] is { Grouped: 2, Kind: "patch", WouldBe: Category.RealConflict } && f[0].Title == "Compat adjusts Big Mod on 2 records",
            "one group of 2", string.Join(" | ", f.Select(x => x.Title)));
        c.That(f.Count == 1 && f[0].Text.EndsWith("This is meant: Compat names Big Mod as a mod it builds on.", StringComparison.Ordinal) && f[0].Advice.Length == 0,
            "says why, no advice", f.FirstOrDefault()?.Text);
    }

    /// <summary>A result with many findings sharing advice, groups and paths, written as a report.</summary>
    static (ScanResult Result, string Html, string Json, Fake Game) Written()
    {
        var g = new Fake();
        var mods = new List<string>();
        for (int i = 0; i < 6; i++)
        {
            string name = $"Mod {i}";
            g.Mod(name, [Int(FoodStore, "storage size width", 4 + i), Int(Hut, "floors", 2 + i, "Hut"), Int(Bread, "value", 12, "Bread")]);
            mods.Add(name);
        }
        g.Enable([.. mods, "Gone"]);
        var r = g.Scan();
        r.Findings.AddRange(Grouping.Apply([.. Enumerable.Range(0, 8).Select(i => Override("Mod 5", "Mod 0", "radius", $"{i}-Other.mod", $"Race {i}"))], r.Mods));
        // Two findings with the same advice (written once in the page).
        foreach (var m in r.Mods.Take(2)) r.Findings.Add(Scan.MissingFiles(m, [("Rec", "mesh", $"mods/{m.Name}/a.mesh", "the file is not in that mod's folder")]));
        string folder = Path.Combine(g.Library, "report");
        string html = File.ReadAllText(Report.Write(r, folder));
        return (r, html, File.ReadAllText(Path.Combine(folder, Report.JsonFile)), g);
    }

    static int Occurrences(string text, string what)
    {
        int n = 0;
        for (int at = text.IndexOf(what, StringComparison.Ordinal); at >= 0; at = text.IndexOf(what, at + what.Length, StringComparison.Ordinal)) n++;
        return n;
    }

    static void PageData(Checks c)
    {
        var (r, html, json, g) = Written();
        using var _ = g;
        string advice = r.Findings.Where(f => f.Advice.Length > 0).GroupBy(f => f.Advice).First(x => x.Count() > 1).Key;
        string inPage = advice.Replace("\"", "\\\"", StringComparison.Ordinal);
        c.That(Occurrences(html, inPage) == 1 && Occurrences(json, inPage) > 1, "a shared advice is written once in the page (and in full in the JSON)",
            $"{Occurrences(html, inPage)} / {Occurrences(json, inPage)}");
        c.That(r.Findings.All(f => f.Id.Length == 0 || !html.Contains(f.Id, StringComparison.Ordinal)), "no finding ids in the page");
        c.That(!html.Contains(g.Library, StringComparison.Ordinal) && !html.Contains(g.Root, StringComparison.Ordinal), "no absolute path in the page");
        c.That(json.Contains(g.Root.Replace("\\", "\\\\", StringComparison.Ordinal), StringComparison.Ordinal), "the JSON keeps the paths");
        c.That(html.Contains("\"Race 7\"") && !html.Contains("Race 7: radius (changed by code)"), "a group's records are data, not stored sentences");
        int start = html.IndexOf("const D = ", StringComparison.Ordinal), end = html.IndexOf(";\nconst CAT", StringComparison.Ordinal);
        c.That(end - start < json.Length / 2, "the page's data is less than half the JSON", $"{end - start} / {json.Length}");
        var back = Report.Read(Path.Combine(g.Library, "report", Report.JsonFile))!;
        c.That(back.Findings.Single(f => f.Category == Category.CodeChanges).Items!.Count == 8, "the JSON keeps every record of a group");
    }

    static void DefaultView(Checks c)
    {
        var (_, html, _, g) = Written();
        using var _g = g;
        c.That(html.Contains("const HIDDEN = [\"SameValue\", \"Expected\"];") && html.Contains("CodeChanges:\"Changes by code mods\""),
            "same value and expected start hidden; code-mod changes have their own box");
    }

    static void PageRanks(Checks c)
    {
        var r = new ScanResult { Mods = [M("A", 1), M("B", 2), M("Code", 3)] };
        Finding F(Category cat, Importance imp, string title) => new()
        {
            Category = cat, Importance = imp, Kind = "field", Title = title, Text = title + ".", Mods = ["A", "B"], RecordName = title,
        };
        r.Findings.AddRange([F(Category.ListConflict, Importance.Gameplay, "list gameplay"), F(Category.RealConflict, Importance.Balance, "real balance"),
            F(Category.RealConflict, Importance.Gameplay, "real gameplay"), F(Category.DeletedAndEdited, Importance.Gameplay, "deleted")]);
        r.Findings.AddRange(Grouping.Apply([.. Enumerable.Range(0, 5).Select(i => Override("Code", "A", "radius", $"{i}-A.mod"))], r.Mods));
        var shown = new Snapshot(r);
        var order = shown.Conflicts.Select(p => p.Lines[1]).ToList();
        c.That(order.SequenceEqual(["deleted", "list gameplay", "real gameplay", "real balance"]), "the report's order: deletions, gameplay, then balance",
            string.Join(" | ", order));
        c.That(shown.Conflicts.All(p => !string.Concat(p.Lines).Contains("radius", StringComparison.Ordinal)), "no code-mod group in the top conflicts");
        string summary = string.Join(" ", shown.Summary);
        c.That(summary.Contains("Real conflict: 2") && summary.Contains("Changes by code mods: 5 in 1") && summary.Contains("group"),
            "the summary: real conflicts alone, code-mod changes with their groups", summary);
        c.That(shown.Summary.All(l => l.Length <= Lines.Max), "every summary row fits");
    }

    static void Upgrade(Checks c)
    {
        var old = new ScanResult { Format = 1, Mods = [M("Holder", 1), M("Pathing", 2)] };
        old.Findings.AddRange(Enumerable.Range(0, 5).Select(i => Override("Pathing", "Holder", "radius", $"{i}-Gone.mod")));
        old.Findings.Add(new Finding
        {
            Category = Category.CantLoad, Importance = Importance.Gameplay, Kind = "missing-files", Title = "Holder: 2 missing files", Mods = ["Holder"],
            Field = "Rec | mesh | mods/Other/a.mesh | it is in the mod \"Other\", which is not installed\nRec | icon | data/icons/b.png | no such file in the game or any enabled mod",
            Count = 2,
        });
        var now = Report.Upgrade(old);
        c.That(now.Format == new ScanResult().Format && now.Findings.Count(f => f.Category == Category.CodeChanges) == 1, "the code-mod changes are grouped");
        var files = now.Findings.Single(f => f.Kind == "missing-files");
        c.That(files.Items?.Count == 2 && files.Tally!.Any(t => t.What == "the mod \"Other\" (not installed)") && files.Tally!.Any(t => t.What == "data/icons/"),
            "the missing files are listed and counted per place", string.Join(" | ", files.Tally?.Select(t => t.What) ?? []));
        c.That(Report.Upgrade(now) == now && now.Findings.Count == 2, "a current result is left as it is");
    }
}
