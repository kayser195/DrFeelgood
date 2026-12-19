using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DrFeelgood.Core;

/// <summary>How sure a load-order rule is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Confidence>))]
public enum Confidence
{
    /// <summary>Clear and objective: a declared requirement, or a mod that edits records another enabled mod made.</summary>
    Required,
    /// <summary>The player's own rule (rules.json).</summary>
    Yours,
    /// <summary>A strong hint: a patch by its name or description, or a description that says where to load the mod.</summary>
    Likely,
}

/// <summary>
/// One load-order rule: <see cref="Before"/> should load before <see cref="After"/> (higher in the mod list). Several reasons for the same pair are
/// one rule; its confidence is the strongest of them.
/// </summary>
public sealed class OrderRule
{
    public string Before { get; set; } = "";
    public string After { get; set; } = "";
    public Confidence Confidence { get; set; }
    /// <summary>Where it comes from: requirement, code, creator, patch-name, patch-description, description, rules.json (several joined by ", ").</summary>
    public string Source { get; set; } = "";
    /// <summary>Why, in plain words.</summary>
    public string Reason { get; set; } = "";
    /// <summary>What it rests on: records, or the sentence of a description quoted.</summary>
    public string? Evidence { get; set; }
    /// <summary>For a "creator" rule: every record the later mod changes that the earlier one made.</summary>
    public List<string>? Records { get; set; }
}

/// <summary>One move of the suggested order: put <see cref="Mod"/> right below <see cref="Below"/> (null: at the top). Moves apply in list order.</summary>
public sealed class OrderMove
{
    public string Mod { get; set; } = "";
    /// <summary>Its place now and in the suggested order (1 = first mod).</summary>
    public int From { get; set; }
    public int To { get; set; }
    public string? Below { get; set; }
    public Confidence Confidence { get; set; }
    /// <summary>The rules it is moved for (indexes into <see cref="OrderAdvice.Rules"/>).</summary>
    public List<int> Rules { get; set; } = [];
    public string Reason { get; set; } = "";
}

/// <summary>A conflict whose winner a new order changes.</summary>
public sealed class WinnerChange
{
    public string Title { get; set; } = "";
    public Category Category { get; set; }
    /// <summary>The records it stands for (a group stands for several).</summary>
    public int Count { get; set; } = 1;
    public string From { get; set; } = "";
    public string To { get; set; } = "";
}

/// <summary>"Your choice": <see cref="Winner"/> wins over <see cref="Other"/> on <see cref="Count"/> real conflicts now; what moving would change.</summary>
public sealed class OrderChoice
{
    public string Winner { get; set; } = "";
    public string Other { get; set; } = "";
    public int Count { get; set; }
    /// <summary>A few of the conflicts' titles.</summary>
    public string Examples { get; set; } = "";
    /// <summary>The rules that keep <see cref="Other"/> above <see cref="Winner"/> (indexes), when loading it later would break them; empty when free.</summary>
    public List<int> Blocked { get; set; } = [];
}

/// <summary>The suggested order scanned again (nothing written): what changes and whether a required rule breaks.</summary>
public sealed class OrderCheck
{
    public double Seconds { get; set; }
    /// <summary>Required rules the checked order breaks (0 expected).</summary>
    public int RequiredBroken { get; set; }
    /// <summary>"Loads before a mod it needs" problems before and in the checked order.</summary>
    public int LoadsTooLateBefore { get; set; }
    public int LoadsTooLateAfter { get; set; }
    /// <summary>What changes, one line each: findings gone, new, and records whose findings change.</summary>
    public List<string> Gone { get; set; } = [];
    public List<string> New { get; set; } = [];
    public List<string> Changed { get; set; } = [];
}

/// <summary>The load-order suggestions of one scan. It only suggests: nothing is written and the order is never changed.</summary>
public sealed class OrderAdvice
{
    /// <summary>Every rule, each pair once.</summary>
    public List<OrderRule> Rules { get; set; } = [];
    /// <summary>Things worth knowing that are not rules (a rules.json line that was ignored, and why).</summary>
    public List<string> Notes { get; set; } = [];
    /// <summary>The suggested order (every enabled mod); null when the rules contradict each other.</summary>
    public List<string>? Suggested { get; set; }
    public List<OrderMove> Moves { get; set; } = [];
    /// <summary>The rules that contradict each other (indexes), in a circle; empty when none.</summary>
    public List<int> Cycle { get; set; } = [];
    /// <summary>Problems the suggested order fixes (a mod loading before one it needs).</summary>
    public List<string> Fixed { get; set; } = [];
    /// <summary>Conflicts whose winner the suggested order changes.</summary>
    public List<WinnerChange> Winners { get; set; } = [];
    /// <summary>Rule 7: who wins each real conflict between two mods now, per pair.</summary>
    public List<OrderChoice> Choices { get; set; } = [];
    /// <summary>The scan of the suggested order; null when not run (no moves, a cycle, or a cancelled scan).</summary>
    public OrderCheck? Check { get; set; }

