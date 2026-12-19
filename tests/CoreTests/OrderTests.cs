using System.Reflection;
using DrFeelgood;
using DrFeelgood.Core;
using Meitou.Data.Fcs;
using Meitou.Modding;
using static CoreTests.Fake;

namespace CoreTests;

/// <summary>
/// Load-order suggestions: each rule, the closest order (stable, fewest moves), cycles, base files and code mods, rules.json, the check of the
/// suggested order, stale results and the game page's rows.
/// </summary>
static class OrderTests
{
    public static readonly (string Name, Action<Checks> Run)[] All =
    [
        ("order rule 1: a mod loads after the mods it requires; the fix and the check", Requirement),
        ("order rule 2: an edit of another enabled mod's record needs it first; a whole copy does not", Creator),
        ("order rule 3: base files never listed; code mods only among themselves, by declaration", CodeAndBase),
        ("order rule 4: a patch by its name or its description loads after its target (likely)", Patches),
        ("order rule 5: a description's load-order sentence, its negation, and \"X and Y\"", Descriptions),
        ("order rule 6: rules.json, unknown mods and a broken file", UserRules),
        ("order rule 7: who wins each pair's real conflicts now, and what would block the other", Choices),
        ("order: stable (nothing moves without a reason) and the moves apply in turn", Stable),
        ("order: the fewest moves, against every order of small random cases", MinimalMoves),
        ("order: contradicting rules give no order, only the circle", Cycles),
        ("order: a result for another load order is out of date on the page", Stale),
        ("order: every load-order row of the page fits 30 characters", Rows),
        ("order: the report keeps each rule once and holds the load-order tab", ReportData),
        ("report: expected overlaps keep every field's values; each mod's records counted; a creator rule lists every record", Extras),
    ];

    static ScannedMod M(string name, int order, bool code = false, string title = "", params string[] requires) =>
        new() { Name = name, Order = order, IsCode = code, Title = title, Requires = [.. requires] };

    static void Requirement(Checks c)
    {
        using var g = new Fake();
        g.Mod("Patch", [Int(FoodStore, "storage size width", 4)], requires: ["Base Mod.mod"]);
        g.Mod("Base Mod", [Int(FoodStore, "storage size width", 8)]);
        g.Mod("Other", [Int(Hut, "floors", 2, "Hut")]);
        g.Enable("Patch", "Other", "Base Mod");
        var before = g.Hashes();
        var r = g.Scan();
        c.That(before.Count == g.Hashes().Count && before.All(x => g.Hashes()[x.Key] == x.Value), "the scan and its check write nothing");
        var lo = r.LoadOrder!;
        var rule = lo.Rules.Single(x => x.After == "Patch" && x.Before == "Base Mod");
        c.That(rule.Confidence == Confidence.Required && rule.Source.Contains("requirement"), "a required rule from the requirement", rule.Source);
        c.That(lo.Moves.Count == 1 && lo.Moves[0].Confidence == Confidence.Required, "one required move", string.Join(" | ", lo.Moves.Select(m => m.Mod)));
        c.That(lo.Suggested!.IndexOf("Base Mod") < lo.Suggested.IndexOf("Patch"), "Base Mod above Patch", string.Join(", ", lo.Suggested));
        c.That(lo.Fixed.Count == 1, "the 'loads before a mod it needs' problem is fixed", string.Join(" | ", lo.Fixed));
        c.That(lo.Winners.Count == 1 && lo.Winners[0].From == "Base Mod" && lo.Winners[0].To == "Patch", "the width goes to Patch",
            string.Join(" | ", lo.Winners.Select(w => $"{w.Title}: {w.From}->{w.To}")));
        var check = lo.Check!;
        c.That(check.RequiredBroken == 0 && check.LoadsTooLateBefore == 1 && check.LoadsTooLateAfter == 0, "checked: nothing broken, the problem gone",
            $"{check.RequiredBroken} {check.LoadsTooLateBefore} {check.LoadsTooLateAfter}");
        c.That(check.Gone.Any(x => x.Contains("loads before Base Mod")) && check.Changed.Any(x => x.Contains("Food Store") && x.Contains("Patch wins")),
            "the check lists what changes", string.Join(" | ", check.Gone.Concat(check.Changed)));
    }

