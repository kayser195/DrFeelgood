using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DrFeelgood.Core;

/// <summary>What the summary says overall (<see cref="PlainSummary.Headline"/>).</summary>
[JsonConverter(typeof(JsonStringEnumConverter<Verdict>))]
public enum Verdict
{
    /// <summary>Nothing needs fixing and nothing is worth a look.</summary>
    Fine,
    /// <summary>Nothing needs fixing, but something is worth a look.</summary>
    WorthALook,
    /// <summary>At least one problem needs fixing.</summary>
    NeedsFixing,
}

/// <summary>Where a finding goes in the summary (<see cref="PlainSummary.BucketOf"/>).</summary>
public enum Bucket
{
    /// <summary>A problem: "Fix these".</summary>
    Fix,
    /// <summary>"Worth a look".</summary>
    Look,
    /// <summary>"You can ignore": mods that make the same change.</summary>
    Same,
    /// <summary>"You can ignore": mods meant to work together.</summary>
    Together,
    /// <summary>"You can ignore": settings code mods change on purpose.</summary>
    Code,
    /// <summary>"You can ignore": missing files that are stand-ins for mods the player does not have.</summary>
    StandIn,
    /// <summary>"You can ignore": everything else (smaller differences, hints).</summary>
    Other,
}

/// <summary>
/// One line of "Fix these" or "Worth a look": the mod (or mods), what is wrong, and what to do, each in plain words; <see cref="Short"/> is the
/// action in a few words and <see cref="Title"/> the point in a few words, for the game page.
/// </summary>
public sealed record Point(string Mod, string What, string Do, string Short = "", string Title = "");

/// <summary>
/// The report's first section, for any player: a verdict, the problems to fix, what is worth a look, what can be ignored, the load order in one
/// line, what the scan cannot see and how to read the rest. Worked out from the same findings as the rest of the report (no second analysis), so
/// its numbers always match. No jargon: it says "mod", "setting" and "the game", in short, calm sentences.
/// <para>Rules (<see cref="BucketOf"/>): a problem is something that stops a mod working: a code mod built for another MeitouClient version (or
/// refused, or missing its program), a mod the game's own log said is missing something it needs, a mod that is not installed, unreadable or
/// damaged, a required mod missing or turned off, an RE_Kenshi mod, and a missing model or collision file (not a stand-in). Worth a look: single
/// missing cosmetic files, deletions, a later mod putting values back to the original game's, gameplay conflicts, and the smaller can't-load kinds
/// (a requirement loading later, an empty mod, an unused mod-list line, built in, two copies). Everything else can be ignored.</para>
/// </summary>
public sealed partial class PlainSummary
{
    /// <summary>The most problems listed under "Fix these" and the most points under "Worth a look" (the rest are counted).</summary>
    public const int FixMax = 10, LookMax = 5;

    /// <summary>The most points the game page lists on its "Fix these" and "Worth a look" pages.</summary>
    public const int PageMax = 5;

    public Verdict Verdict { get; set; }
    /// <summary>The one verdict line.</summary>
    public string Headline { get; set; } = "";
    /// <summary>The counts after it, one short sentence per kind ("1 mod will not work."), joined.</summary>
    public string Reason { get; set; } = "";
    /// <summary>The counts, one short sentence per kind.</summary>
    public List<string> Counts { get; set; } = [];
    /// <summary>The first <see cref="FixMax"/> problems.</summary>
    public List<Point> Fix { get; set; } = [];
    /// <summary>How many more problems there are than listed.</summary>
    public int FixMore { get; set; }
    /// <summary>The first <see cref="LookMax"/> points worth a look.</summary>
    public List<Point> Look { get; set; } = [];
    /// <summary>How many more points worth a look there are than listed.</summary>
    public int LookMore { get; set; }
    /// <summary>"You can ignore": one line each, with its count.</summary>
    public List<string> Ignore { get; set; } = [];
    /// <summary>"You can ignore" in a few words each ("Same change: 67"), for the game page.</summary>
    public List<string> IgnoreShort { get; set; } = [];
    /// <summary>The load order in one line.</summary>
    public string LoadOrder { get; set; } = "";
    /// <summary>What the scan cannot see, in two or three lines.</summary>
    public List<string> CannotSee { get; set; } = [];
    /// <summary>How to read the rest of the report (the HTML report only).</summary>
    public string HowToRead { get; set; } = "";

    /// <summary>The line after "You can ignore".</summary>
    public const string IgnoreNote = "They are all in the full report, in case you are curious.";

    /// <summary>How to read the rest of the HTML report.</summary>
    public const string HowToReadText = "Below this box every note has its own card: what it is, which mods, and what to do. Use the tick boxes to show "
        + "or hide kinds of notes and how much they matter, the search box to find a mod or a name, and the mod list to see only one mod. "
        + "\"Same value\" and \"Expected\" notes are hidden at first, because they are harmless: mods that agree, or mods made to work together. "
        + "Tick them to see them too.";

    #region Buckets

    /// <summary>Can't-load kinds that are worth a look rather than a problem: the mod still works.</summary>
    static readonly HashSet<string> Smaller = ["requirement-later", "empty-mod", "ignored-line", "duplicate-entry", "built-in", "two-copies", "same-file-twice"];