    public int Count(Confidence c) => Moves.Count(m => m.Confidence == c);
}

/// <summary>A conflict as the order sees it: the mods that set different things (each with its value), and how many records it stands for.</summary>
public sealed record Contest(Finding Finding, IReadOnlyList<(string Mod, string Value)> Mods, int Weight);

/// <summary>
/// Load-order rules, the closest order that keeps them, and what it changes. Pure functions of the scan's data (tested on their own); the page's
/// script does the same in the browser for "What if" and preferences.
/// </summary>
public static partial class Ordering
{
    /// <summary>The words for a confidence.</summary>
    public static string Words(Confidence c) => c switch
    {
        Confidence.Required => "required",
        Confidence.Yours => "your rule",
        _ => "likely",
    };

    #region Rules

    /// <summary>
    /// Collects rules, each ordered pair once (reasons joined, the strongest confidence). Rules between a code mod and a data mod are dropped: code mods
    /// make their data changes after every mod file, so their place among data mods does not matter for data (a note says so once per pair).
    /// </summary>
    public sealed class RuleSet(IReadOnlyList<ScannedMod> mods)
    {
        readonly Dictionary<string, ScannedMod> _mods = mods.GroupBy(m => m.Name).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        readonly Dictionary<(string, string), OrderRule> _rules = [];
        public List<string> Notes { get; } = [];

        public bool Has(string name) => _mods.ContainsKey(name);

        public void Add(string before, string after, Confidence confidence, string source, string reason, string? evidence = null, List<string>? records = null)
        {
            if (before == after || !_mods.TryGetValue(before, out var b) || !_mods.TryGetValue(after, out var a)) return;
            if (b.IsCode != a.IsCode)
            {
                string note = $"{(a.IsCode ? a.Name : b.Name)} is a code mod: its place among data mods does not matter for data (its changes come after every mod file), so \"{reason}\" gives no move.";
                if (!Notes.Contains(note)) Notes.Add(note);
                return;
            }
            if (b.IsCode && source != "requirement" && source != "code" && source != "rules.json") return; // between code mods only a declared requirement
            if (!_rules.TryGetValue((before, after), out var rule))
            {
                _rules[(before, after)] = new OrderRule { Before = before, After = after, Confidence = confidence, Source = source, Reason = reason, Evidence = evidence, Records = records };
                return;
            }
            if (!rule.Reason.Contains(reason, StringComparison.Ordinal)) rule.Reason += "; " + reason;
            if (!rule.Source.Split(", ").Contains(source)) rule.Source += ", " + source;
            if (evidence is not null && rule.Evidence?.Contains(evidence, StringComparison.Ordinal) != true)
                rule.Evidence = rule.Evidence is null ? evidence : rule.Evidence + " | " + evidence;
            if (records is not null) rule.Records = [.. (rule.Records ?? []).Concat(records).Distinct()];
            if (confidence < rule.Confidence) rule.Confidence = confidence;
        }