    static void Creator(Checks c)
    {
        using var g = new Fake();
        const string made = "5-Maker.mod", copied = "6-Maker.mod";
        g.Mod("Editor", [Record(made, "Made Thing", FcsRecordType.Item, x => x.Ints["value"] = 3)]);
        g.Mod("Copier", [Record(copied, "Copied Thing", FcsRecordType.Item, x => x.Ints["value"] = 9, whole: true)]);
        g.Mod("Maker", [Record(made, "Made Thing", FcsRecordType.Item, x => x.Ints["value"] = 1, whole: true),
            Record(copied, "Copied Thing", FcsRecordType.Item, x => x.Ints["value"] = 2, whole: true)]);
        g.Enable("Editor", "Copier", "Maker");
        var lo = g.Scan().LoadOrder!;
        var rule = lo.Rules.SingleOrDefault(x => x.After == "Editor" && x.Before == "Maker");
        c.That(rule is { Confidence: Confidence.Required } && rule.Source == "creator" && rule.Evidence!.Contains("Made Thing"), "the edit needs Maker first",
            string.Join(" | ", lo.Rules.Select(x => $"{x.After}>{x.Before} {x.Source}")));
        c.That(!lo.Rules.Any(x => x.After == "Copier" || x.Before == "Copier"), "the whole copy gives no rule (the maker winning over copies is meant)");
        c.That(lo.Moves.Count == 1 && lo.Suggested!.IndexOf("Maker") < lo.Suggested.IndexOf("Editor")
            && lo.Suggested.IndexOf("Copier") < lo.Suggested.IndexOf("Maker"), "Editor below Maker, the copy still above it", string.Join(", ", lo.Suggested!));
    }

    static void CodeAndBase(Checks c)
    {
        ScannedMod[] mods = [M("Data", 1, requires: "Pathing"), M("Pathing", 2, code: true), M("Helper", 3, code: true), M("Late Code", 4, code: true)];
        var set = new Ordering.RuleSet(mods);
        Ordering.Requirements(set, mods, new Dictionary<string, List<string>> { ["Pathing"] = ["Late Code"] });
        set.Add("Helper", "Pathing", Confidence.Required, "creator", "Pathing changes records Helper made");
        set.Add("Data", "Helper", Confidence.Likely, "patch-name", "Helper is by its name a patch for Data");
        var rules = set.Rules();
        c.That(rules.Count == 1 && rules[0].Before == "Late Code" && rules[0].After == "Pathing" && rules[0].Source == "code",
            "only the declared code dependency between two code mods", string.Join(" | ", rules.Select(r => $"{r.After}>{r.Before} {r.Source}")));
        c.That(set.Notes.Count == 2 && set.Notes.All(n => n.Contains("code mod")), "a code mod against a data mod is a note, not a move", string.Join(" | ", set.Notes));

        using var g = new Fake();
        g.Mod("Mod A", [Int(FoodStore, "storage size width", 4)], requires: ["gamedata.base", "rebirth.mod", "Newwworld.mod"]);
        g.Enable("Mod A");
        var lo = g.Scan().LoadOrder!;
        string[] core = ["gamedata", "gamedata.base", "rebirth", "Newwworld", "Dialogue"];
        c.That(lo.Rules.Count == 0 && lo.Suggested!.SequenceEqual(["Mod A"]) && !lo.Suggested!.Any(core.Contains), "base files are never rules or places in the list",
            string.Join(", ", lo.Suggested!));
    }

    static void Patches(Checks c)
    {
        using var g = new Fake();
        g.Mod("Living World ally patch", [Int(FoodStore, "storage size width", 4)]);
        g.Mod("Tweaks", [Int(FoodStore, "storage size height", 4)], description: "A small tweak. This is a compatibility patch for Living World.");
        g.Mod("Living World", [Int(FoodStore, "storage size width", 8), Int(FoodStore, "storage size height", 8)]);
        g.Enable("Living World ally patch", "Tweaks", "Living World");
        var lo = g.Scan().LoadOrder!;
        var named = lo.Rules.Single(r => r.After == "Living World ally patch");
        var described = lo.Rules.Single(r => r.After == "Tweaks");
        c.That(named.Confidence == Confidence.Likely && named.Source == "patch-name" && named.Before == "Living World", "the name says patch: likely");
        c.That(described.Confidence == Confidence.Likely && described.Source == "patch-description" && described.Evidence!.Contains("compatibility patch for Living World"),
            "the description says patch: likely, the sentence quoted", described.Evidence);
        c.That(lo.Moves.Count == 1 && lo.Moves[0].Mod == "Living World" && lo.Moves[0].To == 1 && lo.Moves[0].Below is null
            && lo.Moves.All(m => m.Confidence == Confidence.Likely), "one likely move (the target up, the fewest moves)",
            string.Join(" | ", lo.Moves.Select(m => $"{m.Mod} {m.From}->{m.To} {m.Confidence}")));
    }