    /// <summary>Where a finding goes in the summary.</summary>
    public static Bucket BucketOf(Finding f) => f switch
    {
        { StandIn: true } => Bucket.StandIn,
        { Category: Category.CantLoad, Kind: "missing-files" } => f.Importance <= Importance.Gameplay ? Bucket.Fix : Bucket.Look,
        { Category: Category.CantLoad } when Smaller.Contains(f.Kind) => Bucket.Look,
        { Category: Category.CantLoad } or { Kind: "log-said" } => Bucket.Fix,
        { Category: Category.DeletedAndEdited } => Bucket.Look,
        { Category: Category.CodeChanges } => Bucket.Code,
        { Category: Category.SameValue } => Bucket.Same,
        { Category: Category.Expected } => Bucket.Together,
        { Kind: "puts-back", Category: Category.RealConflict } or { Category: Category.ReplacedWhole } => Bucket.Look,
        { Category: Category.RealConflict or Category.ListConflict, Importance: Importance.Critical or Importance.Gameplay } => Bucket.Look,
        _ => Bucket.Other,
    };

    #endregion

    #region The summary

    /// <summary>What a point is, for the counts.</summary>
    enum Why { WontWork, NeedsMod, Files, PutsBack, Removes, Looks, Smaller, Conflict }

    /// <summary>A point with what it is, how many it stands for (mods, for merged points) and where its first finding is in the order.</summary>
    sealed record Unit(Point Point, Why Why, int Count, int At);

    /// <summary>The summary of a scan result.</summary>
    public static PlainSummary Of(ScanResult result)
    {
        var findings = Scan.Sorted(result.Findings).ToList();
        var fix = FixUnits(findings);
        var look = LookUnits(findings);
        int problems = fix.Sum(u => u.Count), things = look.Sum(u => u.Count);
        var (ignore, ignoreShort) = IgnoreLines(findings, result.Mods);
        var s = new PlainSummary
        {
            Verdict = problems > 0 ? Verdict.NeedsFixing : things > 0 ? Verdict.WorthALook : Verdict.Fine,
            Fix = [.. fix.Take(FixMax).Select(u => u.Point)],
            FixMore = Math.Max(0, fix.Count - FixMax),
            Look = [.. look.Take(LookMax).Select(u => u.Point)],
            LookMore = Math.Max(0, look.Count - LookMax),
            Ignore = ignore,
            IgnoreShort = ignoreShort,
            LoadOrder = OrderLine(result.LoadOrder),
            CannotSee = CannotSeeLines(result),
            HowToRead = HowToReadText,
        };
        s.Headline = s.Verdict switch
        {
            Verdict.NeedsFixing => problems == 1 ? "1 problem needs fixing before you play." : $"{problems} problems need fixing before you play.",
            Verdict.WorthALook => things == 1 ? "Your mods should work, but 1 thing is worth a look." : $"Your mods should work, but {things} things are worth a look.",
            _ => "Your mods look fine to play.",
        };
        s.Counts = s.Verdict switch
        {
            Verdict.NeedsFixing => CountLines(fix),
            Verdict.WorthALook => CountLines(look),
            _ => [findings.Count > 0 ? "Nothing found stops your game from working. The notes below are harmless." : "Nothing was found."],
        };
        if (result.Cancelled) s.Counts.Insert(0, "The scan was stopped before the end, so this may be incomplete.");
        s.Reason = string.Join(" ", s.Counts);
        return s;
    }

    /// <summary>One short sentence per kind of point, with how many ("1 mod will not work. 1 mod has a missing file.").</summary>
    static List<string> CountLines(List<Unit> units) => [.. units.GroupBy(u => u.Why).OrderBy(g => g.Key).Select(g => CountLine(g.Key, g.Sum(u => u.Count)))];

    static string CountLine(Why why, int n) => why switch
    {
        Why.WontWork => n == 1 ? "1 mod will not work." : $"{n} mods will not work.",
        Why.NeedsMod => n == 1 ? "1 mod is missing something it needs." : $"{n} mods are missing something they need.",
        Why.Files => n == 1 ? "1 mod has a missing file." : $"{n} mods have missing files.",
        Why.PutsBack => n == 1 ? "1 mod undoes other mods' changes." : $"{n} mods undo other mods' changes.",
        Why.Removes => n == 1 ? "1 mod removes something another mod changes." : $"{n} times a mod removes something another mod changes.",
        Why.Looks => n == 1 ? "1 mod has a missing picture or similar file." : $"{n} mods have missing pictures or similar files.",
        Why.Smaller => n == 1 ? "1 mod has a smaller problem." : $"{n} mods have smaller problems.",
        _ => n == 1 ? "1 set of mods changes the same things." : $"{n} sets of mods change the same things.",
    };

    /// <summary>
    /// Findings made into units: those whose merged wording (<paramref name="key"/>) is the same become one unit (the same kind of thing in
    /// several mods, said once), in the order of their first finding.
    /// </summary>
    static IEnumerable<Unit> Merge(List<(Finding F, int At)> list, Why why, Func<Finding, string> key, Func<Finding, Point> one, Func<List<Finding>, Point> many) =>
        list.GroupBy(x => key(x.F)).Select(g =>
        {
            var members = g.Select(x => x.F).ToList();
            int mods = members.SelectMany(f => f.Mods.Take(1)).Distinct().Count();
            return new Unit(members.Count == 1 ? one(members[0]) : many(members), why, Math.Max(1, mods), g.Min(x => x.At));
        });

    #endregion

    #region Fix these

