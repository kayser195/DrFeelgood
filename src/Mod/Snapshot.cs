using System.Globalization;
using DrFeelgood.Core;

namespace DrFeelgood;

/// <summary>
/// One page of a "one at a time" view: where it is ("Problem 2 of 6 (part 1/2)") and its lines, each at most <see cref="Lines.Max"/> characters.
/// </summary>
public sealed record Shown(string Position, IReadOnlyList<string> Lines);

/// <summary>
/// What the Mods page shows of one scan result, cut into short lines (the page's value boxes draw one line and do not wrap), worked out once off the
/// interface thread and then only read. Every finding the page shows has its headline, title, explanation and advice in full; a finding longer
/// than <see cref="DetailRows"/> lines goes on several parts, so nothing is cut.
/// </summary>
public sealed class Snapshot
{
    /// <summary>Lines of one page of a "one at a time" view.</summary>
    public const int DetailRows = 24;
    /// <summary>The conflicts the page shows (the report holds every one).</summary>
    public const int TopConflicts = 10;
    /// <summary>Findings shown in full per mod in "one mod at a time" (the report holds every one).</summary>
    public const int FindingsPerMod = 5;
    /// <summary>Lines of the summary at most: up to four per category (its count, its split by importance) and the mods and time.</summary>
    public const int SummaryRows = 40;

    /// <summary>The result.</summary>
    public ScanResult Result { get; }

    /// <summary>When the scan finished, in local time.</summary>
    public string When { get; }

    /// <summary>The counts: mods, time, and every category's count with its split by importance.</summary>
    public IReadOnlyList<string> Summary { get; }

    /// <summary>The plain-language summary (the same as the report's first section).</summary>
    public PlainSummary Plain { get; }

    /// <summary>
    /// The plain-language summary as pages: the verdict and its reason, "Fix these", "Worth a look", the load order and what can be ignored, each
    /// point kept whole on one page when it fits.
    /// </summary>
    public IReadOnlyList<Shown> PlainPages { get; }

    /// <summary>The can't-load findings, one at a time.</summary>
    public IReadOnlyList<Shown> CantLoad { get; }

    /// <summary>The top conflicts, one at a time, without and with cosmetic ones.</summary>
    public IReadOnlyList<Shown> Conflicts { get; }

    /// <inheritdoc cref="Conflicts"/>
    public IReadOnlyList<Shown> ConflictsWithCosmetic { get; }

    /// <summary>The mods that have findings worth a look (not only same values or expected ones), in load order, without and with cosmetic ones.</summary>
    public IReadOnlyList<Shown> Mods { get; }

    /// <inheritdoc cref="Mods"/>
    public IReadOnlyList<Shown> ModsWithCosmetic { get; }

    /// <summary>The limits of this scan that are not among the fixed ones the page's hint already states (<see cref="Scan.LimitsInGame"/>).</summary>
    public IReadOnlyList<string> Limits { get; }

    /// <summary>Rows for the load-order summary.</summary>
    public const int OrderRows = 12;

    /// <summary>The load-order summary: moves by confidence, winners that would change, what it fixes; or that all is in order, or the contradiction.</summary>
    public IReadOnlyList<string> Order { get; }

    /// <summary>The suggested moves one at a time (or, when the rules contradict each other, the rules in the circle).</summary>
    public IReadOnlyList<Shown> Moves { get; }

    /// <summary>A short line for the notice: the counts that matter.</summary>
    public string Notice { get; }