    static void Descriptions(Checks c)
    {
        ScannedMod[] mods = [M("Self", 1, title: "My Fine Tweak"), M("Big Overhaul", 2, title: "The Big Overhaul Mod"), M("Second Mod", 3), M("Hats", 4)];
        List<OrderRule> Read(string text)
        {
            var set = new Ordering.RuleSet(mods);
            Ordering.Described(set, mods[0], text, mods);
            return set.Rules();
        }
        string Show(List<OrderRule> rules) => string.Join(" | ", rules.Select(r => $"{r.After} after {r.Before} ({r.Source})"));

        var after = Read("Great mod.\n[b]Load this after Big Overhaul.[/b] Have fun.");
        c.That(after.Count == 1 && after[0].After == "Self" && after[0].Before == "Big Overhaul" && after[0].Source == "description"
            && after[0].Evidence!.Contains("Load this after Big Overhaul"), "\"load this after X\"", Show(after));
        var title = Read("This mod should be placed below The Big Overhaul Mod in your load order.");
        c.That(title.Count == 1 && title[0].Before == "Big Overhaul", "a Workshop title counts as the mod", Show(title));
        var before = Read("Load it above Second Mod");
        c.That(before.Count == 1 && before[0].Before == "Self" && before[0].After == "Second Mod", "\"load it above X\": before", Show(before));
        var other = Read("Second Mod must be loaded before this mod.");
        c.That(other.Count == 1 && other[0].Before == "Second Mod" && other[0].After == "Self", "\"X must be loaded before this\"", Show(other));
        var both = Read("Please place below Big Overhaul and Second Mod.");
        c.That(both.Count == 2 && both.All(r => r.After == "Self"), "\"below X and Y\" names both", Show(both));
        c.That(Read("Do not load this after Big Overhaul.").Count == 0, "a negated sentence gives nothing");
        c.That(Read("You don't need to load it after Second Mod anymore.").Count == 0, "\"don't\" too");
        c.That(Read("Big Overhaul should be loaded after Second Mod.").Count == 0, "a sentence about two other mods gives nothing");
        c.That(Read("I like Big Overhaul. Load order does not matter.").Count == 0, "a name without a load-order sentence gives nothing");
        c.That(Read("Load this after installing the files, and Hats are cool.").Count == 0, "\"X and\" only when X is a mod");
    }

    static void UserRules(Checks c)
    {
        string dir = Path.Combine(Path.GetTempPath(), "drfeelgood-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            ScannedMod[] mods = [M("Alpha", 1), M("Beta", 2, title: "Beta Workshop Title"), M("Code", 3, code: true), M("Delta", 4)];
            string file = Path.Combine(dir, "rules.json");
            List<OrderRule> Read(string json, out List<string> notes)
            {
                File.WriteAllText(file, json);
                var set = new Ordering.RuleSet(mods);
                Ordering.UserRules(set, file, mods);
                notes = set.Notes;
                return set.Rules();
            }
            var rules = Read("""{"rules":[{"mod":"Alpha","after":"beta workshop title","reason":"I like Alpha's prices"},{"mod":"Gamma","after":"Alpha"},{"mod":"Alpha"},{"mod":"Delta","before":"Alpha"}]}""", out var notes);
            c.That(rules.Count == 2 && rules.All(r => r.Confidence == Confidence.Yours && r.Source == "rules.json"), "two rules, yours", string.Join(" | ", rules.Select(r => r.Reason)));
            c.That(rules.Any(r => r.After == "Alpha" && r.Before == "Beta" && r.Reason.Contains("I like Alpha's prices")), "\"after\" with the reason, by title, any case");
            c.That(notes.Count == 2 && notes.Any(n => n.Contains("Gamma")) && notes.Any(n => n.Contains("rule 3")), "an unknown mod and a half rule are notes", string.Join(" | ", notes));
            Read("""{"rules":[{"mod":"Alpha","after":"Code"}]}""", out notes);
            c.That(notes.Any(n => n.Contains("code mod")), "your rule against a code mod is a note too");
            c.That(Read("{ not json", out notes).Count == 0 && notes.Single().Contains("could not be read"), "a broken file is a note", string.Join(" | ", notes));
            File.Delete(file);
            var none = new Ordering.RuleSet(mods);
            Ordering.UserRules(none, file, mods);
            c.That(none.Rules().Count == 0 && none.Notes.Count == 0, "no file: no rules, no notes");
            c.That(System.Text.Json.JsonDocument.Parse(Ordering.EmptyRules).RootElement.GetProperty("rules").GetArrayLength() == 0, "the file the mod makes holds no rule");
            c.That(System.Text.Json.JsonDocument.Parse(Ordering.ExampleRules).RootElement.GetProperty("rules").GetArrayLength() == 2, "the example parses");
        }
        finally
        {
            Directory.Delete(dir, true);
        }
    }