    /// <summary>Every problem as a unit, in the report's order (log lines one per mod; the same kind of problem in several mods said once).</summary>
    static List<Unit> FixUnits(List<Finding> findings)
    {
        var fix = findings.Select((f, i) => (F: f, At: i)).Where(x => BucketOf(x.F) == Bucket.Fix).ToList();
        var units = new List<Unit>();
        foreach (var g in fix.Where(x => x.F.Kind == "log-said").GroupBy(x => x.F.Mods.FirstOrDefault() ?? ""))
            units.Add(new(LogPoint(g.Key, g.Select(x => x.F)), Why.NeedsMod, 1, g.Min(x => x.At)));
        units.AddRange(Merge([.. fix.Where(x => x.F.Kind == "missing-files")], Why.Files, FileKey, f => FilePoint([f]), FilePoint));
        foreach (var g in fix.Where(x => x.F.Kind is not ("log-said" or "missing-files")).GroupBy(x => ReasonOf(x.F)))
            units.AddRange(Merge([.. g], g.Key, f => Key(FixPoint(f, each: true)), f => FixPoint(f), l => FixPoint(l[0], each: true) with { Mod = ModsOf(l) }));
        return [.. units.OrderBy(u => u.At)];
    }

    static string Key(Point p) => p.What + "\n" + p.Do;

    static string ModsOf(List<Finding> list)
    {
        var mods = list.SelectMany(f => f.Mods.Take(1)).Distinct().Order(StringComparer.OrdinalIgnoreCase).ToList();
        return mods.Count <= 4 ? Conflicts.Join(mods) : string.Join(", ", mods.Take(3)) + $" and {mods.Count - 3} more mods";
    }

    static Why ReasonOf(Finding f) => f.Kind switch
    {
        "requirement-missing" or "requirement-off" or "log-said" => Why.NeedsMod,
        "missing-files" => Why.Files,
        _ when Smaller.Contains(f.Kind) => Why.Smaller,
        _ => Why.WontWork,
    };

    /// <summary>
    /// One can't-load finding as a point, worded by its kind (the templates; a kind without one gets a plain fallback). With
    /// <paramref name="each"/>, worded for the same problem in several mods ("Each was made for an older MeitouClient...").
    /// </summary>
    public static Point FixPoint(Finding f, bool each = false)
    {
        string mod = f.Mods.FirstOrDefault() ?? "this mod";
        string It = each ? "Each" : "It", Its = each ? "Each one's" : "Its", it = each ? "each of them" : "it", who = each ? "each of them" : "it";
        string them = each ? "them" : "this mod";
        string? need = f.Kind is "requirement-missing" or "requirement-off" ? After(f.Title, " needs ") : f.Kind == "requirement-later" ? f.Mods.ElementAtOrDefault(1) : null;
        return f.Kind switch
        {
            "missing-mod" => new(mod, $"{It} is turned on in the launcher but is not installed.", $"Subscribe to {(each ? "them" : "it")} again on the Workshop, or turn {(each ? "them" : "it")} off in the launcher.",
                "subscribe again or turn it off", $"{mod}: not installed"),
            "unreadable-name" => new(mod, $"The game cannot read {(each ? "their names" : "its name")}, so it cannot find {(each ? "them" : "it")}.",
                $"Rename {who} without unusual letters, or turn {(each ? "them" : "it")} off.", "rename it or turn it off", $"{mod}: unreadable name"),
            "unreadable-file" or "invalid-file" => new(mod, $"{Its} file cannot be read, so the game skips {it}.",
                $"Unsubscribe and subscribe again to get a fresh copy of {who}, or turn {(each ? "them" : "it")} off.", "get a fresh copy", $"{mod}: unreadable file"),
            "damaged-file" => new(mod, $"{Its} file is damaged, so part of {it} is ignored.",
                $"Get an undamaged copy of {who} (unsubscribe and subscribe again), or turn {(each ? "them" : "it")} off.", "get an undamaged copy", $"{mod}: damaged file"),
            "empty-mod" => new(mod, $"{It} is empty, so it changes nothing.", $"Turn {who} off, or subscribe again if it should do something.", "turn it off", $"{mod}: empty"),
            "ignored-line" or "duplicate-entry" => new(mod, $"A line for {it} in your mod list is not used.", "Open the launcher and save your mod list again.",
                "save the mod list again", $"{mod}: unused list line"),
            "requirement-missing" => new(mod, $"{It} needs {need}, which is not installed.", $"Subscribe to {need} on the Workshop and enable it, or turn {them} off.",
                $"subscribe to {need}", $"{mod}: needs {need}"),
            "requirement-off" => new(mod, $"{It} needs {need}, which is turned off.", $"Turn {need} on in the launcher, above {them}.", $"turn {need} on", $"{mod}: needs {need}"),
            "requirement-later" => new(mod, $"{It} needs {need}, but {need} loads after {it}.", $"Put {need} above {who} in the launcher.", $"put {need} above it",
                $"{mod}: {need} loads too late"),
            "built-in" => new(mod, $"MeitouClient already does what {(each ? "each" : "this mod")} does, so the game does not run {it}.",
                $"Turn {who} off and use MeitouClient's own setting.", "turn it off", $"{mod}: built into MeitouClient"),
            "code-version" => CodeVersion(mod, f.Text, It, it, who),
            "code-refused" => new(mod, $"MeitouClient will not run {it}.", $"Turn on the mods {who} needs, or turn {(each ? "them" : "it")} off.",
                "turn on what it needs", $"{mod}: refused"),
            "code-dll-missing" => new(mod, $"A part of {(each ? "each" : "this mod")} is missing, so it does not run.",
                $"Reinstall {who} (unsubscribe and subscribe again), or turn {(each ? "them" : "it")} off.", "reinstall it", $"{mod}: part missing"),
            "plugin" => PortOf(f.Advice) is { } port
                ? new(mod, $"{It} needs RE_Kenshi, which MeitouClient does not run.", $"Use \"{port}\" from the Workshop instead, and turn {who} off.",
                    $"use \"{port}\"", $"{mod}: needs RE_Kenshi")
                : new(mod, $"{It} needs RE_Kenshi, which MeitouClient does not run.", $"Turn {who} off, or look for a MeitouClient version of {it}.",
                    "turn it off", $"{mod}: needs RE_Kenshi"),
            "two-copies" => new(mod, $"{It} is installed twice, and the game uses only one copy.", each ? "Remove the copy of each you do not want." : "Remove the copy you do not want.",
                "remove one copy", $"{mod}: installed twice"),
            "same-file-twice" => new(Conflicts.Join(f.Mods), "The same mod is turned on twice under different names.",
                $"Keep one of {Conflicts.Join(f.Mods)} turned on and turn the others off.", "turn one off", $"{Conflicts.Join(f.Mods)}: the same mod twice"),
            "log-refused" => new(mod, $"The game did not load {it} last time.", $"Look for a newer version{(each ? " of each" : "")}, or turn {(each ? "them" : "it")} off.",
                "update it or turn it off", $"{mod}: not loaded"),
            _ => new(mod, $"Something in {it} may not work.", $"See {(each ? "their cards" : "its card")} in the full report for what to do.", "see the report", $"{mod}: a problem"),
        };
    }

