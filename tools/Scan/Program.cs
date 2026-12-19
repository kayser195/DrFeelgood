using System.Diagnostics;
using DrFeelgood.Core;
using Meitou.Content;

// drfeelgood-scan [--game <Kenshi folder>] [--mods-cfg <file>] [--meitou <version>] [--log <game log>] [--out <report folder>] [--top <n>]
// drfeelgood-scan --regroup <report.json> --out <report folder>: writes an existing report (for example one the game made, with code mods'
//   changes) again with this version's grouping, without scanning.
// --rules <file>: the load-order rules file (default: the game mod's, ~/.local/share/Dr Feelgood/rules.json, read when it exists).
// Read-only: reads mods.cfg, the mod folders and the base game (or the given report); writes only the report folder.

var options = new Dictionary<string, string>();
for (int i = 0; i + 1 < args.Length; i += 2) options[args[i].TrimStart('-')] = args[i + 1];
if (args.Length % 2 != 0 || options.Keys.Except(["game", "mods-cfg", "meitou", "log", "out", "top", "explain", "regroup", "rules"]).Any())
{
    Console.Error.WriteLine("usage: drfeelgood-scan [--game <Kenshi folder>] [--mods-cfg <file>] [--meitou <version>] [--log <game log>] [--out <folder>] [--top <n>]");
    return 2;
}

int top = int.Parse(options.GetValueOrDefault("top") ?? "10");
string output = Path.GetFullPath(options.GetValueOrDefault("out") ?? "report");
ScanResult result;
string? game = options.GetValueOrDefault("game") ?? GameInstall.Locate()?.Root;
if (options.GetValueOrDefault("regroup") is { } old)
{
    result = Report.Read(old) ?? throw new InvalidDataException("not a Dr Feelgood report: " + old);
    Console.WriteLine($"Regrouping {old}: {result.Findings.Count} findings, made by Dr Feelgood {result.Scanner} on {result.Finished}");
    result = Report.Upgrade(result);
    result.Scanner = Scan.Version;
    return Print(result);
}

if (game is null)
{
    Console.Error.WriteLine("Kenshi not found: pass --game or set KENSHI_PATH.");
    return 2;
}

// The newest installed MeitouClient release (the launcher runs the newest unless told otherwise), and its log.
string versions = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Meitou", "versions");
string? newest = Directory.Exists(versions)
    ? Directory.EnumerateDirectories(versions).Select(Path.GetFileName)
        .Where(n => CodeModVersion.TryParse(n!, out _)).OrderBy(n => { CodeModVersion.TryParse(n!, out var v); return v; }).LastOrDefault()
    : null;
string? meitou = options.GetValueOrDefault("meitou") ?? newest;
string? log = options.GetValueOrDefault("log") ?? (meitou is not null && File.Exists(Path.Combine(versions, meitou, "log.txt")) ? Path.Combine(versions, meitou, "log.txt") : null);

Console.WriteLine($"Kenshi: {game}");
Console.WriteLine($"MeitouClient checked against: {meitou ?? "(unknown)"}; game log: {log ?? "(none)"}");

string last = "";
var progress = Stopwatch.StartNew();
result = Scan.Run(new ScanOptions
{
    GameRoot = game,
    ModsCfg = options.GetValueOrDefault("mods-cfg"),
    MeitouVersion = meitou,
    LogFile = log,
    Explain = options.GetValueOrDefault("explain"),
    RulesFile = options.GetValueOrDefault("rules") ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dr Feelgood", "rules.json"),
    Progress = text =>
    {
        string head = string.Join(' ', text.Split(' ').Take(2));
        if (head == last && progress.ElapsedMilliseconds < 2000 && !text.StartsWith("explain", StringComparison.Ordinal)) return;
        last = head;
        progress.Restart();
        Console.WriteLine("  " + text);
    },
});

return Print(result);