    static void Choices(Checks c)
    {
        using var g = new Fake();
        g.Mod("Prices", [Int(FoodStore, "storage size width", 4), Int(FoodStore, "storage size height", 4)]);
        g.Mod("Overhaul", [Int(FoodStore, "storage size width", 8), Int(FoodStore, "storage size height", 8)], requires: ["Prices.mod"]);
        g.Mod("Shirts", [Record(Bread, "Bread", FcsRecordType.Item, x => x.Ints["value"] = 12)]);
        g.Mod("Hats", [Record(Bread, "Bread", FcsRecordType.Item, x => x.Ints["value"] = 14)]);
        g.Enable("Prices", "Overhaul", "Shirts", "Hats");
        var lo = g.Scan().LoadOrder!;
        var hats = lo.Choices.Single(x => x.Winner == "Hats");
        c.That(hats.Other == "Shirts" && hats.Count == 1 && hats.Blocked.Count == 0, "Hats wins over Shirts now; Shirts could load later");
        c.That(lo.Choices.All(x => x.Winner != "Overhaul" || x.Blocked.Count == 0) && lo.Rules.Any(r => r.After == "Overhaul"),
            "a requirement-made override is expected, not a choice", string.Join(" | ", lo.Choices.Select(x => $"{x.Winner}>{x.Other}")));
        // Blocked: when the loser must load first by a rule.
        var edges = new List<(int, int)> { (0, 1) };
        c.That(Ordering.Path(0, 1, edges).SequenceEqual([0]) && Ordering.Path(1, 0, edges).Count == 0, "a chain of rules is found, or none");
    }

    static void Stable(Checks c)
    {
        var none = Ordering.Solve(5, []);
        c.That(none.Order!.SequenceEqual([0, 1, 2, 3, 4]) && none.Moved.Count == 0, "no rules: nothing moves");
        var kept = Ordering.Solve(5, [(0, 3), (1, 4), (2, 3)]);
        c.That(kept.Order!.SequenceEqual([0, 1, 2, 3, 4]) && kept.Moved.Count == 0, "rules already kept: nothing moves");
        // [A, B, C] with C before A: one move, B keeps its place relative to the one that stays.
        var one = Ordering.Solve(3, [(2, 0)]);
        c.That(one.Moved.Count == 1 && Valid(one.Order!, [(2, 0)]), "one rule broken: one mod moves", string.Join(",", one.Order!));

        // Moves applied one by one, each "just below" the named mod, give the suggested order.
        ScannedMod[] mods = [M("A", 1, requires: "D"), M("B", 2), M("C", 3, requires: "E"), M("D", 4), M("E", 5)];
        var set = new Ordering.RuleSet(mods);
        Ordering.Requirements(set, mods, new Dictionary<string, List<string>>());
        var advice = Ordering.Advise(mods, [], set.Rules(), []);
        var list = mods.Select(m => m.Name).ToList();
        foreach (var m in advice.Moves)
        {
            list.Remove(m.Mod);
            list.Insert(m.Below is null ? 0 : list.IndexOf(m.Below) + 1, m.Mod);
        }
        c.That(list.SequenceEqual(advice.Suggested!), "the moves in turn give the suggested order", string.Join(",", list) + " / " + string.Join(",", advice.Suggested!));
        c.That(advice.Moves.Count == 2, "two moves for two broken rules", advice.Moves.Count.ToString());
    }