    /// <summary>A code mod made for another MeitouClient version: older or newer, read from the finding's text.</summary>
    static Point CodeVersion(string mod, string text, string It, string it, string who)
    {
        var below = VersionBelow().Match(text);
        var from = VersionFrom().Match(text);
        var now = VersionNow().Match(text);
        bool older = below.Success && now.Success && Version.TryParse(below.Groups[1].Value, out var b) && Version.TryParse(now.Groups[1].Value, out var n1) && b <= n1;
        bool newer = from.Success && now.Success && Version.TryParse(from.Groups[1].Value, out var a) && Version.TryParse(now.Groups[1].Value, out var n2) && a > n2;
        string off = it == "it" ? "it" : "them";
        string runs = it == "it" ? "does not run it" : "runs none of them";
        return older ? new(mod, $"{It} was made for an older MeitouClient, so the game {runs}.", it != "it" ? "Look for an update of each, or turn them off." : "Look for an update, or turn it off.",
                "update it or turn it off", $"{mod}: made for an older MeitouClient")
            : newer ? new(mod, $"{It} was made for a newer MeitouClient, so the game {runs}.", $"Update MeitouClient, or turn {who} off until you do.",
                "update MeitouClient", $"{mod}: made for a newer MeitouClient")
            : new(mod, $"{It} was made for another MeitouClient version, so the game {runs}.", $"Look for a version for your MeitouClient, or turn {off} off.",
                "update it or turn it off", $"{mod}: made for another MeitouClient");
    }

    [GeneratedRegex(@"<\s*(\d+\.\d+(?:\.\d+)?)")]
    private static partial Regex VersionBelow();

    [GeneratedRegex(@">=\s*(\d+\.\d+(?:\.\d+)?)")]
    private static partial Regex VersionFrom();

    [GeneratedRegex(@"this is (\d+\.\d+(?:\.\d+)?)")]
    private static partial Regex VersionNow();