    public Snapshot(ScanResult result)
    {
        Result = result;
        var counts = Report.Counts(result);
        int Count(Category c) => counts[c].Values.Sum();

        When = DateTime.TryParse(result.Finished, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var at)
            ? at.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : result.Finished;

        var summary = Lines.Wrap($"{result.Mods.Count} mods scanned in {result.Seconds.ToString("0.0", CultureInfo.InvariantCulture)} s.");
        if (result.Cancelled) summary.AddRange(Lines.Wrap("Cancelled: the counts are incomplete."));
        foreach (var category in Enum.GetValues<Category>())
        {
            summary.AddRange(Lines.Wrap($"{Words.Of(category)}: {Report.CountText(result, category)}"));
            var split = counts[category].Where(x => x.Value > 0).ToList();
            if (split.Count > 0 && Count(category) > 0)
                summary.AddRange(Lines.Wrap("(" + string.Join(", ", split.Select(x => $"{x.Value:N0} {x.Key.ToString().ToLowerInvariant()}")) + ")"));
        }
        Summary = summary;

        Plain = PlainSummary.Of(result);
        PlainPages = PlainPaged(Plain);

        CantLoad = Pages("Problem", [.. Core.Scan.Sorted(result.Findings.Where(f => f.Category == Category.CantLoad))]);

        Category[] serious = [Category.RealConflict, Category.ListConflict, Category.DeletedAndEdited, Category.ReplacedWhole];
        // In the report's order (Scan.Rank): values put back to the original game's first, then deletions and gameplay conflicts, cosmetic ones
        // last. By-design groups (changes by code mods, expected, same value) are never among them.
        var conflicts = Core.Scan.Sorted(result.Findings.Where(f => serious.Contains(f.Category))).ToList();
        Conflicts = Pages("Conflict", [.. conflicts.Where(f => f.Importance != Importance.Cosmetic).Take(TopConflicts)]);
        ConflictsWithCosmetic = Pages("Conflict", [.. conflicts.Take(TopConflicts)]);

        Mods = ModPages(result, cosmetic: false);
        ModsWithCosmetic = ModPages(result, cosmetic: true);

        string[] fixedLimits = [Scan.LimitCodeLive, Scan.LimitPrograms, Scan.LimitFiles, Scan.LimitExpected, Scan.LimitImportance];
        Limits = [.. result.Limits.Where(l => !fixedLimits.Contains(l)).SelectMany(l => Lines.Wrap(l))];

        (Order, Moves) = LoadOrder(result.LoadOrder);

        Notice = $"Dr Feelgood: {Plain.Headline} See Mod Settings > Dr Feelgood, or the full report.";
    }

    /// <summary>
    /// The plain summary on at most three pages of at most <see cref="DetailRows"/> rows: 1 the verdict, the counts and the load order; 2 "Fix
    /// these", one short action each (at most <see cref="PlainSummary.PageMax"/>, then how many more); 3 "Worth a look", titles only (as many), and
    /// the ignore counts. A page with nothing on it is left out. The long wording is in the full report.
    /// </summary>
    static List<Shown> PlainPaged(PlainSummary plain)
    {
        var pages = new List<List<string>>();

        var first = new List<string>();
        first.AddRange(Lines.Wrap(plain.Headline));
        foreach (string line in plain.Counts) first.AddRange(Lines.Wrap(line));
        first.Add("");
        first.AddRange(Lines.Wrap("Load order: " + plain.LoadOrder));
        pages.Add(Cap(first));

        int fixTotal = plain.Fix.Count + plain.FixMore;
        if (fixTotal > 0)
            pages.Add(Listed("FIX THESE", plain.Fix.Select(p => $"{Lines.Fit(p.Mod, 46)}: {p.Short}"), fixTotal, []));

        int lookTotal = plain.Look.Count + plain.LookMore;
        var ignore = plain.IgnoreShort.Count > 0 ? ["", "YOU CAN IGNORE", .. plain.IgnoreShort.SelectMany(l => Lines.Wrap(l))] : new List<string>();
        if (lookTotal > 0 || ignore.Count > 0)
            pages.Add(Listed(lookTotal > 0 ? "WORTH A LOOK" : "", plain.Look.Select(p => p.Title), lookTotal, ignore));

        return [.. pages.Select((p, i) => new Shown(pages.Count == 1 ? "Summary" : $"Summary page {i + 1} of {pages.Count}", p))];
    }