    static bool Valid(int[] order, IEnumerable<(int Before, int After)> edges)
    {
        var at = new int[order.Length];
        for (int i = 0; i < order.Length; i++) at[order[i]] = i;
        return order.Distinct().Count() == order.Length && edges.All(e => at[e.Before] < at[e.After]);
    }

    /// <summary>The mods an order moves: all but the longest run that keeps its order (a longest increasing subsequence).</summary>
    static int Moved(int[] order)
    {
        var best = new int[order.Length];
        for (int i = 0; i < order.Length; i++)
        {
            best[i] = 1;
            for (int j = 0; j < i; j++) if (order[j] < order[i]) best[i] = Math.Max(best[i], best[j] + 1);
        }
        return order.Length - (order.Length == 0 ? 0 : best.Max());
    }

    static IEnumerable<int[]> Permutations(int[] items)
    {
        if (items.Length <= 1) { yield return items; yield break; }
        for (int i = 0; i < items.Length; i++)
            foreach (var rest in Permutations([.. items.Take(i), .. items.Skip(i + 1)])) yield return [items[i], .. rest];
    }

    static void MinimalMoves(Checks c)
    {
        var random = new Random(7);
        int cases = 0, wrong = 0;
        for (int t = 0; t < 300; t++)
        {
            int n = random.Next(2, 8);
            // A random rule set without cycles: edges from a hidden order.
            int[] hidden = [.. Enumerable.Range(0, n).OrderBy(_ => random.Next())];
            var edges = new List<(int, int)>();
            for (int k = random.Next(1, n + 2); k > 0; k--)
            {
                int i = random.Next(n), j = random.Next(n);
                if (i == j) continue;
                if (i > j) (i, j) = (j, i);
                edges.Add((hidden[i], hidden[j]));
            }
            var solved = Ordering.Solve(n, edges, order => order[0]);
            int best = Permutations([.. Enumerable.Range(0, n)]).Where(p => Valid(p, edges)).Min(Moved);
            cases++;
            if (solved.Order is null || !Valid(solved.Order, edges) || Moved(solved.Order) != best || solved.Moved.Count != best)
            {
                wrong++;
                c.That(false, $"case {t}: fewest moves", $"n={n} edges={string.Join(" ", edges)} got {(solved.Order is null ? "none" : string.Join(",", solved.Order))} ({solved.Moved.Count}) best {best}");
            }
        }
        c.That(wrong == 0, $"the fewest moves in all {cases} random cases");
    }

    static void Cycles(Checks c)
    {
        ScannedMod[] mods = [M("A", 1), M("B", 2), M("C", 3)];
        var set = new Ordering.RuleSet(mods);
        set.Add("A", "B", Confidence.Required, "requirement", "B lists A as a requirement");
        set.Add("B", "C", Confidence.Likely, "description", "B's description says to load it before C");
        set.Add("C", "A", Confidence.Yours, "rules.json", "your rule 1: A after C");
        var advice = Ordering.Advise(mods, [], set.Rules(), []);
        c.That(advice.Suggested is null && advice.Moves.Count == 0 && advice.Cycle.Count == 3, "no order, the three rules in the circle");
        string text = Ordering.CycleText(advice);
        c.That(text.Contains("B must load after A") && text.Contains("C must load after B") && text.Contains("A must load after C") && text.Contains("your rule"),
            "the circle in plain words, with each rule's confidence", text);
        var shown = new Snapshot(new ScanResult { Mods = [.. mods], LoadOrder = advice });
        c.That(shown.Order[0].StartsWith("No order suggested") && shown.Moves.Count == 3, "the page says so and shows each rule", string.Join(" | ", shown.Order));
        c.That(Ordering.FindCycle(2, [(0, 1)]).Count == 0 && Ordering.FindCycle(2, [(0, 1), (1, 0)]).Count == 2, "cycles found, none invented");
    }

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

    static List<(string Property, string SubGroup, string Text)> PageRows(Page page) =>
    [
        .. typeof(Page).GetProperties()
            .Select(p => (p, s: p.GetCustomAttribute<SettingAttribute>()))
            .Where(x => x.s is not null && (x.s.VisibleWhen.Length == 0 || typeof(Page).GetProperty(x.s.VisibleWhen)!.GetValue(page) is true))
            .Select(x => (x.p.Name, x.s!.SubGroup, x.p.PropertyType == typeof(string) ? (string)x.p.GetValue(page)! : "")),
    ];

