using System.Reflection;
using DrFeelgood;
using DrFeelgood.Core;
using Meitou.Modding;
using static CoreTests.Fake;

namespace CoreTests;

/// <summary>
/// The game page as the settings screen reads it (its [Setting] properties, through a stand-in for the scan runner): no row's text is longer
/// than <see cref="Lines.Max"/>, and every finding the page shows can be read in full across its rows.
/// </summary>
static class PageTests
{
    public static readonly (string Name, Action<Checks> Run)[] All =
    [
        ("lines: wrapped at spaces and paths, none too long, nothing lost", Wrapping),
        ("page: no row is longer than the limit, in every state and on every page", Fits),
        ("page: every can't-load finding and top conflict is on the rows in full", Complete),
        ("page: the counts show every count", SummaryCounts),
        ("page: one mod at a time, without and with cosmetic findings", ModView),
        ("page: rows whose text never changes are the same as when the page was made", Static),
    ];

    /// <summary>A stand-in for the scan runner.</summary>
    sealed class View : IScanView
    {
        public Snapshot? Shown { get; set; }
        public bool Running { get; set; }
        public string Progress { get; set; } = "";
        public string? CurrentStamp { get; set; }
        public string Folder { get; set; } = "/home/someone/.local/share/Dr Feelgood";
        public void RefreshStamp() { }
        public void Start() { }
        public void Cancel() { }
        public bool Open() => false;
        public void Say(string text) => Progress = text;
    }

    /// <summary>A visible row: its property, label, sub-group and text ("" for a button or a switch).</summary>
    record Row(string Property, string Label, string SubGroup, string Text);

    /// <summary>The rows the settings screen shows now, in order.</summary>
    static List<Row> Rows(Page page)
    {
        var rows = new List<Row>();
        foreach (var p in typeof(Page).GetProperties())
        {
            if (p.GetCustomAttribute<SettingAttribute>() is not { } s) continue;
            if (s.VisibleWhen.Length > 0 && typeof(Page).GetProperty(s.VisibleWhen)!.GetValue(page) is not true) continue;
            rows.Add(new(p.Name, s.Label, s.SubGroup, p.PropertyType == typeof(string) ? (string)p.GetValue(page)! : ""));
        }
        return rows;
    }

    static void Press(Page page, string property) => ((Action)typeof(Page).GetProperty(property)!.GetValue(page)!)();

    /// <summary>Every page of a "one at a time" view: its rows' texts, page after page (Next until it comes round).</summary>
    static List<List<string>> Walk(Page page, string name, int count, bool withPosition = false)
    {
        var pages = new List<List<string>>();
        for (int i = 0; i < Math.Max(1, count); i++)
        {
            pages.Add([.. Rows(page).Where(r => (r.Property == name + "At" && withPosition) || r.Property.StartsWith(name + "Line", StringComparison.Ordinal))
                .Select(r => r.Text)]);
            if (count > 1) Press(page, name + "Next");
        }
        return pages;
    }