    /// <summary>
    /// A heading, numbered items (at most <see cref="PlainSummary.PageMax"/>, fewer if they would not fit with <paramref name="tail"/>), "And N more:
    /// see the report." for the rest of <paramref name="total"/>, then <paramref name="tail"/>; never more than <see cref="DetailRows"/> rows.
    /// </summary>
    static List<string> Listed(string heading, IEnumerable<string> items, int total, List<string> tail)
    {
        var page = heading.Length > 0 ? new List<string> { heading } : [];
        if (heading.Length == 0 && tail.Count > 0 && tail[0].Length == 0) tail = tail.Skip(1).ToList();
        int shown = 0;
        foreach (string item in items.Take(PlainSummary.PageMax))
        {
            var rows = Lines.Wrap($"{shown + 1}. {item}");
            int more = total - shown - 1 > 0 ? Lines.Wrap($"And {total - shown - 1} more: see the report.").Count : 0;
            if (page.Count + rows.Count + more + tail.Count > DetailRows) break;
            page.AddRange(rows);
            shown++;
        }
        if (total > shown) page.AddRange(Lines.Wrap($"And {total - shown} more: see the report."));
        page.AddRange(tail);
        return Cap(page);
    }

    /// <summary>At most <see cref="DetailRows"/> rows.</summary>
    static List<string> Cap(List<string> rows) => rows.Count <= DetailRows ? rows : rows.Take(DetailRows).ToList();

    /// <summary>The load-order group's summary lines and its pages (see <see cref="Order"/>, <see cref="Moves"/>).</summary>
    static (List<string> Summary, List<Shown> Pages) LoadOrder(OrderAdvice? advice)
    {
        var lines = new List<string>();
        var pages = new List<Shown>();
        if (advice is null)
        {
            lines.AddRange(Lines.Wrap("This result has no load order suggestions: press Scan my mods again."));
            return (lines, pages);
        }

        int required = advice.Rules.Count(r => r.Confidence == Confidence.Required), likely = advice.Rules.Count(r => r.Confidence == Confidence.Likely),
            yours = advice.Rules.Count(r => r.Confidence == Confidence.Yours);
        string rules = $"{advice.Rules.Count} rule{(advice.Rules.Count == 1 ? "" : "s")} ({required} required, {likely} likely"
            + (yours > 0 ? $", {yours} yours" : "") + ")";
        if (advice.Cycle.Count > 0)
        {
            lines.AddRange(Lines.Wrap($"No order suggested: {advice.Cycle.Count} rules contradict each other in a circle. Each is shown below."));
            for (int i = 0; i < advice.Cycle.Count; i++)
            {
                var r = advice.Rules[advice.Cycle[i]];
                var rl = new List<string> { Lines.Fit($"{r.After} after {r.Before}") };
                rl.AddRange(Lines.Wrap($"{r.After} must load after {r.Before}."));
                rl.AddRange(Lines.Wrap("Why: " + r.Reason + "."));
                rl.AddRange(Lines.Wrap("Confidence: " + Ordering.Words(r.Confidence) + (r.Source.Contains("description") ? ", from a description: check it" : "") + "."));
                pages.AddRange(Parts($"Rule {i + 1} of {advice.Cycle.Count}", rl, null));
            }
            lines.AddRange(Lines.Wrap("Fix one of these rules (rules.json, or the mods) and scan again."));
            return (lines, pages);
        }
        if (advice.Moves.Count == 0)
        {
            lines.AddRange(Lines.Wrap($"Your load order is fine: it keeps all {rules}. Nothing to move."));
        }
        else
        {
            lines.AddRange(Lines.Wrap($"Required moves: {advice.Count(Confidence.Required)}"));
            lines.AddRange(Lines.Wrap($"Likely moves: {advice.Count(Confidence.Likely)}"));
            if (advice.Count(Confidence.Yours) > 0) lines.AddRange(Lines.Wrap($"Moves for your rules: {advice.Count(Confidence.Yours)}"));
            int winners = advice.Winners.Sum(w => w.Count);
            lines.AddRange(Lines.Wrap($"Conflicts whose winner would change: {winners:N0}"));
            if (advice.Fixed.Count > 0) lines.AddRange(Lines.Wrap($"Problems it fixes: {advice.Fixed.Count}"));
            if (advice.Check is { } check)
                lines.AddRange(Lines.Wrap(check.RequiredBroken == 0 ? "Checked: breaks no required rule." : $"Checked: breaks {check.RequiredBroken} required rules!"));
            lines.AddRange(Lines.Wrap($"From {rules}. Nothing is changed: move the mods yourself in the launcher, in the order shown."));
        }
        if (advice.Notes.Count > 0) lines.AddRange(Lines.Wrap($"Notes: {advice.Notes.Count}, in the full report."));

        for (int i = 0; i < advice.Moves.Count; i++)
        {
            var m = advice.Moves[i];
            var ml = new List<string> { Lines.Fit("Move " + m.Mod) };
            ml.AddRange(Lines.Wrap($"Move {m.Mod} (now #{m.From}) to {(m.Below is null ? "the top of the list" : "just below " + m.Below)}."));
            ml.AddRange(Lines.Wrap("Why: " + m.Reason + "."));
            bool described = m.Rules.Any(r => advice.Rules[r].Source.Contains("description") && advice.Rules[r].Confidence == m.Confidence);
            ml.AddRange(Lines.Wrap("Confidence: " + Ordering.Words(m.Confidence) + (described ? ", from a description: check it" : "") + "."));
            pages.AddRange(Parts($"Move {i + 1} of {advice.Moves.Count}", ml, Lines.Fit("Move " + m.Mod)));
        }
        return (lines, pages);
    }