    static ScanResult Misordered()
    {
        using var g = new Fake();
        string longName = "Economy and Food Rebalance with More Regional Pricing and Extras";
        g.Mod(longName, [Int(FoodStore, "storage size width", 4)], requires: ["Supercalifragilisticexpialidocious_Unbroken_Mod_Name.mod"]);
        g.Mod("Supercalifragilisticexpialidocious_Unbroken_Mod_Name", [Int(FoodStore, "storage size width", 8)]);
        g.Mod("Fourth Mod That Wants To Follow", [Int(FoodStore, "storage size height", 6)], description: "Load this after Third Mod With A Long Name.");
        g.Mod("Third Mod With A Long Name", [Int(FoodStore, "storage size height", 8)]);
        g.Enable(longName, "Supercalifragilisticexpialidocious_Unbroken_Mod_Name", "Fourth Mod That Wants To Follow", "Third Mod With A Long Name");
        return g.Scan();
    }

    static void Stale(Checks c)
    {
        var result = Misordered();
        var view = new View { Shown = new Snapshot(result), CurrentStamp = result.Stamp };
        var page = new Page(view);
        c.That(!PageRows(page).Any(r => r.Property == nameof(Page.OrderStaleText)), "current: no out-of-date row");
        view.CurrentStamp = "another order";
        c.That(PageRows(page).Any(r => r.Property == nameof(Page.OrderStaleText) && r.SubGroup == "Load order"), "another order: the load-order group says scan again");
        var old = Report.Upgrade(new ScanResult { Format = 2 });
        c.That(old.LoadOrder is null && string.Join(" ", new Snapshot(old).Order).Contains("Scan my mods again"), "a result from 1.1 has no suggestions and says to scan again");
    }

    static void Rows(Checks c)
    {
        var result = Misordered();
        var lo = result.LoadOrder!;
        c.That(lo.Moves.Count == 2 && lo.Count(Confidence.Required) == 1 && lo.Count(Confidence.Likely) == 1, "a required and a likely move",
            string.Join(" | ", lo.Moves.Select(m => $"{m.Mod} {m.Confidence}")));
        var shown = new Snapshot(result);
        var page = new Page(new View { Shown = shown, CurrentStamp = result.Stamp });
        int rows = 0;
        string all = "";
        for (int i = 0; i < Math.Max(1, shown.Moves.Count); i++)
        {
            foreach (var row in PageRows(page).Where(r => r.SubGroup == "Load order"))
            {
                rows++;
                all += row.Text + " ";
                c.That(row.Text.Length <= Lines.Max, $"move page {i + 1}: {row.Property} fits", $"{row.Text.Length}: {row.Text}");
            }
            ((Action)typeof(Page).GetProperty("MoveNext")!.GetValue(page)!)();
        }
        c.That(rows > 20, "load-order rows checked", rows.ToString());
        string squashed = string.Concat(all.Where(ch => !char.IsWhiteSpace(ch)));
        c.That(squashed.Contains("Requiredmoves:1") && squashed.Contains("Likelymoves:1") && squashed.Contains("Confidence:likely,fromadescription"),
            "summary counts, and a description's move is marked", all);
        foreach (var m in lo.Moves)
            c.That(squashed.Contains(string.Concat(("Why: " + m.Reason).Where(ch => !char.IsWhiteSpace(ch)))), $"the reason of {m.Mod} in full");

        var fine = new Snapshot(new ScanResult { Mods = [M("A", 1)], LoadOrder = new OrderAdvice { Suggested = ["A"] } });
        c.That(fine.Order[0].StartsWith("Your load order is fine") && fine.Moves.Count == 0, "all in order: said plainly, no move rows", string.Join(" | ", fine.Order));
        var finePage = new Page(new View { Shown = fine });
        c.That(!PageRows(finePage).Any(r => r.Property.StartsWith("Move", StringComparison.Ordinal)), "no move rows when nothing moves");
    }