    /// <summary>The MeitouClient port a "needs RE_Kenshi" finding's advice names.</summary>
    static string? PortOf(string advice)
    {
        var m = Regex.Match(advice, "port \"([^\"]+)\"");
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>What the game's log said a mod is missing, one point per mod.</summary>
    static Point LogPoint(string mod, IEnumerable<Finding> said)
    {
        string? thing = null;
        foreach (var f in said)
        {
            string message = After(f.Text, $"logged for {mod}: \"") ?? f.Text;
            var quoted = Regex.Match(message, "\"([^\"]{2,80})\"");
            if (quoted.Success) { thing = quoted.Groups[1].Value; break; }
        }
        return thing is null
            ? new(mod, "Last time you played, the game said it is missing something it needs.", "Read the game's message in the full report and do what it says, or turn this mod off.",
                "read its message", $"{mod}: missing something")
            : new(mod, $"Last time you played, the game said it needs \"{thing}\", which it could not find.",
                $"Subscribe to \"{thing}\" on the Workshop and enable it, or turn this mod off.", $"subscribe to \"{thing}\"", $"{mod}: needs \"{thing}\"");
    }

    #endregion

    #region Missing files

    /// <summary>One missing file: its kind in a word ("picture", "model", "collision"; "" when unknown) and its file name.</summary>
    static (string Type, string Name) FileOf(Item i)
    {
        string file = (i.File ?? "").Replace('\\', '/').Trim();
        string name = file[(file.LastIndexOf('/') + 1)..];
        string ext = Path.GetExtension(name).ToLowerInvariant(), field = (i.Field ?? "").ToLowerInvariant();
        string type = field.Contains("collision") || field.Contains("physics") || ext == ".phs" ? "collision"
            : ext == ".mesh" || field.Contains("mesh") || field.Contains("model") ? "model"
            : ext == ".skeleton" ? "skeleton"
            : ext is ".dds" or ".png" or ".tga" or ".jpg" or ".jpeg" or ".bmp" ? "picture"
            : field.Contains("anim") || ext == ".anim" ? "animation"
            : ext is ".wav" or ".ogg" or ".mp3" ? "sound"
            : ext == ".xml" ? "layout"
            : "";
        return (type, name);
    }

    /// <summary>What a missing-files finding is about: where most files should be, the other mod, how many, their kinds and names.</summary>
    static (string Place, string Other, int Count, List<string> Types, List<string> Names, bool Heavy, int Absent) FilesOf(Finding f)
    {
        var items = f.Items ?? [];
        var places = items.Select(i => Place(i.Note ?? "")).ToList();
        var top = places.GroupBy(p => p).OrderByDescending(g => g.Count()).FirstOrDefault()?.Key ?? ("own", "");
        int absent = places.Where(p => p.Kind == "absent").Select(p => p.Other).Distinct().Count();
        var files = items.Select(FileOf).ToList();
        return (top.Kind, top.Other, Math.Max(f.Count, items.Count), [.. files.Select(x => x.Type)], [.. files.Select(x => x.Name).Where(n => n.Length > 0)],
            f.Importance <= Importance.Gameplay, absent);
    }

    /// <summary>Where a missing file should be, from its note: ("off" or "absent", the other mod), ("game", ""), or ("own", "").</summary>
    static (string Kind, string Other) Place(string note)
    {
        if (note.StartsWith("it is in the mod \"", StringComparison.Ordinal))
        {
            int end = note.IndexOf('"', 18);
            string other = end > 18 ? note[18..end] : "another mod";
            return (note.Contains("turned off", StringComparison.Ordinal) ? "off" : "absent", other);
        }
        return note.StartsWith("no such file in the game", StringComparison.Ordinal) ? ("game", "") : ("own", "");
    }

    /// <summary>The one kind of all the files, or "" when they differ.</summary>
    static string OneType(IEnumerable<string> types) => types.Distinct().ToList() is [{ } one] ? one : "";

    /// <summary>"2 models and 1 picture" (kinds unknown left out).</summary>
    static string TypeCounts(List<string> types) => Conflicts.Join(types.Where(t => t.Length > 0).GroupBy(t => t).OrderByDescending(g => g.Count())
        .Select(g => g.Count() == 1 ? $"1 {g.Key}" : $"{g.Count()} {g.Key}s"));

    /// <summary>The merge key: missing files in different mods are said once when they are alike (place, other mod, one file or more, kind, weight).</summary>
    static string FileKey(Finding f)
    {
        var x = FilesOf(f);
        return $"{x.Place}|{x.Other}|{x.Count == 1}|{(x.Count == 1 ? OneType(x.Types) : "")}|{x.Heavy}|{x.Absent > 1}";
    }

    /// <summary>
    /// Missing files as a point: one mod, with its file's kind and name (or how many of each kind), or several mods with the same kind of missing
    /// file said once ("FASTR and yundao_hair_conversion: each is missing 1 picture file...").
    /// </summary>
    static Point FilePoint(List<Finding> list)
    {
        var all = list.Select(FilesOf).ToList();
        var x = all[0];
        bool each = list.Count > 1;
        string mod = ModsOf(list);
        string type = OneType(all.SelectMany(a => a.Types));
        string kind = type.Length > 0 ? type + " " : "";
        bool one = all.All(a => a.Count == 1);
        string effect = x.Heavy ? (one && !each ? "an object may not work" : "some objects may not work") : (one && !each ? "something may look wrong" : "some things may look wrong");
        string names = Conflicts.Join(all.SelectMany(a => a.Names.Take(one ? 1 : 0)).Select(n => $"\"{n}\""));
        string where = x.Place switch
        {
            "game" => "is in neither the game nor your mods",
            "absent" when x.Absent > 1 => $"belongs to mods you do not have, most of them to {x.Other}",
            "absent" => $"is in {x.Other}, which you do not have",
            "off" => $"is in {x.Other}, which is turned off",
            _ => each ? "should be in its own folder" : "is missing from its folder",
        };
        string wherePlural = where.Replace("is in neither", "are in neither", StringComparison.Ordinal).Replace("is in ", "are in ", StringComparison.Ordinal)
            .Replace("belongs to", "belong to", StringComparison.Ordinal).Replace("is missing from", "are missing from", StringComparison.Ordinal);

        string what;
        if (each)
            what = one ? $"Each is missing 1 {kind}file that {where.Replace("is missing from its folder", "should be in its own folder", StringComparison.Ordinal)} ({names}), so {effect}."
                : $"Each is missing {kind}files that {wherePlural.Replace("are missing from its folder", "should be in its own folder", StringComparison.Ordinal)}, so {effect}.";
        else if (one)
            what = $"Its {kind}file{(names.Length > 0 ? " " + names : "")} {where}, so {effect}.";
        else
        {
            string kinds = TypeCounts(x.Types);
            what = $"{x.Count:N0} files it uses{(kinds.Length > 0 ? $" ({kinds})" : "")} {wherePlural}, so {effect}.";
        }

        string them = each ? "them" : "this mod", authors = each ? "the mods' authors" : "its author";
        (string todo, string shortDo) = x.Place switch
        {
            "game" => ($"Have Steam verify the game's files (Properties, Installed Files, Verify); if that does not help, tell {authors}.", "verify the game files"),
            "absent" when x.Absent > 1 => ($"Subscribe to the mods {(each ? "they need" : "it needs")} (the card in the full report lists them), or turn {them} off.", "subscribe to what it needs"),
            "absent" => ($"Subscribe to {x.Other} on the Workshop and enable it, or turn {them} off.", $"subscribe to {x.Other}"),
            "off" => ($"Turn {x.Other} on in the launcher.", $"turn {x.Other} on"),
            _ => ($"Unsubscribe and subscribe again to get a fresh copy{(each ? " of each" : "")}; if {(one && !each ? $"the {kind}file is" : $"the {kind}files are")} still missing, tell {authors}.",
                "get a fresh copy"),
        };
        string noun = type.Length > 0 ? type : "file";
        return new(mod, what, todo, shortDo, $"{mod}: missing {noun}{(one && !each ? "" : "s")}");
    }

    #endregion

    #region Worth a look

    /// <summary>Who deletes in a deleted-and-edited finding, the other mods, and whether a later mod makes the record again.</summary>
    /// When a later mod makes the record again, only that mod is named (the one whose partial copy the game ends up with).
    static (string Deleter, List<string> Others, bool Again) Deletion(Finding f)
    {
        string deleter = f.Mods.FirstOrDefault(m => f.Text.StartsWith(m + " deletes", StringComparison.Ordinal)) ?? f.Mods.FirstOrDefault() ?? "";
        bool again = f.Text.Contains("makes it again", StringComparison.Ordinal);
        string? maker = again ? f.Mods.FirstOrDefault(m => m != deleter && f.Text.Contains($"but {m} loads later", StringComparison.Ordinal)) : null;
        return (deleter, maker is not null ? [maker] : [.. f.Mods.Where(m => m != deleter)], again);
    }

    /// <summary>
    /// One mod deleting things other mods change (one or more findings with the same mods), as a point; a single thing or dialogue lines only have
    /// a small effect.
    /// </summary>
    static Point DeletePoint(List<Finding> list)
    {
        var (deleter, others, again) = Deletion(list[0]);
        string them = Conflicts.Join(others);
        bool many = others.Count > 1;
        string example = Thing(list[0]);
        string what = list.Count == 1
            ? again ? $"{deleter} removes {example}, and {them}, which load{(many ? "" : "s")} later, bring{(many ? "" : "s")} back only part of it."
                : $"{deleter} removes {example}, so {(many ? $"the changes {them} make to it do" : $"{Possessive(them)} change to it does")} nothing."
            : again ? $"{deleter} removes {list.Count} things that {them}, which load{(many ? "" : "s")} later, bring{(many ? "" : "s")} back only in part (for example {example})."
                : $"{deleter} removes {list.Count} things that {them} change{(many ? "" : "s")}, so those changes do nothing (for example {example}).";
        // A single thing, or only dialogue lines, has a small effect; said with what it is, so two such items do not read alike.
        if (list.All(f => (f.RecordType ?? "").EndsWith("line", StringComparison.Ordinal)))
            what += list.Count == 1 ? " Only one dialogue line is affected, a small effect." : $" Only {list.Count} dialogue lines are affected, a small effect.";
        else if (list.Count == 1) what += $" Only this one {list[0].RecordType ?? "thing"} is affected, a small effect.";
        return new(Conflicts.Join([deleter, .. others]), what, $"Turn off {deleter} or {them}, or look for a version of one made to work with the other.",
            "turn one off", list.Count == 1 ? $"{deleter} removes what {them} change{(many ? "" : "s")}" : $"{deleter} removes {list.Count} things {them} change{(many ? "" : "s")}");
    }

    /// <summary>A game thing in words: "the town \"Triangle First Tower\"", "the dialogue line \"No thanks\"".</summary>
    static string Thing(Finding f)
    {
        string type = f.RecordType ?? "thing";
        string name = f.RecordName ?? "";
        if (type.EndsWith("line", StringComparison.Ordinal) && name.StartsWith("line ", StringComparison.Ordinal)) name = name[5..];
        if (name.Length == 0) return $"a {type}";
        return name.StartsWith('"') ? $"the {type} {name}" : $"the {type} \"{name}\"";
    }

    static string Possessive(string name) => name.EndsWith('s') ? name + "'" : name + "'s";

    /// <summary>The text after <paramref name="marker"/> in <paramref name="text"/>, or null.</summary>
    static string? After(string text, string marker)
    {
        int at = text.IndexOf(marker, StringComparison.Ordinal);
        return at < 0 ? null : text[(at + marker.Length)..];
    }

    /// <summary>
    /// Every point worth a look: mods that put values back to the original game's, deletions (one per pair of mods), missing cosmetic files and
    /// the smaller can't-load kinds (the same kind in several mods said once), then each set of mods with gameplay conflicts, the most things first.
    /// </summary>
    static List<Unit> LookUnits(List<Finding> findings)
    {
        var look = findings.Select((f, i) => (F: f, At: i)).Where(x => BucketOf(x.F) == Bucket.Look).ToList();
        var units = new List<Unit>();
        static bool PutsBack(Finding f) => f.Kind == "puts-back" || f.Category == Category.ReplacedWhole;
        int at = 0;

        foreach (var group in look.Where(x => PutsBack(x.F)).GroupBy(x => x.F.Winner ?? x.F.Mods.LastOrDefault() ?? ""))
        {
            var list = group.Select(x => x.F).ToList();
            int n = list.Sum(f => Math.Max(1, f.Grouped));
            var others = list.SelectMany(f => f.Mods).Where(m => m != group.Key).Distinct().ToList();
            string them = others.Count <= 3 ? Conflicts.Join(others) : string.Join(", ", others.Take(3)) + $" and {others.Count - 3} more";
            string example = list[0].RecordName is { Length: > 0 } name ? name : "one of them";
            string what = n == 1
                ? $"{group.Key} puts {example} back the way the original game has it, undoing a change by {them}."
                : $"{group.Key} puts {n} things back the way the original game has them (for example {example}), undoing changes by {them}.";
            units.Add(new(new(group.Key, what, $"Nothing needed if you want what {group.Key} puts back. If you prefer the other mods' changes, put {group.Key} higher in the launcher, above them.",
                $"move {group.Key} higher", n == 1 ? $"{group.Key} undoes a change" : $"{group.Key} undoes {n} changes"), Why.PutsBack, 1, at++));
        }

        foreach (var group in look.Where(x => x.F.Category == Category.DeletedAndEdited).GroupBy(x => Deletion(x.F) is var d ? $"{d.Deleter}\u0001{string.Join("\u0001", d.Others)}\u0001{d.Again}" : ""))
            units.Add(new(DeletePoint([.. group.Select(x => x.F)]), Why.Removes, 1, at++));

        var files = look.Where(x => x.F.Kind == "missing-files").ToList();
        units.AddRange(Merge(files, Why.Looks, FileKey, f => FilePoint([f]), FilePoint).Select(u => u with { At = at + u.At }));
        at += findings.Count;
        var smaller = look.Where(x => x.F.Category == Category.CantLoad && x.F.Kind != "missing-files").ToList();
        units.AddRange(Merge(smaller, Why.Smaller, f => Key(FixPoint(f, each: true)), f => FixPoint(f), l => FixPoint(l[0], each: true) with { Mod = ModsOf(l) })
            .Select(u => u with { At = at + u.At }));
        at += findings.Count;

        var sets = look.Where(x => !PutsBack(x.F) && x.F.Category is Category.RealConflict or Category.ListConflict).GroupBy(x => string.Join("\u0001", x.F.Mods))
            .Select(g => g.Select(x => x.F).ToList()).OrderByDescending(l => l.Sum(f => Math.Max(1, f.Grouped))).ThenBy(l => l[0].Mods.FirstOrDefault(), StringComparer.OrdinalIgnoreCase);
        foreach (var list in sets)
        {
            var mods = list[0].Mods;
            int n = list.Sum(f => Math.Max(1, f.Grouped));
            var winners = list.Select(f => f.Winner).Distinct().ToList();
            string? winner = winners is [{ } w] ? w : null;
            var kinds = list.Select(f => Plural(f.RecordType)).Where(k => k.Length > 0).Distinct().ToList();
            string single = Singular(list[0].RecordType) is { Length: > 0 } one ? one : "thing";
            string things = n == 1 ? $"the same {single}" : $"the same {n} things" + (kinds.Count is > 0 and <= 3 ? $" ({Conflicts.Join(kinds)})" : "");
            string both = mods.Count == 2 ? "both change" : "all change";
            string what = $"{Conflicts.Join(mods)} {both} {things}" + (winner is null ? ", and the one lower in the launcher wins each time." : $", and {Possessive(winner)} version is used.");
            if (list.Select(f => f.Patch).FirstOrDefault(p => p is not null) is { } patch) what += $" A patch for them is installed: {patch}.";
            string todo = winner is null ? $"Nothing needed if you like the result. If you prefer one of {Conflicts.Join(mods)}, put it below the others in the launcher."
                : mods.Count == 2 ? $"Nothing needed if you like {Possessive(winner)} version. If you prefer {Possessive(mods.First(m => m != winner))}, put it below {winner} in the launcher."
                : $"Nothing needed if you like {Possessive(winner)} version. If you prefer another one of {Conflicts.Join(mods)}, put that mod below the others in the launcher.";
            string title = $"{Conflicts.Join(mods)}: {(n == 1 ? $"the same {single}" : $"{n} same things")}";
            units.Add(new(new(Conflicts.Join(mods), what, todo, "nothing needed if you like it", title), Why.Conflict, 1, at++));
        }
        return [.. units.OrderBy(u => u.At)];
    }

    /// <summary>Plain words for one game thing ("squad template" → "squad", "items culture" → "trade price list").</summary>
    public static string Singular(string? type) => type switch
    {
        null or "" => "",
        "squad template" => "squad",
        "vendor list" => "shop stock list",
        "items culture" => "trade price list",
        "dialogue" or "dialogue line" or "dialogue package" => "conversation",
        "biome group" => "region",
        "foliage mesh" or "foliage layer" => "plant",
        "animation file" => "animation",
        _ => type,
    };

    /// <summary>Plain words for a kind of game thing, plural ("character" → "characters", "squad template" → "squads").</summary>
    public static string Plural(string? type) => type switch
    {
        null or "" => "",
        "squad template" => "squads",
        "vendor list" => "shop stock lists",
        "items culture" => "trade price lists",
        "dialogue" or "dialogue line" or "dialogue package" => "conversations",
        "biome group" => "regions",
        "foliage mesh" or "foliage layer" => "plants",
        "animation file" or "animation" => "animations",
        "research" or "armour" or "equipment" => type,
        _ when type.EndsWith('s') => type,
        _ when type.EndsWith('y') && type.Length > 1 && !"aeiou".Contains(type[^2]) => type[..^1] + "ies",
        _ => type + "s",
    };

    #endregion

    #region You can ignore, load order, limits

    /// <summary>"You can ignore": one line per kind that has notes, with how many.</summary>
    static (List<string> Lines, List<string> Short) IgnoreLines(List<Finding> findings, IReadOnlyList<ScannedMod> mods)
    {
        var lines = new List<string>();
        var brief = new List<string>();
        int Cards(Bucket b) => findings.Count(f => BucketOf(f) == b);
        static string Notes(int n) => n == 1 ? "1 note is" : $"{n:N0} notes are";

        if (Cards(Bucket.Same) is > 0 and var same) { lines.Add($"{Notes(same)} only about mods that make the same change. Nothing is lost."); brief.Add($"Same change: {same:N0}"); }
        if (Cards(Bucket.Together) is > 0 and var together) { lines.Add($"{Notes(together)} about mods that are meant to work together, one made for the other."); brief.Add($"Made to work together: {together:N0}"); }
        if (Cards(Bucket.Code) is > 0 and var code)
        {
            var order = mods.Select((m, i) => (m.Name, i)).GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.First().i, StringComparer.Ordinal);
            var who = findings.Where(f => BucketOf(f) == Bucket.Code).Select(f => f.Winner ?? f.Mods.LastOrDefault() ?? "").Where(m => m.Length > 0).Distinct()
                .OrderBy(m => order.GetValueOrDefault(m, int.MaxValue)).ToList();
            string names = who.Count <= 3 ? Conflicts.Join(who) : string.Join(", ", who.Take(3)) + $" and {who.Count - 3} more";
            lines.Add($"{Notes(code)} about settings that {(who.Count == 0 ? "code mods" : names)} change{(who.Count == 1 ? "s" : "")} on purpose when the game starts. That is what {(who.Count == 1 ? "it is" : "they are")} made for.");
            brief.Add($"Code mods on purpose: {code:N0}");
        }
        var stand = findings.Where(f => BucketOf(f) == Bucket.StandIn).ToList();
        if (stand.Count > 0)
        {
            int files = stand.Sum(f => Math.Max(f.Count, f.Items?.Count ?? 0));
            lines.Add($"{(files == 1 ? "1 missing file" : $"{files:N0} missing files")} in {Conflicts.Join(stand.SelectMany(f => f.Mods).Distinct())} "
                + $"{(files == 1 ? "is a stand-in" : "are stand-ins")} for mods you do not have. Nothing to do.");
            brief.Add($"Stand-in files: {files:N0}");
        }
        if (Cards(Bucket.Other) is > 0 and var other)
        {
            lines.Add($"{Notes(other)} smaller differences between mods (numbers, names or looks) or hints that may be wrong.");
            brief.Add($"Smaller notes: {other:N0}");
        }
        return (lines, brief);
    }