    /// <summary>
    /// A finding as lines: a headline (importance, kind, mod or record, cut with "…" to fit: the lines under it say it all in full), its title,
    /// its explanation and what to do.
    /// </summary>
    public static List<string> Describe(Finding f)
    {
        string who = f.Category is Category.CantLoad or Category.Notice ? f.Mods.FirstOrDefault() ?? "" : f.RecordName ?? f.Mods.FirstOrDefault() ?? "";
        var lines = new List<string> { Lines.Fit($"{f.Importance}, {Kind(f)}: {who}") };
        lines.AddRange(Lines.Wrap(f.Title));
        lines.AddRange(Lines.Wrap(f.Text));
        if (f.Patch is not null) lines.AddRange(Lines.Wrap($"A patch for this pair is installed: {f.Patch}."));
        if (f.Advice.Length > 0) lines.AddRange(Lines.Wrap("What to do: " + f.Advice));
        if (f.Kind == "missing-files") lines.AddRange(Lines.Wrap("The list of files is in the full report."));
        else if (f.Grouped > 0)
            lines.AddRange(Lines.Wrap($"The list of the {f.Grouped:N0} {(f.Kind == "list-entry" ? "entries" : f.Kind == "field" ? "values" : "records")}, each with its values, is in the full report."));
        return lines;
    }

    /// <summary>A finding's kind in a word or two, for its headline.</summary>
    static string Kind(Finding f) => f.Kind switch
    {
        "missing-mod" => "not found",
        "unreadable-name" or "unreadable-file" or "invalid-file" => "bad file",
        "damaged-file" => "damaged",
        "empty-mod" => "empty",
        "ignored-line" => "ignored",
        "duplicate-entry" => "listed twice",
        "requirement-missing" => "needs a mod",
        "requirement-off" => "needs a mod",
        "requirement-later" => "load order",
        "built-in" => "built in",
        "code-version" => "version",
        "code-refused" => "refused",
        "code-dll-missing" => "no DLL",
        "plugin" or "plugin-compatible" => "plugin",
        "two-copies" or "same-file-twice" => "copies",
        "missing-files" => "files",
        "described-need" => "may need",
        "log-refused" or "log-said" => "game log",
        "code-override" => "code mod",
        "code-changes" => "by code",
        _ => f.Category switch
        {
            Category.RealConflict => "conflict",
            Category.ListConflict => "list",
            Category.DeletedAndEdited => "deleted",
            Category.ReplacedWhole => "replaced",
            Category.SameValue => "same value",
            Category.Expected => "expected",
            _ => "notice",
        },
    };