        /// <summary>The rules, in the mods' load order (by the later mod, then the earlier).</summary>
        public List<OrderRule> Rules()
        {
            var at = mods.Select((m, i) => (m.Name, i)).GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.First().i, StringComparer.Ordinal);
            return [.. _rules.Values.OrderBy(r => at[r.After]).ThenBy(r => at[r.Before])];
        }
    }

    /// <summary>Rule 1: a mod loads after every enabled mod its <c>.mod</c> file lists as a requirement; code mods after their declared code dependencies.</summary>
    public static void Requirements(RuleSet rules, IReadOnlyList<ScannedMod> mods, IReadOnlyDictionary<string, List<string>> codeNeeds)
    {
        foreach (var mod in mods)
        {
            foreach (var need in mod.Requires)
                rules.Add(need, mod.Name, Confidence.Required, "requirement", $"{mod.Name} lists {need} as a requirement");
            foreach (var need in codeNeeds.GetValueOrDefault(mod.Name) ?? [])
                rules.Add(need, mod.Name, Confidence.Required, "code", $"{mod.Name}'s code needs {need} (its meitou.json)");
        }
    }

    /// <summary>
    /// Rule 2: a mod that edits (or deletes) records another enabled mod made loads after that mod: a record is made by the mod its id names
    /// (<c>&lt;n&gt;-&lt;mod&gt;.mod</c>). Only edits count: a whole copy of the record (saved with every field, as a merged mod carries it) is a copy,
    /// not an edit, and gives no rule (the maker winning over copies is what the scanner expects).
    /// </summary>
    public static void Creators(RuleSet rules, IReadOnlyList<ScannedMod> mods, IReadOnlyDictionary<string, List<Touch>> touches, Func<string, string> nameOf)
    {
        var pairs = new Dictionary<(int Maker, int Editor), List<string>>();
        var index = mods.Select((m, i) => (m.Name, i)).GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.First().i, StringComparer.Ordinal);
        foreach (var (id, list) in touches)
        {
            if (Conflicts.Owner(id) is not { } maker || !index.TryGetValue(maker, out int m) || !list.Any(t => t.Mod == m)) continue;
            foreach (var t in list)
            {
                if (t.Mod == m || t.Whole && !t.Removed) continue;
                if (!pairs.TryGetValue((m, t.Mod), out var names)) pairs[(m, t.Mod)] = names = [];
                names.Add(nameOf(id));
            }
        }
        foreach (var ((maker, editor), names) in pairs)
        {
            string some = string.Join(", ", names.Distinct().Take(3)) + (names.Count > 3 ? $" and {names.Count - 3} more" : "");
            rules.Add(mods[maker].Name, mods[editor].Name, Confidence.Required, "creator",
                $"{mods[editor].Name} changes {names.Count} record{(names.Count == 1 ? "" : "s")} that {mods[maker].Name} made",
                $"{names.Count} record{(names.Count == 1 ? "" : "s")}: {some}", [.. names.Distinct().Order(StringComparer.OrdinalIgnoreCase)]);
        }
    }

    /// <summary>Rule 4 by name: a mod named as a patch, fix, compatibility or addon for another enabled mod ("LivingWorld ally patch").</summary>
    public static void NamedPatches(RuleSet rules, IReadOnlyList<ScannedMod> mods)
    {
        foreach (var patch in mods)
        foreach (var target in mods)
        {
            if (patch == target) continue;
            string[] patchNames = [patch.Name, patch.Title], targetNames = [target.Name, target.Title];
            if (patchNames.Any(p => p.Length > 0 && targetNames.Any(t => t.Length > 0 && Conflicts.NamedPatch(p, t))))
                rules.Add(target.Name, patch.Name, Confidence.Likely, "patch-name", $"{patch.Name} is by its name a patch for {target.Name}");
        }
    }

    /// <summary>
    /// Rules 4 and 5 from a mod's description: "a patch for X" (rule 4), and "load this after X", "place it below X", "X must be loaded before this"
    /// (rule 5). X must be another enabled mod, named by its file name or Workshop title (4 letters or more); a sentence with a "not" is skipped. The
    /// sentence is kept as the evidence, so a misreading shows.
    /// </summary>
    public static void Described(RuleSet rules, ScannedMod self, string description, IReadOnlyList<ScannedMod> mods)
    {
        if (description.Length == 0) return;
        var names = mods.Where(m => m != self)
            .SelectMany(m => new[] { (Mod: m, Text: Plain(m.Name)), (Mod: m, Text: Plain(m.Title)) })
            .Where(x => x.Text.Length >= 4 && x.Text.Any(char.IsLetter)).DistinctBy(x => (x.Mod.Name, x.Text))
            .OrderByDescending(x => x.Text.Length).ToList();
        string selfName = Plain(self.Name), selfTitle = Plain(self.Title);

        string text = Tags().Replace(Links().Replace(description, " "), " ");
        foreach (string raw in Sentences().Split(text))
        {
            string sentence = " " + Plain(raw) + " ";
            if (sentence.Length < 8) continue;
            bool negative = Negation().IsMatch(sentence);
            var taken = new List<(int From, int To)>();
            foreach (var (mod, name) in names)
            {
                for (int at = sentence.IndexOf(" " + name + " ", StringComparison.Ordinal); at >= 0; at = sentence.IndexOf(" " + name + " ", at + 1, StringComparison.Ordinal))
                {
                    int from = at + 1, to = at + 1 + name.Length;
                    if (taken.Any(t => from < t.To && to > t.From)) continue; // part of a longer name already found
                    taken.Add((from, to));
                    string before = sentence[..from], after = sentence[to..];
                    string quote = "\"" + Short(raw.Trim(), 220) + "\"";

                    if (PatchFor().Match(before) is { Success: true } && !negative)
                        rules.Add(mod.Name, self.Name, Confidence.Likely, "patch-description",
                            $"{self.Name}'s description says it is a patch or addon for {mod.Name}", quote);

                    if (LoadBefore().Match(before) is { Success: true } lb && !negative && Subject(before[..lb.Index], names, selfName, selfTitle)
                        && (!lb.Groups["mid"].Success || names.Any(x => x.Text == lb.Groups["mid"].Value.Trim(' ', ','))))
                    {
                        bool later = Later(lb.Groups["dir"].Value);
                        if (later) rules.Add(mod.Name, self.Name, Confidence.Likely, "description", $"{self.Name}'s description says to load it after {mod.Name}", quote);
                        else rules.Add(self.Name, mod.Name, Confidence.Likely, "description", $"{self.Name}'s description says to load it before {mod.Name}", quote);
                    }
                    else if (LoadAfter().Match(after) is { Success: true } la && !negative && IsSelf(la.Groups["who"].Value, selfName, selfTitle))
                    {
                        bool later = Later(la.Groups["dir"].Value);
                        if (later) rules.Add(self.Name, mod.Name, Confidence.Likely, "description", $"{self.Name}'s description says {mod.Name} loads after it", quote);
                        else rules.Add(mod.Name, self.Name, Confidence.Likely, "description", $"{self.Name}'s description says {mod.Name} loads before it", quote);
                    }
                }
            }
        }
    }

    static bool Later(string direction) => direction is "after" or "below" or "under" or "underneath" or "beneath" or "lower than";

    /// <summary>Whether the words before "load ... after X" are about the mod itself ("this mod should be", "it", nothing), not another mod.</summary>
    static bool Subject(string before, List<(ScannedMod Mod, string Text)> names, string selfName, string selfTitle)
    {
        int comma = before.LastIndexOf(" , ", StringComparison.Ordinal);
        string clause = " " + (comma >= 0 ? before[(comma + 3)..] : before).Trim() + " ";
        return !names.Any(n => clause.Contains(" " + n.Text + " ", StringComparison.Ordinal))
            || (selfName.Length > 0 && clause.Contains(" " + selfName + " ", StringComparison.Ordinal))
            || (selfTitle.Length > 0 && clause.Contains(" " + selfTitle + " ", StringComparison.Ordinal));
    }

    static bool IsSelf(string who, string selfName, string selfTitle) =>
        who is "this" or "this mod" or "it" or "me" or "mine" or "my mod" || who == selfName || (selfTitle.Length > 0 && who == selfTitle);

    /// <summary>Lower case, letters and digits only, words separated by one space (commas kept as " , " to mark clauses).</summary>
    public static string Plain(string text)
    {
        var chars = new System.Text.StringBuilder(text.Length);
        foreach (char ch in text.ToLowerInvariant())
        {
            if (char.IsLetterOrDigit(ch)) chars.Append(ch);
            else if (ch == ',') chars.Append(" , ");
            else if (ch == '\'' || ch == '’') continue; // don't -> dont
            else chars.Append(' ');
        }
        return Spaces().Replace(chars.ToString(), " ").Trim();
    }

    static string Short(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    [GeneratedRegex(@"\[/?[a-z*][^\]]{0,200}\]", RegexOptions.IgnoreCase)]
    private static partial Regex Tags();
    [GeneratedRegex(@"https?://\S+", RegexOptions.IgnoreCase)]
    private static partial Regex Links();
    [GeneratedRegex(@"(?<=[.!?;:])\s+|\r?\n")]
    private static partial Regex Sentences();
    [GeneratedRegex(@"\s+")]
    private static partial Regex Spaces();
    [GeneratedRegex(@" (not|dont|doesnt|never|shouldnt|cant|cannot|without|no need|isnt|arent|wont) ")]
    private static partial Regex Negation();
    [GeneratedRegex(@"\b(patch|patches|fix|addon|add on|submod|sub mod|expansion) (for|to|of) (the )?(mod )?$")]
    private static partial Regex PatchFor();
    [GeneratedRegex(@"\b(load|loaded|loading|loads|place|placed|put|order|ordered|sort|sorted)( \w+){0,3}? (?<dir>after|below|under|underneath|beneath|lower than|before|above|higher than|ahead of) (the )?(mod )?((?<mid>[a-z0-9 ]{3,80}?) (and|,) (the )?)?$")]
    private static partial Regex LoadBefore();
    [GeneratedRegex(@"^ ((must|should|needs to|has to|have to|is to|is) )?(be )?(loaded|load|loads|placed|put|go|goes) (?<dir>after|below|under|before|above) (?<who>this mod|this|it|me|mine|my mod|[a-z0-9 ]{4,60}?)( |$)")]
    private static partial Regex LoadAfter();

    /// <summary>
    /// Rule 6: the player's rules.json, <c>{"rules":[{"mod":"X","after":"Y","reason":"..."}]}</c> ("before" also works). A rule naming a mod that is
    /// not enabled, or that cannot be read, is a note, not an error. A missing file is no rules.
    /// </summary>
    public static void UserRules(RuleSet rules, string? path, IReadOnlyList<ScannedMod> mods)
    {
        if (path is null || !File.Exists(path)) return;
        string Name(string? text) => text is null ? "" : mods.FirstOrDefault(m => m.Name == text)?.Name
            ?? mods.FirstOrDefault(m => string.Equals(m.Name, text, StringComparison.OrdinalIgnoreCase) || string.Equals(m.Title, text, StringComparison.OrdinalIgnoreCase))?.Name ?? "";
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (!doc.RootElement.TryGetProperty("rules", out var list) || list.ValueKind != JsonValueKind.Array)
            {
                rules.Notes.Add("rules.json has no \"rules\" list, so it gives no rules.");
                return;
            }
            int n = 0;
            foreach (var item in list.EnumerateArray())
            {
                n++;
                string? Get(string key) => item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
                string? mod = Get("mod"), after = Get("after"), before = Get("before"), reason = Get("reason");
                string other = after ?? before ?? "";
                if (mod is null || other.Length == 0)
                {
                    rules.Notes.Add($"rules.json rule {n} needs \"mod\" and \"after\" (or \"before\"): ignored.");
                    continue;
                }
                string m = Name(mod), o = Name(other);
                if (m.Length == 0 || o.Length == 0)
                {
                    rules.Notes.Add($"rules.json rule {n} names {(m.Length == 0 ? mod : other)}, which is not an enabled mod: ignored.");
                    continue;
                }
                string why = $"your rule {n}: {m} {(after is not null ? "after" : "before")} {o}" + (string.IsNullOrWhiteSpace(reason) ? "" : $" ({reason.Trim()})");
                if (after is not null) rules.Add(o, m, Confidence.Yours, "rules.json", why);
                else rules.Add(m, o, Confidence.Yours, "rules.json", why);
            }
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            rules.Notes.Add("rules.json could not be read, so it gives no rules: " + e.Message);
        }
    }

    /// <summary>The empty rules file the game mod makes when there is none, and the example next to it (never read).</summary>
    public const string EmptyRules = "{\n  \"rules\": []\n}\n";
    public const string ExampleRules = "{\n  \"rules\": [\n    { \"mod\": \"Some patch\", \"after\": \"The mod it patches\", \"reason\": \"why you want this\" },\n"
        + "    { \"mod\": \"Some mod\", \"before\": \"Another mod\", \"reason\": \"before works too\" }\n  ]\n}\n";

    #endregion

    #region Order

    /// <summary>The closest order: <see cref="Order"/> (positions to mod indexes) or null on a cycle (<see cref="Cycle"/>: edge indexes along it).</summary>
    public sealed record Solution(int[]? Order, List<int> Cycle, HashSet<int> Moved);

    /// <summary>
    /// The order of <paramref name="n"/> mods (now in index order) that keeps every edge (Before loads before After) and moves the fewest mods:
    /// the mods that stay form the largest set with no pair the edges want the other way round (a largest antichain, by Dilworth and König), and the
    /// others are put back one by one where the edges need them, each as early as it can go. Among equally few moves, when there are few candidates,
    /// the one with the lowest <paramref name="cost"/> (conflict winners changed), then the least distance moved. A cycle gives no order.
    /// </summary>
    public static Solution Solve(int n, IReadOnlyList<(int Before, int After)> edges, Func<int[], int>? cost = null)
    {
        var cycle = FindCycle(n, edges);
        if (cycle.Count > 0) return new(null, cycle, []);

        var succ = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        foreach (var (b, a) in edges) if (b != a) succ[b].Add(a);
        var reach = Closure(n, succ);

        // Q: u must load before v, but v is above u now. The mods that stay can hold no such pair.
        var q = new List<int>[n];
        var pairs = new List<(int U, int V)>();
        for (int u = 0; u < n; u++)
        {
            q[u] = [];
            for (int v = 0; v < u; v++)
                if (reach[u][v]) { q[u].Add(v); pairs.Add((u, v)); }
        }
        if (pairs.Count == 0) return new([.. Enumerable.Range(0, n)], [], []);

        var moved = KonigMoved(n, q);
        int[] best = Build(n, edges, moved);
        var involved = pairs.SelectMany(p => new[] { p.U, p.V }).Distinct().OrderByDescending(x => x).ToList();
        if (cost is not null && involved.Count <= 22 && moved.Count < involved.Count)
        {
            long combinations = Choose(involved.Count, moved.Count);
            if (combinations <= 20000)
            {
                (int Cost, int Distance) bestScore = (cost(best), Distance(best));
                foreach (var pick in Combinations(involved, moved.Count))
                {
                    var set = pick.ToHashSet();
                    if (pairs.Any(p => !set.Contains(p.U) && !set.Contains(p.V))) continue;
                    int[] order = Build(n, edges, set);
                    var score = (cost(order), Distance(order));
                    if (score.CompareTo(bestScore) < 0) { bestScore = score; best = order; moved = set; }
                }
            }
        }
        return new(best, [], moved);
    }

    static int Distance(int[] order)
    {
        int d = 0;
        for (int i = 0; i < order.Length; i++) d += Math.Abs(order[i] - i);
        return d;
    }

    static long Choose(int n, int k)
    {
        long r = 1;
        for (int i = 1; i <= k; i++) { r = r * (n - k + i) / i; if (r > 1_000_000) return r; }
        return r;
    }

    static IEnumerable<int[]> Combinations(List<int> items, int k)
    {
        var at = Enumerable.Range(0, k).ToArray();
        while (true)
        {
            yield return [.. at.Select(i => items[i])];
            int j = k - 1;
            while (j >= 0 && at[j] == items.Count - k + j) j--;
            if (j < 0) yield break;
            at[j]++;
            for (int x = j + 1; x < k; x++) at[x] = at[x - 1] + 1;
        }
    }

    /// <summary>Which mods each mod must load before, directly or through others (the edges have no cycle).</summary>
    static bool[][] Closure(int n, List<int>[] succ)
    {
        var reach = new bool[n][];
        var state = new byte[n];
        void Visit(int u)
        {
            // Iterative depth first, children before parents.
            var stack = new Stack<(int Node, int Next)>();
            stack.Push((u, 0));
            state[u] = 1;
            while (stack.Count > 0)
            {
                var (node, next) = stack.Pop();
                if (next < succ[node].Count)
                {
                    stack.Push((node, next + 1));
                    int v = succ[node][next];
                    if (state[v] == 0) { state[v] = 1; stack.Push((v, 0)); }
                    continue;
                }
                var r = new bool[n];
                foreach (int v in succ[node]) { r[v] = true; for (int w = 0; w < n; w++) if (reach[v][w]) r[w] = true; }
                reach[node] = r;
                state[node] = 2;
            }
        }
        for (int u = 0; u < n; u++) if (state[u] == 0) Visit(u);
        return reach;
    }

    /// <summary>The mods to move: those outside a largest antichain of Q, from a maximum matching and König's cover.</summary>
    static HashSet<int> KonigMoved(int n, List<int>[] q)
    {
        var matchR = Enumerable.Repeat(-1, n).ToArray();
        var matchL = Enumerable.Repeat(-1, n).ToArray();
        for (int u = 0; u < n; u++)
        {
            if (q[u].Count == 0) continue;
            var seen = new bool[n];
            Augment(u, q, matchL, matchR, seen);
        }
        // Z: unmatched left vertices and all reachable by alternating paths (left -> right by any edge, right -> left by the matching).
        var zl = new bool[n];
        var zr = new bool[n];
        var queue = new Queue<int>();
        for (int u = 0; u < n; u++) if (matchL[u] < 0) { zl[u] = true; queue.Enqueue(u); }
        while (queue.Count > 0)
        {
            int u = queue.Dequeue();
            foreach (int v in q[u])
            {
                if (zr[v]) continue;
                zr[v] = true;
                int w = matchR[v];
                if (w >= 0 && !zl[w]) { zl[w] = true; queue.Enqueue(w); }
            }
        }
        // Cover = (L not in Z) + (R in Z); the antichain is every mod with neither side in the cover.
        var moved = new HashSet<int>();
        for (int v = 0; v < n; v++) if (!zl[v] || zr[v]) moved.Add(v);
        return moved;
    }

    static bool Augment(int u, List<int>[] q, int[] matchL, int[] matchR, bool[] seen)
    {
        foreach (int v in q[u])
        {
            if (seen[v]) continue;
            seen[v] = true;
            if (matchR[v] < 0 || Augment(matchR[v], q, matchL, matchR, seen))
            {
                matchR[v] = u;
                matchL[u] = v;
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// The order: the mods that stay keep their order, every edge holds, and among the mods free to go each goes by its place now (lowest first), so
    /// a moved mod lands just below the mod it must follow, or just above the one it must precede.
    /// </summary>
    static int[] Build(int n, IReadOnlyList<(int Before, int After)> edges, HashSet<int> moved)
    {
        var succ = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        var indegree = new int[n];
        void Edge(int b, int a) { if (b == a) return; succ[b].Add(a); indegree[a]++; }
        foreach (var (b, a) in edges) Edge(b, a);
        int last = -1;
        for (int i = 0; i < n; i++)
        {
            if (moved.Contains(i)) continue;
            if (last >= 0) Edge(last, i);
            last = i;
        }
        var ready = new PriorityQueue<int, int>();
        for (int i = 0; i < n; i++) if (indegree[i] == 0) ready.Enqueue(i, i);
        var order = new List<int>(n);
        while (ready.TryDequeue(out int u, out _))
        {
            order.Add(u);
            foreach (int v in succ[u]) if (--indegree[v] == 0) ready.Enqueue(v, v);
        }
        return order.Count == n ? [.. order] : Build(n, edges, [.. Enumerable.Range(0, n)]);
    }

    /// <summary>The edges along one cycle (indexes into <paramref name="edges"/>), or none.</summary>
    public static List<int> FindCycle(int n, IReadOnlyList<(int Before, int After)> edges)
    {
        var outgoing = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        for (int e = 0; e < edges.Count; e++) if (edges[e].Before != edges[e].After) outgoing[edges[e].Before].Add(e);
        var state = new byte[n];
        var via = new int[n];
        for (int start = 0; start < n; start++)
        {
            if (state[start] != 0) continue;
            var stack = new Stack<(int Node, int Next)>();
            stack.Push((start, 0));
            state[start] = 1;
            via[start] = -1;
            while (stack.Count > 0)
            {
                var (node, next) = stack.Pop();
                if (next >= outgoing[node].Count) { state[node] = 2; continue; }
                stack.Push((node, next + 1));
                int e = outgoing[node][next], to = edges[e].After;
                if (state[to] == 0) { state[to] = 1; via[to] = e; stack.Push((to, 0)); }
                else if (state[to] == 1)
                {
                    var cycle = new List<int> { e };
                    for (int at = node; at != to; at = edges[via[at]].Before) cycle.Add(via[at]);
                    cycle.Reverse();
                    return cycle;
                }
            }
        }
        return [];
    }

    #endregion

    #region Advice

    /// <summary>
    /// The conflicts load order decides: real (not code mods' changes), list, deleted-and-edited, replaced-whole and expected findings; each with the
    /// mods that set something (their values when the finding has them) and the records it stands for.
    /// </summary>
    public static List<Contest> Contests(IEnumerable<Finding> findings) =>
    [
        .. findings.Where(f => f.Kind != "code-override" && f.Category is Category.RealConflict or Category.ListConflict or Category.DeletedAndEdited
                or Category.ReplacedWhole or Category.Expected)
            .Select(f => new Contest(f, f.Values is { Count: > 0 } v
                ? [.. v.DistinctBy(x => x.Mod).Select(x => (x.Mod, x.Value))]
                : [.. f.Mods.Distinct().Select(m => (m, m))], Math.Max(1, f.Grouped)))
            .Where(c => c.Mods.Count >= 2),
    ];

    /// <summary>The contestant that loads last in <paramref name="position"/> (mod name to place); the winner.</summary>
    static (string Mod, string Value) WinnerIn(Contest c, IReadOnlyDictionary<string, int> position) =>
        c.Mods.Where(m => position.ContainsKey(m.Mod)).MaxBy(m => position[m.Mod]);

    /// <summary>
    /// The advice: the closest order that keeps every rule, its moves with their reasons, what it fixes and whose conflicts it hands to another mod,
    /// and per pair of mods who wins their real conflicts now. Rules that contradict each other give no order, only the cycle.
    /// </summary>
    public static OrderAdvice Advise(IReadOnlyList<ScannedMod> mods, IReadOnlyList<Finding> findings, List<OrderRule> rules, List<string> notes)
    {
        var advice = new OrderAdvice { Rules = rules, Notes = notes };
        int n = mods.Count;
        var index = mods.Select((m, i) => (m.Name, i)).GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.First().i, StringComparer.Ordinal);
        var edges = rules.Select(r => (index[r.Before], index[r.After])).ToList();
        var contests = Contests(findings);
        var now = index.ToDictionary(x => x.Key, x => x.Value, StringComparer.Ordinal);
        var winnersNow = contests.Select(c => WinnerIn(c, now)).ToList();

        int Changed(int[] order)
        {
            var pos = new Dictionary<string, int>(StringComparer.Ordinal);
            for (int i = 0; i < order.Length; i++) pos[mods[order[i]].Name] = i;
            int changed = 0;
            for (int i = 0; i < contests.Count; i++)
                if (WinnerIn(contests[i], pos) is var w && w.Mod != winnersNow[i].Mod && w.Value != winnersNow[i].Value) changed += contests[i].Weight;
            return changed;
        }

        var solution = Solve(n, edges, Changed);
        Choices(advice, mods, contests, winnersNow, edges);
        if (solution.Order is null)
        {
            advice.Cycle = solution.Cycle;
            return advice;
        }

        int[] order = solution.Order;
        advice.Suggested = [.. order.Select(i => mods[i].Name)];
        var newPos = new int[n];
        for (int i = 0; i < n; i++) newPos[order[i]] = i;
        foreach (int p in Enumerable.Range(0, n).Where(i => solution.Moved.Contains(order[i])))
        {
            int m = order[p];
            var broken = Enumerable.Range(0, rules.Count).Where(r => (edges[r].Item1 == m || edges[r].Item2 == m) && edges[r].Item1 > edges[r].Item2).ToList();
            var because = broken.Count > 0 ? broken
                : [.. Enumerable.Range(0, rules.Count).Where(r => (edges[r].Item1 == m && solution.Moved.Contains(edges[r].Item2)) || (edges[r].Item2 == m && solution.Moved.Contains(edges[r].Item1)))];
            string? below = p == 0 ? null : mods[order[p - 1]].Name;
            string reason = because.Count > 0
                ? string.Join("; ", because.Select(r => rules[r].Reason))
                : "to keep the order of the mods it sits between after the other moves";
            advice.Moves.Add(new OrderMove
            {
                Mod = mods[m].Name, From = m + 1, To = p + 1, Below = below,
                Confidence = because.Count > 0 ? because.Min(r => rules[r].Confidence) : Confidence.Likely,
                Rules = because, Reason = reason,
            });
        }

        var pos = advice.Suggested.Select((name, i) => (name, i)).ToDictionary(x => x.name, x => x.i, StringComparer.Ordinal);
        for (int i = 0; i < contests.Count; i++)
        {
            var w = WinnerIn(contests[i], pos);
            if (w.Mod == winnersNow[i].Mod || w.Value == winnersNow[i].Value) continue;
            advice.Winners.Add(new WinnerChange
            {
                Title = contests[i].Finding.Title, Category = contests[i].Finding.Category, Count = contests[i].Weight, From = winnersNow[i].Mod, To = w.Mod,
            });
        }
        foreach (var f in findings.Where(f => f.Kind == "requirement-later" && f.Mods.Count == 2))
            if (pos.TryGetValue(f.Mods[0], out int a) && pos.TryGetValue(f.Mods[1], out int b) && b < a) advice.Fixed.Add(f.Title);
        return advice;
    }

    /// <summary>Rule 7: per pair of mods, how many real or list conflicts the later one wins now, and whether loading the other later would break a rule.</summary>
    static void Choices(OrderAdvice advice, IReadOnlyList<ScannedMod> mods, List<Contest> contests, List<(string Mod, string Value)> winners,
        List<(int, int)> edges)
    {
        var index = mods.Select((m, i) => (m.Name, i)).GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.First().i, StringComparer.Ordinal);
        var pairs = new Dictionary<(string, string), List<string>>();
        for (int i = 0; i < contests.Count; i++)
        {
            var c = contests[i];
            if (c.Finding.Category is not (Category.RealConflict or Category.ListConflict)) continue;
            foreach (var (mod, value) in c.Mods)
            {
                if (mod == winners[i].Mod || value == winners[i].Value) continue;
                if (!pairs.TryGetValue((winners[i].Mod, mod), out var list)) pairs[(winners[i].Mod, mod)] = list = [];
                list.Add(c.Finding.Title);
            }
        }
        foreach (var ((winner, other), titles) in pairs.OrderByDescending(p => p.Value.Count).ThenBy(p => p.Key.Item1, StringComparer.Ordinal))
        {
            advice.Choices.Add(new OrderChoice
            {
                Winner = winner, Other = other, Count = titles.Count,
                Examples = string.Join("; ", titles.Take(3)) + (titles.Count > 3 ? $"; and {titles.Count - 3} more" : ""),
                Blocked = index.TryGetValue(other, out int o) && index.TryGetValue(winner, out int w) ? Path(o, w, edges) : [],
            });
        }
    }

    /// <summary>The rules (edge indexes) that make <paramref name="from"/> load before <paramref name="to"/>, along a shortest chain; empty when none.</summary>
    public static List<int> Path(int from, int to, List<(int Before, int After)> edges)
    {
        var via = new Dictionary<int, int> { [from] = -1 };
        var queue = new Queue<int>([from]);
        while (queue.Count > 0)
        {
            int u = queue.Dequeue();
            for (int e = 0; e < edges.Count; e++)
            {
                if (edges[e].Before != u || via.ContainsKey(edges[e].After)) continue;
                via[edges[e].After] = e;
                if (edges[e].After == to)
                {
                    var path = new List<int>();
                    for (int at = to; via[at] >= 0; at = edges[via[at]].Before) path.Add(via[at]);
                    path.Reverse();
                    return path;
                }
                queue.Enqueue(edges[e].After);
            }
        }
        return [];
    }

    /// <summary>The cycle in plain words: "A must load after B (reason), B must load after A (reason)".</summary>
    public static string CycleText(OrderAdvice advice) =>
        string.Join("; ", advice.Cycle.Select(i => advice.Rules[i]).Select(r => $"{r.After} must load after {r.Before} ({Words(r.Confidence)}: {r.Reason})"));

    /// <summary>
    /// What changes from <paramref name="before"/> to <paramref name="after"/> (the same mods scanned in the current and in the suggested order):
    /// findings gone and new, and per record the findings that change (category, field, winner). Code mods' changes are left out (the check runs
    /// without the running game's data), and so are same-value overlaps (harmless whichever order).
    /// </summary>
    public static void Compare(OrderCheck check, IReadOnlyList<Finding> before, IReadOnlyList<Finding> after)
    {
        // Same-value overlaps are harmless in any order (only which of the agreeing mods comes last changes), so they are left out.
        static bool Counted(Finding f) => f.Kind != "code-override" && f.Category is not (Category.CodeChanges or Category.SameValue);
        static string Line(Finding f) => $"{Core.Words.Of(f.Category)}: {f.Field}{(f.Winner is null ? "" : $", {f.Winner} wins")}";
        var b = before.Where(Counted).ToList();
        var a = after.Where(Counted).ToList();
        foreach (var gone in b.Where(f => f.Record is null).ExceptBy(a.Where(f => f.Record is null).Select(f => f.Id), f => f.Id)) check.Gone.Add(gone.Title);
        foreach (var added in a.Where(f => f.Record is null).ExceptBy(b.Where(f => f.Record is null).Select(f => f.Id), f => f.Id)) check.New.Add(added.Title);
        var was = b.Where(f => f.Record is not null).ToLookup(f => f.Record!);
        var now = a.Where(f => f.Record is not null).ToLookup(f => f.Record!);
        foreach (string record in was.Select(g => g.Key).Union(now.Select(g => g.Key)).Order(StringComparer.Ordinal))
        {
            var x = was[record].Select(Line).Order(StringComparer.Ordinal).ToList();
            var y = now[record].Select(Line).Order(StringComparer.Ordinal).ToList();
            if (x.SequenceEqual(y)) continue;
            string name = was[record].Concat(now[record]).First().RecordName ?? record;
            var lost = x.Except(y).ToList();
            var got = y.Except(x).ToList();
            check.Changed.Add($"{name}: " + string.Join("; ", lost.Select(l => "was " + l).Concat(got.Select(g => "now " + g))));
        }
    }

    #endregion
}