    /// <summary>The load order in one line (Dr Feelgood only suggests).</summary>
    public static string OrderLine(OrderAdvice? advice) => advice switch
    {
        null => "This scan has no load order advice: scan again to get it.",
        { Cycle.Count: > 0 } => "Some mods ask for orders that contradict each other: see Load order.",
        { Moves.Count: 0 } => "Your load order is fine.",
        { Moves.Count: var n } => $"Moving {n} mod{(n == 1 ? "" : "s")} would help: see Load order. Nothing is moved for you.",
    };

    /// <summary>What the scan cannot see, in two or three plain lines (the report's limits, shortened).</summary>
    static List<string> CannotSeeLines(ScanResult result)
    {
        var lines = new List<string> { "It cannot see what mods do while the game runs: it reads their files and settings." };
        if (result.Limits.Contains(Scan.LimitCodeLive)) lines.Add("For code mods it sees only their switches and numbers, not texts or lists they change.");
        else if (result.Limits.Any(l => l.StartsWith("Code mods' changes are not seen", StringComparison.Ordinal)))
            lines.Add("It does not see what code mods change when the game starts. Scan from inside the game to see that too.");
        lines.Add("Some notes are a best guess, such as which mods are made to work together and how much a difference matters.");
        return lines;
    }

    #endregion