    static void ReportData(Checks c)
    {
        var result = Misordered();
        string dir = Path.Combine(Path.GetTempPath(), "drfeelgood-tests", Guid.NewGuid().ToString("N"));
        try
        {
            string html = File.ReadAllText(Report.Write(result, dir));
            string json = File.ReadAllText(Path.Combine(dir, Report.JsonFile));
            var back = Report.Read(Path.Combine(dir, Report.JsonFile))!;
            c.That(back.LoadOrder is { } lo && lo.Moves.Count == 2 && lo.Rules.Count == result.LoadOrder!.Rules.Count, "the JSON keeps the suggestions");
            c.That(html.Contains("id=\"tabL\"") && html.Contains("Copy suggested order") && html.Contains("What if"), "the HTML has the Load order tab");
            foreach (var r in result.LoadOrder!.Rules)
            {
                int times = (html.Length - html.Replace(r.Reason, "").Length) / r.Reason.Length;
                c.That(times == 1, "each rule's reason is stored once", $"{times}: {r.Reason}");
            }
            c.That(!html.Contains(Path.GetTempPath().TrimEnd('/') + "/drfeelgood-tests"), "no absolute path in the HTML");
            c.That(json.Contains("\"loadOrder\""), "the JSON names it loadOrder");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }
    }

    static void Extras(Checks c)
    {
        using var g = new Fake();
        const string made = "5-Maker.mod";
        g.Mod("Maker", [Record(made, "Made Thing", FcsRecordType.Item, x => { x.Ints["value"] = 1; x.Ints["weight"] = 2; }, whole: true),
            Record("7-Maker.mod", "Other Thing", FcsRecordType.Item, x => x.Ints["value"] = 1, whole: true),
            Int(FoodStore, "storage size width", 6), Delete(Hut, "Hut")]);
        g.Mod("Maker Patch", [Record(made, "Made Thing", FcsRecordType.Item, x => { x.Ints["value"] = 5; x.Ints["weight"] = 9; }),
            Record(Bread, "Bread", FcsRecordType.Item, x => x.Ints["value"] = 11, whole: true)], requires: ["Maker.mod"]);
        g.Enable("Maker", "Maker Patch");
        var r = g.Scan();

        var maker = r.Mods.Single(m => m.Name == "Maker");
        c.That(maker is { Made: 2, Edits: 1, Copies: 0, Deletes: 1, Records: 4 } && maker.Types!["item"] == 2, "Maker: 2 made, 1 edit, 1 deletion",
            $"{maker.Made} {maker.Edits} {maker.Copies} {maker.Deletes}");
        var patch = r.Mods.Single(m => m.Name == "Maker Patch");
        c.That(patch is { Made: 0, Edits: 1, Copies: 1 }, "the patch: 1 edit, 1 full copy of a base record", $"{patch.Made} {patch.Edits} {patch.Copies}");

        var expected = r.Findings.Single(f => f.Category == Category.Expected);
        var weight = expected.Fields?.SingleOrDefault(x => x.Field == "weight");
        c.That(weight is not null && weight.Values.Select(v => $"{v.Mod}={v.Value}").SequenceEqual(["Maker=2", "Maker Patch=9"]) && expected.Fields!.Count == 2,
            "every field of the expected overlap with both values", string.Join(" | ", expected.Fields?.Select(x => x.Field + ":" + string.Join(",", x.Values.Select(v => v.Value))) ?? []));
        var rule = r.LoadOrder!.Rules.Single(x => x.After == "Maker Patch");
        c.That(rule.Records is ["Made Thing"], "the creator rule lists its records", string.Join(", ", rule.Records ?? []));

        string dir = Path.Combine(Path.GetTempPath(), "drfeelgood-tests", Guid.NewGuid().ToString("N"));
        try
        {
            string html = File.ReadAllText(Report.Write(r, dir));
            c.That(html.Contains("function showMod") && html.Contains("\"fv\":") && html.Contains("[\"Made Thing\"]"), "the page holds the values by field, the records and the mod view");
            c.That(html.Length < Report.HtmlGuard, "a small report is far within the guard");
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, true);
        }

        var check = new OrderCheck();
        Ordering.Compare(check, [new Finding { Category = Category.SameValue, Record = "1", RecordName = "A", Field = "x = 1" }],
            [new Finding { Category = Category.SameValue, Record = "1", RecordName = "A", Field = "name = A, x = 1" }]);
        c.That(check.Changed.Count == 0, "the order check leaves harmless same-value overlaps out");
    }
}