    static string Squash(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    /// <summary>A result with long, awkward findings: long mod names, long words and paths, very long explanations.</summary>
    static ScanResult Awkward()
    {
        using var g = new Fake();
        string longName = "Economy and Food Rebalance with More Regional Pricing and Extras";
        g.Mod(longName, [Int(FoodStore, "storage size width", 4)]);
        g.Mod("Supercalifragilisticexpialidocious_Unbroken_Mod_Name", [Int(FoodStore, "storage size width", 8), Record(Bread, "Bread",
            Meitou.Data.Fcs.FcsRecordType.Item, x => x.Strings["description"] = "B")]);
        g.Mod("Third", [Record(Bread, "Bread", Meitou.Data.Fcs.FcsRecordType.Item, x => x.Strings["description"] = "C")]);
        g.Enable(longName, "Supercalifragilisticexpialidocious_Unbroken_Mod_Name", "Third", "Gone Mod With A Rather Long Name Indeed");
        var result = g.Scan();
        string words = string.Join(" ", Enumerable.Range(0, 120).Select(i => $"word{i}"));
        result.Findings.Add(new Finding
        {
            Category = Category.CantLoad, Importance = Importance.Critical, Kind = "missing-files", Mods = [longName],
            Title = longName + " names files that do not exist: ./data/buildings/furniture/new_furniture01/Camp_tent2_COL_extra_long_name.xml",
            Text = "A very long explanation. " + words, Advice = "Do this: " + words, Field = "file list",
        });
        for (int i = 0; i < 14; i++)
            result.Findings.Add(new Finding
            {
                Category = Category.RealConflict, Importance = i % 3 == 0 ? Importance.Cosmetic : Importance.Gameplay, Kind = "field",
                Mods = [longName, "Third"], RecordName = $"Record number {i} with a long name", Title = $"Record {i}: some field",
                Text = $"Conflict {i}. " + words[..(40 * i)], Advice = "Load it after the other.",
            });
        result.Limits.Insert(0, "The scan was cancelled before it finished, so the findings are incomplete.");
        return result;
    }

    static void Wrapping(Checks c)
    {
        string[] texts =
        [
            "Press Scan my mods. It reads every enabled mod (a few seconds to a minute).",
            "/home/someone/.local/share/Dr Feelgood",
            @"C:\Users\Somebody With Spaces\AppData\Local\Dr Feelgood",
            "Supercalifragilisticexpialidocious_Unbroken_Mod_Name_That_Is_Very_Long indeed",
            ".\\data\\buildings\\furniture\\new_furniture01\\Camp_tent2_COL.xml and more",
            "a  b\t c\n d",
            "",
        ];
        foreach (string text in texts)
        {
            var lines = Lines.Wrap(text);
            c.That(lines.All(l => l.Length is > 0 and <= Lines.Max), $"no line over {Lines.Max}: {text}", string.Join(" | ", lines));
            c.That(Squash(string.Concat(lines)) == Squash(text), $"nothing lost: {text}", string.Join(" | ", lines));
        }
        c.That(Lines.Wrap("one two three").SequenceEqual(["one two three"]), "a short text stays on one line");
        c.That(Lines.Wrap("/home/someone/.local/share/Dr Feelgood")[0] == "/home/someone/.local/share/Dr", "a path breaks at its space",
            string.Join(" | ", Lines.Wrap("/home/someone/.local/share/Dr Feelgood")));
        c.That(Lines.Fit(new string('x', 50)).Length == Lines.Max, "a fitted headline is at most the limit");
    }

    static void Fits(Checks c)
    {
        var shown = new Snapshot(Awkward());
        var view = new View { Folder = @"C:\Users\Somebody With A Very Long Name\AppData\Local\Dr Feelgood" };
        var page = new Page(view);
        int checkedRows = 0;

        void Check(string state)
        {
            foreach (var row in Rows(page))
            {
                checkedRows++;
                c.That(row.Text.Length <= Lines.Max, $"{state}: {row.Property} fits", $"{row.Text.Length}: {row.Text}");
            }
        }

        Check("before a scan");
        view.Running = true;
        view.Progress = "Reading mod 12 of 155: Economy and Food Rebalance with More Regional Pricing and Extras (12 s)";
        Check("scanning");
        view.Running = false;
        view.Progress = "The scan failed: " + string.Join(" ", Enumerable.Range(0, 200).Select(i => "reason"));
        Check("failed");
        view.Shown = shown;
        view.Progress = "Done in 1.4 s.";
        view.CurrentStamp = "something else";
        Check("out of date");
        c.That(Rows(page).Any(r => r.Text.Contains("OUT OF DATE")), "out of date is shown");
        foreach (bool cosmetic in new[] { false, true })
        {
            page.ShowCosmetic = cosmetic;
            foreach (var (name, pages) in new[] { ("Plain", shown.PlainPages), ("CantLoad", shown.CantLoad), ("Conflict", cosmetic ? shown.ConflictsWithCosmetic : shown.Conflicts),
                ("Mod", cosmetic ? shown.ModsWithCosmetic : shown.Mods) })
            {
                for (int i = 0; i < pages.Count; i++)
                {
                    Check($"{name} page {i + 1}");
                    Press(page, name + "Next");
                }
            }
        }
        c.That(checkedRows > 300, "many rows checked", checkedRows.ToString());
        c.That(shown.CantLoad.Any(p => p.Position.Contains("part")), "a long finding goes on several parts");
    }

    static void Complete(Checks c)
    {
        var result = Awkward();
        var shown = new Snapshot(result);
        var page = new Page(new View { Shown = shown });

        string cantLoad = Squash(string.Concat(Walk(page, "CantLoad", shown.CantLoad.Count).SelectMany(p => p)));
        foreach (var f in result.Findings.Where(f => f.Category == Category.CantLoad))
            c.That(cantLoad.Contains(Squash(f.Title)) && cantLoad.Contains(Squash(f.Text)) && cantLoad.Contains(Squash(f.Advice)),
                $"can't load in full: {f.Title}");

        foreach (bool cosmetic in new[] { false, true })
        {
            page.ShowCosmetic = cosmetic;
            var pages = cosmetic ? shown.ConflictsWithCosmetic : shown.Conflicts;
            string conflicts = Squash(string.Concat(Walk(page, "Conflict", pages.Count).SelectMany(p => p)));
            var top = result.Findings.Where(f => f.Category == Category.RealConflict && (cosmetic || f.Importance != Importance.Cosmetic))
                .OrderBy(f => f.Importance).Take(Snapshot.TopConflicts).ToList();
            c.That(top.Count == Snapshot.TopConflicts, "ten conflicts to show", top.Count.ToString());
            foreach (var f in top)
                c.That(conflicts.Contains(Squash(f.Text)) && conflicts.Contains(Squash(f.Advice)), $"conflict in full ({(cosmetic ? "with" : "without")} cosmetic): {f.Title}",
                    $"{f.Text} / {f.Advice}");
        }

        string limits = Squash(string.Concat(Rows(page).Where(r => r.SubGroup == "What the scan cannot see").Select(r => r.Text)));
        c.That(limits.Contains(Squash(result.Limits[0])), "this scan's own limit is shown in full", limits);
        var hint = typeof(Page).GetProperty(nameof(Page.LimitsAlways))!.GetCustomAttribute<SettingAttribute>()!.Hint;
        c.That(new[] { Scan.LimitCodeLive, Scan.LimitPrograms, Scan.LimitFiles, Scan.LimitExpected, Scan.LimitImportance }.All(hint.Contains),
            "the fixed limits are in the hint, which wraps");
    }

    static void SummaryCounts(Checks c)
    {
        var result = Awkward();
        var page = new Page(new View { Shown = new Snapshot(result) });
        var rows = Rows(page).Where(r => r.SubGroup == "Counts").Select(r => r.Text).ToList();
        string all = string.Join(" ", rows);
        c.That(rows[0].StartsWith($"{result.Mods.Count} mods scanned in"), "mods and time first", rows[0]);
        foreach (var category in Enum.GetValues<Category>())
        {
            string count = Report.CountText(result, category);
            c.That(Squash(all).Contains(Squash($"{Words.Of(category)}: {count}")), $"{category}: {count}", all);
        }
    }

    static void ModView(Checks c)
    {
        var result = Awkward();
        var shown = new Snapshot(result);
        c.That(shown.Mods.Count > 0 && shown.Mods[0].Lines[0].StartsWith("#1 Economy"), "mods in load order", shown.Mods.FirstOrDefault()?.Lines[0]);
        c.That(shown.ModsWithCosmetic.Count >= shown.Mods.Count, "cosmetic findings add pages");
        c.That(shown.Mods.SelectMany(p => p.Lines).Any(l => l.Contains("more")) , "a mod with many findings points to the report for the rest");
        var parts = shown.Mods.Where(p => p.Position.Contains("part 2")).ToList();
        c.That(parts.All(p => p.Lines[0].StartsWith('#')), "a later part starts with the mod's name");
    }

    static void Static(Checks c)
    {
        var view = new View();
        var page = new Page(view);
        string[] fixedRows = [nameof(Page.Help), nameof(Page.LimitsAlways), .. Enumerable.Range(1, Page.FolderRows).Select(i => $"Folder{i}")];
        var before = fixedRows.ToDictionary(p => p, p => (string)typeof(Page).GetProperty(p)!.GetValue(page)!);
        view.Shown = new Snapshot(Awkward());
        view.Progress = "Done in 1.4 s.";
        c.That(fixedRows.All(p => (string)typeof(Page).GetProperty(p)!.GetValue(page)! == before[p]), "unchanged after a scan (no Reset link on them)");
    }

    /// <summary>"--page report.json": every row the page would show for a saved report, page after page, and the longest line.</summary>
    public static int Print(string report)
    {
        var result = Report.Read(report) ?? throw new InvalidDataException("not a Dr Feelgood report: " + report);
        var shown = new Snapshot(result);
        var view = new View { Shown = shown, Progress = $"Done in {result.Seconds:0.0} s." };
        var page = new Page(view);
        var first = Rows(page);
        Console.WriteLine($"Rows on the page after a scan (all groups open): {first.Count} settings rows plus "
            + $"{first.Select(r => r.SubGroup).Where(s => s.Length > 0).Distinct().Count()} sub-group headers");
        foreach (var r in first) Console.WriteLine($"  {(r.SubGroup.Length > 0 ? "  " : "")}{r.Label,-22} | {r.Text}");
        int longest = 0, total = 0;
        foreach (var (name, pages) in new[] { ("Plain", shown.PlainPages), ("CantLoad", shown.CantLoad), ("Conflict", shown.Conflicts), ("Mod", shown.Mods), ("Move", shown.Moves) })
        {
            if (pages.Count == 0) { Console.WriteLine($"{name}: no pages"); continue; }
            var walked = Walk(page, name, pages.Count);
            total += walked.Sum(p => p.Count);
            longest = Math.Max(longest, walked.SelectMany(p => p).DefaultIfEmpty("").Max(l => l.Length));
            Console.WriteLine($"{name}: {pages.Count} pages, at most {walked.Max(p => p.Count)} rows on one");
        }
        longest = Math.Max(longest, first.Max(r => r.Text.Length));
        Console.WriteLine($"Longest row text: {longest} characters (limit {Lines.Max}); rows read across every page: {total}");
        Console.WriteLine("Summary, page by page:");
        foreach (var p in Walk(page, "Plain", shown.PlainPages.Count, withPosition: true)) Console.WriteLine("    " + string.Join("\n    ", p) + "\n");
        Console.WriteLine("Can't load, page by page:");
        foreach (var p in Walk(page, "CantLoad", shown.CantLoad.Count, withPosition: true)) Console.WriteLine("    " + string.Join("\n    ", p) + "\n");
        Console.WriteLine("Load order moves, page by page:");
        foreach (var p in Walk(page, "Move", shown.Moves.Count, withPosition: true)) Console.WriteLine("    " + string.Join("\n    ", p) + "\n");
        return longest <= Lines.Max ? 0 : 1;
    }
}