    /// <summary>Each finding's lines as pages of at most <see cref="DetailRows"/> lines ("Problem 2 of 6", with " (part 1/2)" when it needs more).</summary>
    static List<Shown> Pages(string noun, List<Finding> findings)
    {
        var pages = new List<Shown>();
        for (int i = 0; i < findings.Count; i++)
            pages.AddRange(Parts($"{noun} {i + 1} of {findings.Count}", Describe(findings[i]), null));
        return pages;
    }

    /// <summary>
    /// <paramref name="lines"/> on pages of at most <see cref="DetailRows"/> lines; every part after the first starts with <paramref name="repeat"/>
    /// (when given), so a reader knows whose lines they are.
    /// </summary>
    static IEnumerable<Shown> Parts(string position, List<string> lines, string? repeat)
    {
        var parts = new List<List<string>>();
        var part = new List<string>();
        foreach (string line in lines)
        {
            if (part.Count == DetailRows)
            {
                parts.Add(part);
                part = repeat is null ? [] : [repeat];
            }
            part.Add(line);
        }
        if (part.Count > 0 || parts.Count == 0) parts.Add(part);

        for (int i = 0; i < parts.Count; i++)
            yield return new(parts.Count == 1 ? position : $"{position} (part {i + 1}/{parts.Count})", parts[i]);
    }

    /// <summary>
    /// "One mod at a time": per mod with findings, its name, what it has, and its first <see cref="FindingsPerMod"/> findings in full (cosmetic ones
    /// only when <paramref name="cosmetic"/>); the rest are counted and left to the report.
    /// </summary>
    static List<Shown> ModPages(ScanResult result, bool cosmetic)
    {
        var mods = new List<(ScannedMod Mod, List<Finding> Findings, List<Finding> All)>();
        foreach (var mod in result.Mods)
        {
            var all = result.Findings.Where(f => f.Mods.Contains(mod.Name) && f.Category is not (Category.SameValue or Category.Expected))
                .OrderBy(f => f.Category == Category.CantLoad ? 0 : 1).ThenBy(f => f.Importance).ToList();
            if (all.Count == 0) continue;
            mods.Add((mod, [.. all.Where(f => cosmetic || f.Importance != Importance.Cosmetic)], all));
        }

        var pages = new List<Shown>();
        for (int i = 0; i < mods.Count; i++)
        {
            var (mod, shown, all) = mods[i];
            string name = $"#{mod.Order} {mod.Name}";
            var lines = Lines.Wrap(name);
            string what = string.Join(", ", all.GroupBy(f => f.Category).Select(g => $"{Words.Of(g.Key).ToLowerInvariant()} ({g.Count()})"));
            lines.AddRange(Lines.Wrap("Has: " + what + "."));
            foreach (var f in shown.Take(FindingsPerMod)) lines.AddRange(Describe(f));
            if (shown.Count == 0) lines.AddRange(Lines.Wrap("Only cosmetic findings: tick \"Show cosmetic findings\" to see them."));
            int more = all.Count - Math.Min(shown.Count, FindingsPerMod);
            if (more > 0) lines.AddRange(Lines.Wrap($"{more} more finding(s) of this mod are in the full report."));
            pages.AddRange(Parts($"Mod {i + 1} of {mods.Count}", lines, Lines.Fit(name)));
        }
        return pages;
    }
}
