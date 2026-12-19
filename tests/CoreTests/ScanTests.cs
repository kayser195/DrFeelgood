using DrFeelgood;
using DrFeelgood.Core;
using Meitou.Content;
using Meitou.Data;
using static CoreTests.Fake;

namespace CoreTests;

/// <summary>
/// The scan as a whole: read-only, cancellable, the out-of-date stamp, the reports, the game page's view and code mods' changes seen in the
/// running game's data.
/// </summary>
static class ScanTests
{
    public static readonly (string Name, Action<Checks> Run)[] All =
    [
        ("read-only: a scan changes no file", ReadOnly),
        ("cancel: a cancelled scan says so", Cancel),
        ("stamp: changes with the load order and with a mod file, not otherwise", Stamp),
        ("report: HTML and JSON written, JSON reads back", Reports),
        ("code mods: a code mod's change over a data mod's, seen in the running game's data", CodeEdits_),
        ("limits: code mods' changes are a stated limit without the game", Limits),
    ];

    static void Setup(Fake g)
    {
        g.Mod("Mod A", [Int(FoodStore, "storage size width", 4)]);
        g.Mod("Mod B", [Int(FoodStore, "storage size width", 8)]);
        g.Enable("Mod A", "Mod B", "Gone");
    }

    static void ReadOnly(Checks c)
    {
        using var g = new Fake();
        Setup(g);
        var before = g.Hashes();
        g.Scan();
        var after = g.Hashes();
        c.That(before.Count == after.Count && before.All(x => after.TryGetValue(x.Key, out var h) && h == x.Value), "every file the same, none added");
    }

    static void Cancel(Checks c)
    {
        using var g = new Fake();
        Setup(g);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        var r = g.Scan(cancel: cancel.Token);
        c.That(r.Cancelled && r.Limits[0].Contains("cancelled"), "marked cancelled and incomplete");
    }

    static void Stamp(Checks c)
    {
        using var g = new Fake();
        Setup(g);
        string Now() => new LoadOrderReader(GameInstall.Open(g.Root)).Stamp();
        string first = Now();
        c.That(Now() == first, "the same when nothing changed");
        g.Enable("Mod B", "Mod A", "Gone");
        string swapped = Now();
        c.That(swapped != first, "another when the order changes");
        g.Mod("Mod A", [Int(FoodStore, "storage size width", 5), Int(Hut, "floors", 2, "Hut")]);
        c.That(Now() != swapped, "another when a mod file changes");
        c.That(g.Scan().Stamp == Now(), "the scan records the stamp it was made from");
    }

    static void Reports(Checks c)
    {
        using var g = new Fake();
        Setup(g);
        var r = g.Scan();
        string folder = Path.Combine(g.Library, "report");
        string html = Report.Write(r, folder);
        string text = File.ReadAllText(html);
        c.That(text.StartsWith("<!DOCTYPE html>") && text.Contains("\"findings\"") && !text.Contains("/*DATA*/null"), "the page holds the data");
        c.That(!text.Contains("http://") && !text.Contains("https://") || !text.Contains("<script src"), "no outside scripts");
        var back = Report.Read(Path.Combine(folder, Report.JsonFile));
        c.That(back is not null && back.Findings.Count == r.Findings.Count && back.Stamp == r.Stamp && back.Mods.Count == 3, "the JSON reads back whole");
        c.That(back!.Findings.Any(f => f.Category == Category.RealConflict && f.Winner == "Mod B"), "with its findings");
    }

    static void CodeEdits_(Checks c)
    {
        // The running game: the code mod's data phase changed Food Store's width after Data Mod (here as records of its .mod, which is how
        // MeitouClient counts a data phase's changes).
        using var live = new Fake();
        live.Mod("Data Mod", [Int(FoodStore, "storage size width", 20)]);
        live.Mod("Code Mod", [Int(FoodStore, "storage size width", 30), Int(Hut, "floors", 5, "Hut")]);
        live.Enable("Data Mod", "Code Mod");
        var running = GameDatabase.Load(LoadOrder.FromInstall(GameInstall.Open(live.Root)));

        // What the scan sees on disk: the code mod's .mod has no records.
        using var g = new Fake();
        g.Mod("Data Mod", [Int(FoodStore, "storage size width", 20)]);
        string code = g.Mod("Code Mod", []);
        File.WriteAllText(Path.Combine(code, "meitou.json"), """{ "id": "code.mod", "apiVersion": 9, "assemblies": ["Code Mod.dll"], "entry": "C.Mod" }""");
        File.WriteAllBytes(Path.Combine(code, "Code Mod.dll"), [0]);
        g.Enable("Data Mod", "Code Mod");
        var r = DrFeelgood.Core.Scan.Run(new ScanOptions { GameRoot = g.Root, MeitouVersion = "0.33.0", Live = running });

        var f = r.Findings.Where(x => x.Kind == "code-override").ToList();
        c.That(f.Count == 1 && f[0].Winner == "Code Mod" && f[0].Overridden.SequenceEqual(["Data Mod"]) && f[0].Text.Contains("30"),
            "the code mod's 30 over Data Mod's 20", string.Join(" | ", r.Findings.Select(x => x.Kind + ": " + x.Text)));
        c.That(r.Stats.GetValueOrDefault("fields changed by code mods") == 2, "both of its changes are counted (the hut's floors too)",
            string.Join(", ", r.Stats.Select(x => $"{x.Key}={x.Value}")));
        c.That(r.Limits.Any(l => l.Contains("read from the running game")), "the limit says how they were seen");
    }

    static void Limits(Checks c)
    {
        using var g = new Fake();
        string code = g.Mod("Code Mod", []);
        File.WriteAllText(Path.Combine(code, "meitou.json"), """{ "id": "code.mod", "apiVersion": 9, "assemblies": ["Code Mod.dll"], "entry": "C.Mod" }""");
        File.WriteAllBytes(Path.Combine(code, "Code Mod.dll"), [0]);
        g.Enable("Code Mod");
        var r = g.Scan();
        c.That(r.Limits.Any(l => l.StartsWith("Code mods' changes are not seen") && l.Contains("Code Mod")), "named in the limits", string.Join(" | ", r.Limits));
    }
}