int Print(ScanResult result)
{
string html = Report.Write(result, output);
var self = Process.GetCurrentProcess();
Console.WriteLine();
Console.Write(Report.Summary(result));
Console.WriteLine($"Peak memory: {self.PeakWorkingSet64 / 1048576} MB (working set); managed heap now {GC.GetTotalMemory(false) / 1048576} MB.");
foreach (var (k, v) in result.Stats) Console.WriteLine($"  {k}: {v}");
Console.WriteLine();
Console.WriteLine("Limits:");
foreach (var l in result.Limits) Console.WriteLine("  - " + l);

static void Show(string heading, IEnumerable<Finding> list)
{
    var items = list.ToList();
    if (items.Count == 0) return;
    Console.WriteLine();
    Console.WriteLine(heading);
    foreach (var f in items) Console.WriteLine($"  [{f.Importance}] {f.Title}\n      {f.Text}" + (f.Advice.Length > 0 ? $"\n      What to do: {f.Advice}" : ""));
}

Show("Can't load:", result.Findings.Where(f => f.Category == Category.CantLoad));
Category[] serious = [Category.RealConflict, Category.ListConflict, Category.DeletedAndEdited, Category.ReplacedWhole];
Show($"Top {top} conflicts (as the game page and the report rank them):", Scan.Sorted(result.Findings.Where(f => serious.Contains(f.Category)))
    .Where(f => f.Importance != Importance.Cosmetic).Take(top));
Show("Notices:", result.Findings.Where(f => f.Category == Category.Notice).Take(top));
Console.WriteLine();
Console.WriteLine("Groups:");
foreach (var f in result.Findings.Where(f => f.Grouped > 0).OrderBy(f => f.Category).ThenByDescending(f => f.Grouped))
    Console.WriteLine($"  [{Words.Of(f.Category)}] {f.Grouped,6:N0}  {f.Title}");
if (result.LoadOrder is { } lo)
{
    Console.WriteLine();
    Console.WriteLine($"Load order: {lo.Rules.Count} rules ({string.Join(", ", lo.Rules.GroupBy(r => r.Confidence).OrderBy(g => g.Key).Select(g => $"{g.Count()} {Ordering.Words(g.Key)}"))})");
    foreach (var r in lo.Rules) Console.WriteLine($"  [{Ordering.Words(r.Confidence)}; {r.Source}] {r.After} after {r.Before}: {r.Reason}" + (r.Evidence is null ? "" : $"\n      evidence: {r.Evidence}"));
    foreach (var note in lo.Notes) Console.WriteLine("  note: " + note);
    if (lo.Cycle.Count > 0) Console.WriteLine("  CYCLE, no order suggested: " + Ordering.CycleText(lo));
    else if (lo.Moves.Count == 0) Console.WriteLine("  Already in order: no moves.");
    else
    {
        Console.WriteLine($"  {lo.Moves.Count} moves ({lo.Count(Confidence.Required)} required, {lo.Count(Confidence.Yours)} your rules, {lo.Count(Confidence.Likely)} likely):");
        foreach (var m in lo.Moves) Console.WriteLine($"    [{Ordering.Words(m.Confidence)}] move {m.Mod} (#{m.From}) to {(m.Below is null ? "the top" : "below " + m.Below)} (#{m.To}), because {m.Reason}");
    }
    foreach (var f in lo.Fixed) Console.WriteLine("  fixes: " + f);
    Console.WriteLine($"  Conflict winners that change: {lo.Winners.Sum(w => w.Count)} ({lo.Winners.Count} findings)");
    foreach (var w in lo.Winners) Console.WriteLine($"    [{Words.Of(w.Category)}] {w.Title}: {w.From} -> {w.To}" + (w.Count > 1 ? $" ({w.Count} records)" : ""));
    if (lo.Check is { } ck)
    {
        Console.WriteLine($"  Check (the suggested order scanned again, {ck.Seconds:0.0} s): required rules broken {ck.RequiredBroken}; 'loads before a mod it needs' {ck.LoadsTooLateBefore} -> {ck.LoadsTooLateAfter}");
        foreach (var x in ck.Gone) Console.WriteLine("    gone: " + x);
        foreach (var x in ck.New) Console.WriteLine("    new: " + x);
        foreach (var x in ck.Changed) Console.WriteLine("    changed: " + x);
    }
    Console.WriteLine($"  Your choice: {lo.Choices.Count} pairs of mods with real conflicts");
}
Console.WriteLine();
Console.WriteLine($"Report: {html} ({new FileInfo(html).Length:N0} bytes; JSON {new FileInfo(Path.Combine(output, Report.JsonFile)).Length:N0} bytes)");
long htmlSize = new FileInfo(html).Length;
Console.WriteLine(htmlSize <= Report.HtmlGuard
    ? $"HTML size within the {Report.HtmlGuard / 1048576} MB guard ({100.0 * htmlSize / Report.HtmlGuard:0}% of it)."
    : $"WARNING: the HTML report is {htmlSize / 1048576.0:0.0} MB, over the {Report.HtmlGuard / 1048576} MB guard.");
return 0;
}