    #region Text

    /// <summary>The summary as plain text (the command line, the report's JSON and the log).</summary>
    public string Text(bool howToRead = true)
    {
        var t = new StringBuilder();
        t.AppendLine("SUMMARY");
        t.AppendLine(Headline);
        t.AppendLine(Reason);
        Section(t, "Fix these:", Fix, FixMore);
        Section(t, "Worth a look:", Look, LookMore);
        if (Ignore.Count > 0)
        {
            t.AppendLine();
            t.AppendLine("You can ignore:");
            foreach (var line in Ignore) t.AppendLine("- " + line);
            t.AppendLine(IgnoreNote);
        }
        t.AppendLine();
        t.AppendLine("Load order: " + LoadOrder);
        t.AppendLine();
        t.AppendLine("What this scan cannot see:");
        foreach (var line in CannotSee) t.AppendLine("- " + line);
        if (howToRead)
        {
            t.AppendLine();
            t.AppendLine("How to read the rest of this report:");
            t.AppendLine(HowToRead);
        }
        return t.ToString();
    }

    static void Section(StringBuilder t, string title, List<Point> points, int more)
    {
        if (points.Count == 0) return;
        t.AppendLine();
        t.AppendLine(title);
        for (int i = 0; i < points.Count; i++) t.AppendLine($"{i + 1}. {points[i].Mod}: {points[i].What} {points[i].Do}");
        if (more > 0) t.AppendLine($"And {more} more: see the full list.");
    }

    #endregion
}
