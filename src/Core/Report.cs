using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DrFeelgood.Core;

/// <summary>
/// Writes a scan as JSON (the cache and the data report) and as one self-contained HTML page (search, filters, per-mod view; no network).
/// </summary>
public static class Report
{
    /// <summary>The JSON form used for the cache and the report.</summary>
    public static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>A loose guard on the HTML report's size: the command-line tool warns above it (the page stays usable well past it).</summary>
    public const long HtmlGuard = 12L * 1024 * 1024;

    /// <summary>The missing files a stand-ins card lists in the HTML report (the rest are counted; the JSON keeps every one).</summary>
    public const int StandInShown = 30;

    /// <summary>The report's file names in the report folder.</summary>
    public const string HtmlFile = "Dr Feelgood report.html", JsonFile = "Dr Feelgood report.json";

    /// <summary>
    /// Writes both reports to <paramref name="folder"/> (made if missing), each through a temporary file so a reader never sees half of one.
    /// Returns the HTML file's path.
    /// </summary>
    public static string Write(ScanResult result, string folder)
    {
        Directory.CreateDirectory(folder);
        result.Summary = PlainSummary.Of(result);
        string json = JsonSerializer.Serialize(result, Json);
        Replace(Path.Combine(folder, JsonFile), json);
        string html = Path.Combine(folder, HtmlFile);
        Replace(html, Html(result));
        return html;
    }

    /// <summary>Reads a result written by <see cref="Write"/> (or the cache); null when missing or unreadable.</summary>
    public static ScanResult? Read(string path)
    {
        try
        {
            return File.Exists(path) ? JsonSerializer.Deserialize<ScanResult>(File.ReadAllText(path), Json) : null;
        }
        catch (Exception e) when (e is JsonException or IOException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// A result written by an older version in today's form (repeated findings grouped, missing files listed); a current one as it is. Only the
    /// result in memory changes: nothing is written.
    /// </summary>
    public static ScanResult Upgrade(ScanResult result)
    {
        if (result.Format >= new ScanResult().Format) return result;
        if (result.Format >= 2)
        {
            // Grouped by an older version (1.1 to 2.1): grouped again by today's rules (grouping its own output changes nothing) and sorted in
            // today's order. A format 2 result has no load-order suggestions, and the page says to scan again for them.
            result.Findings = [.. Scan.Sorted(Grouping.Apply(result.Findings, result.Mods))];
            Grouping.MarkPatches(result);
            result.Format = new ScanResult().Format;
            result.Summary = PlainSummary.Of(result);
            return result;
        }
        var mods = new Dictionary<string, ScannedMod>(StringComparer.Ordinal);
        foreach (var m in result.Mods) mods.TryAdd(m.Name, m);
        var findings = result.Findings.Select(f => f.Kind == "missing-files" && f.Mods.Count > 0 && mods.TryGetValue(f.Mods[0], out var m) ? Scan.Upgrade(f, m) : f).ToList();
        result.Findings = [.. Scan.Sorted(Grouping.Apply(findings, result.Mods))];
        Grouping.MarkPatches(result);
        result.Format = new ScanResult().Format;
        result.Summary = PlainSummary.Of(result);
        return result;
    }

    /// <summary>Writes <paramref name="text"/> to <paramref name="path"/> through a temporary file.</summary>
    public static void Replace(string path, string text)
    {
        string temp = path + ".tmp";
        File.WriteAllText(temp, text, new UTF8Encoding(false));
        File.Move(temp, path, overwrite: true);
    }

    /// <summary>
    /// Counts per category, and per importance within each category; a group counts as the findings it stands for (<see cref="Finding.Grouped"/>),
    /// each by its own importance.
    /// </summary>
    public static Dictionary<Category, Dictionary<Importance, int>> Counts(ScanResult result)
    {
        var counts = Enum.GetValues<Category>().ToDictionary(c => c, _ => Enum.GetValues<Importance>().ToDictionary(i => i, _ => 0));
        foreach (var f in result.Findings)
        {
            if (f.Grouped > 0 && f.Items is { } items && items.Count == f.Grouped)
                foreach (var item in items) counts[f.Category][item.Importance ?? f.Importance]++;
            else counts[f.Category][f.Importance] += Math.Max(1, f.Grouped);
        }
        return counts;
    }

    /// <summary>How many groups (findings standing for several) each category has.</summary>
    public static Dictionary<Category, int> Groups(ScanResult result) =>
        Enum.GetValues<Category>().ToDictionary(c => c, c => result.Findings.Count(f => f.Category == c && f.Grouped > 0));

    /// <summary>A category's count as the summary says it: "117", or "3,934 in 7 groups" when it has groups.</summary>
    public static string CountText(ScanResult result, Category category)
    {
        int total = Counts(result)[category].Values.Sum(), groups = Groups(result)[category];
        return groups == 0 ? $"{total:N0}" : $"{total:N0} in {groups} group{(groups == 1 ? "" : "s")}";
    }

    /// <summary>
    /// A plain-text summary (the command-line output and the log).
    /// </summary>
    public static string Summary(ScanResult result)
    {
        var text = new StringBuilder();
        text.Append(PlainSummary.Of(result).Text(howToRead: false));
        text.AppendLine();
        text.AppendLine("COUNTS");
        text.AppendLine($"{result.Mods.Count} mods scanned in {result.Seconds:0.0} s{(result.Cancelled ? " (cancelled: incomplete)" : "")}.");
        foreach (var (category, byImportance) in Counts(result))
        {
            int total = byImportance.Values.Sum();
            if (total == 0) continue;
            text.AppendLine($"  {Words.Of(category)}: {CountText(result, category)} ("
                + string.Join(", ", byImportance.Where(x => x.Value > 0).Select(x => $"{x.Value:N0} {x.Key.ToString().ToLowerInvariant()}")) + ")");
        }
        return text.ToString();
    }

    /// <summary>
    /// The HTML page: a compact copy of the data inside it, drawn by a small script. Compact: each advice text once (findings name it by number),
    /// mods by number, no finding ids, a group's records as bare data the page words itself, and no absolute paths (the Kenshi folder, the
    /// Workshop folder and the home folder are written as "&lt;Kenshi&gt;", "&lt;Workshop&gt;" and "~"). The JSON file keeps everything.
    /// </summary>
    public static string Html(ScanResult result)
    {
        string data = JsonSerializer.Serialize(Compact(result), Tight).Replace("</", "<\\/", StringComparison.Ordinal).Replace("<!--", "<\\!--", StringComparison.Ordinal);
        return Page.Replace("/*DATA*/null", data, StringComparison.Ordinal)
            .Replace("<!--TITLE-->", System.Net.WebUtility.HtmlEncode($"Dr Feelgood: {result.Mods.Count} mods, {result.Finished}"), StringComparison.Ordinal);
    }

    /// <summary>The page's JSON form: one line, nulls left out.</summary>
    static readonly JsonSerializerOptions Tight = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        // Letters as they are (not \u escapes); "</" and "<!--" are escaped by Html, so the data cannot end the script.
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The page's data (see <see cref="Html"/>); the short names are the script's.</summary>
    static Dictionary<string, object?> Compact(ScanResult result)
    {
        var shorten = Shortener(result.Game);
        var names = new List<string>();
        var nameAt = new Dictionary<string, int>(StringComparer.Ordinal);
        int N(string name)
        {
            if (!nameAt.TryGetValue(name, out int i)) { nameAt[name] = i = names.Count; names.Add(name); }
            return i;
        }
        foreach (var m in result.Mods) N(m.Name);

        var advice = new List<string>();
        var adviceAt = new Dictionary<string, int>(StringComparer.Ordinal);
        int? A(string text)
        {
            if (text.Length == 0) return null;
            text = shorten(text);
            if (!adviceAt.TryGetValue(text, out int i)) { adviceAt[text] = i = advice.Count; advice.Add(text); }
            return i;
        }
        string? S(string? text) => text is null ? null : shorten(text);
        object[]? V(List<ModValue>? values) => values is { Count: > 0 } ? [.. values.Select(v => new object[] { N(v.Mod), S(v.Value)! })] : null;
        // An expected overlap's fields: [field, original value, [[mod, value]...]].
        object[]? FV(List<FieldValues>? fields) => fields is { Count: > 0 } ? [.. fields.Select(x => new object?[] { S(x.Field), x.Base is null ? null : S(x.Base), V(x.Values) })] : null;

        var findings = result.Findings.Select(f => new Dictionary<string, object?>
        {
            ["c"] = f.Category.ToString(),
            ["i"] = f.Importance.ToString(),
            ["k"] = f.Kind,
            ["t"] = S(f.Title),
            ["x"] = S(f.Text),
            ["a"] = A(f.Advice),
            ["m"] = f.Mods.Select(N).ToArray(),
            ["r"] = f.Grouped > 0 ? null : f.Record,
            ["n"] = S(f.RecordName),
            ["y"] = f.RecordType,
            ["d"] = f.Kind == "missing-files" ? null : S(f.Field),
            ["b"] = f.BaseValue,
            ["v"] = V(f.Values),
            ["w"] = f.Winner is null ? null : N(f.Winner),
            ["wb"] = f.WouldBe?.ToString(),
            ["g"] = f.Grouped > 0 ? f.Grouped : f.Items is { Count: > 0 } items ? Math.Max(items.Count, f.Count) : null,
            ["ta"] = f.Tally?.Select(t => new object[] { S(t.What)!, t.Count }).ToArray(),
            // A list entry: [name, type, field, file, values, note, fields, original value, importance], trailing nulls left out (the importance
            // only when it differs from the card's); the page words it.
            ["it"] = (f.StandIn == true ? f.Items?.Take(StandInShown) : f.Items)?.Select(it => Trim([S(it.Name), it.Type, S(it.Field), S(it.File), V(it.Values), S(it.Note), FV(it.Fields),
                it.BaseValue is null ? null : S(it.BaseValue), it.Importance is { } imp && imp != f.Importance ? imp.ToString() : null])).ToArray(),
            ["si"] = f.StandIn == true ? 1 : null,
            ["pt"] = f.Patch,
            // A stand-ins card lists only its first files (StandInShown); "im" is how many there are (the JSON keeps them all).
            ["im"] = f.StandIn == true && f.Items is { Count: > StandInShown } all ? all.Count : null,
            ["fv"] = f.Grouped > 0 ? null : FV(f.Fields),
        }).ToList();

        var summary = PlainSummary.Of(result);
        return new()
        {
            ["sum"] = new Dictionary<string, object?>
            {
                ["v"] = summary.Verdict.ToString(), ["hd"] = summary.Headline, ["why"] = summary.Reason,
                ["fix"] = summary.Fix.Select(p => new[] { p.Mod, p.What, p.Do }).ToArray(), ["fixMore"] = summary.FixMore,
                ["look"] = summary.Look.Select(p => new[] { p.Mod, p.What, p.Do }).ToArray(), ["lookMore"] = summary.LookMore,
                ["ign"] = summary.Ignore, ["ignNote"] = PlainSummary.IgnoreNote, ["lo"] = summary.LoadOrder, ["see"] = summary.CannotSee,
                ["read"] = summary.HowToRead,
            },
            ["h"] = new Dictionary<string, object?>
            {
                ["mods"] = result.Mods.Count, ["seconds"] = result.Seconds, ["finished"] = result.Finished, ["meitou"] = result.MeitouVersion,
                ["cancelled"] = result.Cancelled, ["cfg"] = S(result.ModsCfg),
            },
            ["limits"] = result.Limits.Select(S).ToArray(),
            ["names"] = names,
            ["mods"] = result.Mods.Select(m => new object?[]
            {
                N(m.Name), m.Order, m.Title.Length > 0 ? m.Title : null, m.Origin == ModOrigin.Workshop && m.WorkshopId is { } id ? "Workshop " + id : m.Origin.ToString(),
                m.IsCode,
                // What its file holds: [records, made, edits, copies, deletes, {type: count}, requirements].
                new object?[] { m.Records, m.Made, m.Edits, m.Copies, m.Deletes, m.Types, m.Requires.Count > 0 ? m.Requires : null },
            }).ToArray(),
            ["adv"] = advice,
            ["f"] = findings,
            // Load order: each rule once ([before, after, confidence, source, reason, evidence]); moves, the cycle and choices name rules by number.
            ["lo"] = result.LoadOrder is { } lo ? new Dictionary<string, object?>
            {
                ["r"] = lo.Rules.Select(r => new object?[] { N(r.Before), N(r.After), (int)r.Confidence, r.Source, S(r.Reason), S(r.Evidence), r.Records?.Select(S).ToArray() }).ToArray(),
                ["s"] = lo.Suggested?.Select(N).ToArray(),
                ["mv"] = lo.Moves.Select(m => new object?[] { N(m.Mod), m.From, m.To, m.Below is null ? -1 : N(m.Below), (int)m.Confidence, m.Rules }).ToArray(),
                ["cy"] = lo.Cycle,
                ["fx"] = lo.Fixed.Select(S).ToArray(),
                ["no"] = lo.Notes.Select(S).ToArray(),
                ["co"] = lo.Choices.Select(c => new object?[] { N(c.Winner), N(c.Other), c.Count, S(c.Examples), c.Blocked }).ToArray(),
                ["ch"] = lo.Check is { } k ? new Dictionary<string, object?>
                {
                    ["s"] = k.Seconds, ["rb"] = k.RequiredBroken, ["lb"] = k.LoadsTooLateBefore, ["la"] = k.LoadsTooLateAfter,
                    ["g"] = k.Gone.Select(S).ToArray(), ["n"] = k.New.Select(S).ToArray(), ["c"] = k.Changed.Select(S).ToArray(),
                } : null,
            } : null,
        };
    }

    /// <summary>An array without its trailing nulls.</summary>
    static object?[] Trim(object?[] items)
    {
        int n = items.Length;
        while (n > 0 && items[n - 1] is null) n--;
        return items[..n];
    }

    /// <summary>Replaces the Kenshi folder, the Workshop folder and the home folder in a text by short names.</summary>
    public static Func<string, string> Shortener(string game)
    {
        var pairs = new List<(string Path, string Name)>();
        if (game.Length > 0)
        {
            string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(game));
            if (Directory.GetParent(root) is { Name: "common", Parent: { } steamapps })
                pairs.Add((Path.Combine(steamapps.FullName, "workshop", "content", "233860"), "<Workshop>"));
            pairs.Add((root, "<Kenshi>"));
        }
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (home.Length > 1) pairs.Add((Path.TrimEndingDirectorySeparator(home), "~"));
        return text =>
        {
            foreach (var (path, name) in pairs)
            {
                if (text.Contains(path, StringComparison.Ordinal)) text = text.Replace(path, name, StringComparison.Ordinal);
                string other = path.Replace('/', '\\');
                if (other != path && text.Contains(other, StringComparison.Ordinal)) text = text.Replace(other, name, StringComparison.Ordinal);
            }
            return text;
        };
    }

    const string Page = """
<!DOCTYPE html>
<html lang="en">
<head>
<meta charset="utf-8">
<meta name="viewport" content="width=device-width, initial-scale=1">
<title><!--TITLE--></title>
<style>
:root { --bg:#f6f5f2; --card:#fff; --ink:#222; --dim:#666; --line:#ddd; --crit:#b3261e; --game:#9a5b00; --bal:#2f5f9e; --cos:#6b6b6b; --ok:#2e7d32; }
@media (prefers-color-scheme: dark) { :root { --bg:#1b1b1d; --card:#26262a; --ink:#e8e8e8; --dim:#a0a0a0; --line:#3a3a40; --crit:#ff8a80; --game:#ffb74d; --bal:#90caf9; --cos:#bdbdbd; --ok:#81c784; } }
* { box-sizing: border-box; }
body { margin:0; font:15px/1.45 system-ui, sans-serif; background:var(--bg); color:var(--ink); }
header { padding:18px 24px 8px; }
h1 { margin:0 0 4px; font-size:22px; }
.sub { color:var(--dim); }
.limits { margin:10px 24px; padding:10px 14px; border-left:4px solid var(--game); background:var(--card); }
.limits li { margin:2px 0; }
.bar { position:sticky; top:0; background:var(--bg); padding:10px 24px; border-bottom:1px solid var(--line); display:flex; flex-wrap:wrap; gap:10px 18px; align-items:center; z-index:2; }
.bar input[type=search] { padding:6px 10px; min-width:260px; border:1px solid var(--line); border-radius:6px; background:var(--card); color:var(--ink); }
.bar select { padding:5px; border:1px solid var(--line); border-radius:6px; background:var(--card); color:var(--ink); max-width:320px; }
.bar label { white-space:nowrap; cursor:pointer; }
.group { display:flex; flex-wrap:wrap; gap:4px 10px; }
.tabs button { padding:5px 12px; border:1px solid var(--line); background:var(--card); color:var(--ink); border-radius:6px; cursor:pointer; }
.tabs button.on { border-color:var(--ink); font-weight:600; }
main { padding:12px 24px 40px; }
.count { color:var(--dim); margin:4px 0 10px; }
.f { background:var(--card); border:1px solid var(--line); border-radius:8px; padding:10px 14px; margin:0 0 8px; }
.f h3 { margin:0 0 4px; font-size:15px; }
.tag { display:inline-block; font-size:12px; padding:1px 7px; border-radius:10px; border:1px solid currentColor; margin-right:6px; }
.Critical { color:var(--crit); } .Gameplay { color:var(--game); } .Balance { color:var(--bal); } .Cosmetic { color:var(--cos); }
.adv { margin-top:4px; color:var(--ok); }
details { margin-top:6px; } summary { cursor:pointer; color:var(--dim); }
table { border-collapse:collapse; margin-top:6px; font-size:14px; }
td, th { border:1px solid var(--line); padding:3px 8px; text-align:left; vertical-align:top; }
tr.win td { font-weight:600; }
.mods td { cursor:pointer; } .mods tr:hover td { background:var(--line); }
.more { margin:10px 0; padding:6px 14px; cursor:pointer; }
pre { white-space:pre-wrap; margin:6px 0 0; font-size:13px; }
.num { text-align:right; }
.warn { color:var(--crit); } .good { color:var(--ok); }
.apply { background:var(--card); border-left:4px solid var(--bal); padding:8px 12px; }
ol.drag li { cursor:grab; padding:1px 4px; } ol.drag li:hover { background:var(--line); }
.summary { margin:10px 24px 14px; padding:14px 18px; background:var(--card); border:1px solid var(--line); border-left:6px solid var(--ok); border-radius:8px; max-width:960px; }
.summary.WorthALook { border-left-color:var(--game); } .summary.NeedsFixing { border-left-color:var(--crit); }
.summary h2 { margin:0 0 2px; font-size:20px; } .summary h3 { margin:14px 0 4px; font-size:16px; }
.summary .why { color:var(--dim); margin-bottom:4px; }
.summary ol, .summary ul { margin:4px 0; padding-left:24px; } .summary li { margin:5px 0; }
.summary .do { display:block; color:var(--ok); }
.summary p { margin:4px 0; }
.ihit { margin-top:6px; }
@media print {
  body { background:#fff; color:#000; font-size:12px; }
  .bar, .more, #permod, #order, button { display:none !important; }
  .summary, .f, .limits { border-color:#999; break-inside:avoid; background:#fff; }
  .summary .do, .adv { color:#000; }
  details > summary { color:#000; }
}
</style>
</head>
<body>
<header>
  <h1>Dr Feelgood: mod conflict report</h1>
  <div class="sub" id="sub"></div>
</header>
<section class="summary" id="summary"></section>
<details class="limits"><summary><b>What this scan cannot see, in detail</b></summary><ul id="limits"></ul></details>
<div class="bar">
  <span class="tabs"><button id="tabF" class="on">Findings</button> <button id="tabM">Per mod</button> <button id="tabL">Load order</button></span>
  <input type="search" id="q" placeholder="Search names, records, fields, text...">
  <select id="mod"><option value="">All mods</option></select>
  <span class="group" id="cats"></span>
  <span class="group" id="imps"></span>
</div>
<main>
  <div id="findings"><div class="count" id="count"></div><div id="list"></div><button class="more" id="more" hidden>Show more</button></div>
  <div id="permod" hidden><div id="modpanel" class="f" hidden></div><p class="sub">Click a mod for everything about it.</p><table class="mods" id="modtable"></table></div>
  <div id="order" hidden></div>
</main>
<script>
const D = /*DATA*/null;
const CAT = { CantLoad:"Can't load", RealConflict:"Real conflict", ListConflict:"List conflict", DeletedAndEdited:"Deleted and edited",
  ReplacedWhole:"Replaced whole", Notice:"Notice", CodeChanges:"Changes by code mods", SameValue:"Same value (harmless)", Expected:"Expected (by design)" };
const HIDDEN = ["SameValue", "Expected"];
const IMP = { Critical:"Critical", Gameplay:"Gameplay", Balance:"Balance", Cosmetic:"Cosmetic" };
const $ = id => document.getElementById(id);
const esc = s => String(s ?? "").replace(/[&<>"]/g, c => ({ "&":"&amp;", "<":"&lt;", ">":"&gt;", '"':"&quot;" }[c]));
const NAME = i => D.names[i];
const MODS = D.mods.map(m => ({ name: NAME(m[0]), order: m[1], title: m[2], where: m[3], code: m[4], file: m[5] }));
const ORDER = Object.fromEntries(MODS.map(m => [m.name, m.order]));
const F = D.f.map(f => ({ ...f, mods: f.m.map(NAME), adv: f.a == null ? "" : D.adv[f.a], winner: f.w == null ? null : NAME(f.w), n1: f.g || 1 }));
// What search looks in: the card's own words, and each inner entry's name, type, field, file, note and values (an entry matching makes its card
// match, and the card then shows the entries that match).
const itemText = i => [i[0], i[1], i[2], i[3], i[5], i[7], ...(i[4] || []).map(([m, v]) => NAME(m) + " " + v)].filter(x => x != null).join(" ").toLowerCase();
for (const f of F) {
  f.its = (f.it || []).map(itemText);
  f.s = [f.t, f.x, f.adv, f.pt, f.n, f.r, f.d, f.mods.join(" "), ...f.its].join(" ").toLowerCase();
  // The importances a card holds: its own and its entries' (a group is shown when any of them is ticked).
  f.imps = new Set([f.i, ...(f.it || []).map(i => i[8]).filter(Boolean)]);
}
let shown = 200;
const on = { cat: new Set(Object.keys(CAT).filter(c => !HIDDEN.includes(c))), imp: new Set(Object.keys(IMP)) };

// The plain-language summary, first on the page.
(function summary() {
  const S = D.sum; if (!S) { $("summary").hidden = true; return; }
  const points = (list, more, ordered) => list.length ? `<${ordered ? "ol" : "ul"}>` + list.map(([mod, what, todo]) => `<li><b>${esc(mod)}</b>: ${esc(what)}<span class="do">${esc(todo)}</span></li>`).join("")
    + `</${ordered ? "ol" : "ul"}>` + (more ? `<p class="sub">And ${more} more: see the full list below.</p>` : "") : "";
  let x = `<h2>${esc(S.hd)}</h2><div class="why">${esc(S.why)}</div>`;
  if (S.fix.length) x += `<h3>Fix these</h3>` + points(S.fix, S.fixMore, true);
  if (S.look.length) x += `<h3>Worth a look</h3>` + points(S.look, S.lookMore, true);
  if (S.ign.length) x += `<h3>You can ignore</h3><ul>` + S.ign.map(l => `<li>${esc(l)}</li>`).join("") + `</ul><p class="sub">${esc(S.ignNote)}</p>`;
  x += `<h3>Load order</h3><p>${esc(S.lo)}</p>`;
  x += `<h3>What this scan cannot see</h3><ul>` + S.see.map(l => `<li>${esc(l)}</li>`).join("") + `</ul>`;
  x += `<h3>How to read the rest of this report</h3><p>${esc(S.read)}</p>`;
  $("summary").className = "summary " + S.v;
  $("summary").innerHTML = x;
})();
const h = D.h;
$("sub").textContent = `${h.mods} mods scanned in ${h.seconds.toFixed(1)} s on ${h.finished.replace("T"," ").replace("Z"," UTC")}`
  + (h.meitou ? `, checked against MeitouClient ${h.meitou}` : "") + (h.cancelled ? ". CANCELLED: incomplete." : ".") + (h.cfg ? ` Mod list: ${h.cfg}` : "");
for (const l of D.limits) { const li = document.createElement("li"); li.textContent = l; $("limits").append(li); }
for (const m of MODS) { const o = document.createElement("option"); o.value = m.name; o.textContent = `#${m.order} ${m.name}`; $("mod").append(o); }
function boxes(el, names, set, key) {
  for (const [k, label] of Object.entries(names)) {
    const mine = F.filter(f => f[key] === k), cards = mine.length, all = mine.reduce((a, f) => a + f.n1, 0);
    const l = document.createElement("label");
    l.innerHTML = `<input type="checkbox" ${set.has(k) ? "checked" : ""}> ${esc(label)} (${cards}${all > cards ? `, ${all} in all` : ""})`;
    l.querySelector("input").onchange = e => { e.target.checked ? set.add(k) : set.delete(k); shown = 200; draw(); };
    el.append(l);
  }
}
boxes($("cats"), CAT, on.cat, "c"); boxes($("imps"), IMP, on.imp, "i");

function matches(f) {
  if (!on.cat.has(f.c) || ![...f.imps].some(i => on.imp.has(i))) return false;
  const mod = $("mod").value;
  if (mod && !f.mods.includes(mod)) return false;
  const q = $("q").value.trim().toLowerCase();
  return !q || f.s.includes(q);
}
function values(v, winner, base) {
  return `<table><tr><th>#</th><th>Mod</th><th>Value</th></tr>` + (base ? `<tr><td></td><td><i>original game</i></td><td>${esc(base)}</td></tr>` : "")
    + v.map(([m, val]) => { const n = NAME(m); return `<tr class="${n === winner ? "win" : ""}"><td>${ORDER[n] ?? ""}</td><td>${esc(n)}${n === winner ? " (used)" : ""}</td><td>${esc(val)}</td></tr>`; }).join("")
    + `</table>`;
}
// An expected overlap's fields, each with every mod's value (the last one is used) and the original game's.
function fieldValues(fv) {
  return fv.map(([field, base, v]) => `<b>${esc(field)}</b>: ` + (v || []).map(([m, val], i, all) => `${esc(NAME(m))} ${esc(val)}${i === all.length - 1 ? " (used)" : ""}`).join("; ")
    + (base != null ? ` <span class="sub">(original ${esc(base)})</span>` : "")).join("<br>");
}
// One entry of a list, worded from its data: [name, type, field, file, values, note, fields, original value, importance].
function entry([name, type, field, file, v, note, fv, base, imp], f) {
  if (file) return `<tr><td>${esc(file)}</td><td>${esc(name)}</td><td>${esc(field)}</td><td>${esc(note)}</td></tr>`;
  const impTag = imp ? `<span class="tag ${imp}">${esc(IMP[imp])}</span>` : "";
  if (fv) return `<tr><td>${impTag}${esc(name)}${type ? ` <span class="sub">(${esc(type)})</span>` : ""}</td><td colspan="2">${fieldValues(fv)}</td><td>${esc(note || "")}</td></tr>`;
  const vals = (v ? v.map(([m, val]) => `${esc(NAME(m))}: ${esc(val)}${NAME(m) === f.winner ? " (used)" : ""}`).join("; ") : "")
    + (base != null ? ` <span class="sub">(original ${esc(base)})</span>` : "");
  return `<tr><td>${impTag}${esc(name)}${type ? ` <span class="sub">(${esc(type)})</span>` : ""}</td><td>${esc(field || f.d || "")}</td><td>${vals}</td><td>${esc(note || "")}</td></tr>`;
}
// What a group's entries are called on its card.
const unit = f => f.k === "list-entry" ? "entries" : f.k === "field" ? "values" : "records";
const FIRST = 20;
function list(f, from, to, only) {
  const files = f.k === "missing-files";
  const rows = only ? only.map(i => f.it[i]) : f.it.slice(from, to);
  return `<table>${from === 0 ? (files ? `<tr><th>File</th><th>Record</th><th>Field</th><th>Why</th></tr>` : `<tr><th>Record</th><th>${f.k === "list-entry" ? "Entry" : "Field"}</th><th>Values</th><th>Note</th></tr>`) : ""}`
    + rows.map(i => entry(i, f)).join("") + `</table>`;
}
function card(f, at) {
  const vals = f.v ? `<details><summary>Values</summary>${values(f.v, f.winner, f.b)}</details>`
    : f.fv ? `<details><summary>Values by field</summary><div>${fieldValues(f.fv)}</div></details>` : "";
  const tally = f.ta ? `<table><tr><th>Where the files should be</th><th>Files</th></tr>` + f.ta.map(([w, n]) => `<tr><td>${esc(w)}</td><td class="num">${n}</td></tr>`).join("") + `</table>` : "";
  let items = "";
  if (f.it) {
    const files = f.k === "missing-files";
    const head = f.im ? `<div class="sub">The first ${f.it.length} of ${f.im} files:</div>` + list(f, 0, Infinity)
        + `<div class="sub">and ${f.im - f.it.length} more: the full list is in Dr Feelgood report.json.</div>`
      : files ? (f.it.length > FIRST ? `<div class="sub">The first ${FIRST} files:</div>` : "") + list(f, 0, FIRST) : "";
    const rest = f.im ? 0 : files ? f.it.length - FIRST : f.it.length;
    items = head + (rest > 0 ? `<details data-at="${at}" data-from="${files ? FIRST : 0}"><summary>${files ? `All ${f.it.length} files` : `The ${f.it.length} ${unit(f)}`}</summary></details>` : "");
    // A search that matches some of the entries: those entries, shown at once.
    const q = $("q").value.trim().toLowerCase();
    if (q) {
      const hits = f.its.map((t, i) => t.includes(q) ? i : -1).filter(i => i >= 0);
      if (hits.length && hits.length < f.it.length)
        items = `<div class="ihit"><div class="sub">${hits.length} of ${f.it.length} ${files ? "files" : unit(f)} match your search${hits.length > 50 ? " (the first 50)" : ""}:</div>${list(f, 0, 0, hits.slice(0, 50))}</div>` + items;
    }
  }
  const rec = f.r ? `<div class="sub">${esc(f.y || "")} record ${esc(f.n || "")} (${esc(f.r)})</div>` : "";
  const would = f.wb ? ` <span class="tag">would be: ${esc(CAT[f.wb])}</span>` : "";
  const count = f.g && f.k !== "missing-files" ? ` <span class="tag">${f.g} ${unit(f)}</span>` : "";
  const stand = f.si ? `<span class="tag">no action needed</span>` : "";
  return `<div class="f"><h3><span class="tag ${f.i}">${esc(IMP[f.i])}</span><span class="tag">${esc(CAT[f.c])}</span>${would}${count}${stand}${esc(f.t)}</h3>`
    + `<div>${esc(f.x)}</div>${f.pt ? `<div class="good">A patch for this pair is installed: ${esc(f.pt)}.</div>` : ""}${f.adv ? `<div class="adv">What to do: ${esc(f.adv)}</div>` : ""}${rec}${tally}${vals}${items}</div>`;
}
let current = [];
function draw() {
  current = F.filter(matches);
  $("count").textContent = `${current.length} of ${F.length} cards shown (${current.reduce((a, f) => a + f.n1, 0)} findings and files in them)`;
  $("list").innerHTML = current.slice(0, shown).map((f, i) => card(f, i)).join("");
  $("more").hidden = current.length <= shown;
  // A list is drawn when it is opened (a group can hold thousands of records).
  for (const d of $("list").querySelectorAll("details[data-at]"))
    lazyList(d, current);
}
// A group's list is drawn when it is opened; "at" indexes the findings the cards were drawn from.
function lazyList(d, from) {
  d.ontoggle = () => { if (d.open && !d.dataset.done) { d.dataset.done = 1; d.insertAdjacentHTML("beforeend", list(from[+d.dataset.at], +d.dataset.from, Infinity)); } };
}
$("more").onclick = () => { shown += 500; draw(); };
$("q").oninput = () => { shown = 200; draw(); };
$("mod").onchange = () => { shown = 200; draw(); };
function perMod() {
  const cats = Object.keys(CAT);
  let t = `<tr><th>#</th><th>Mod</th><th>Where</th>` + cats.map(c => `<th>${esc(CAT[c])}</th>`).join("") + `</tr>`;
  for (const m of MODS) {
    const mine = F.filter(f => f.mods.includes(m.name));
    t += `<tr data-mod="${esc(m.name)}"><td>${m.order}</td><td>${esc(m.name)}${m.title ? `<div class="sub">${esc(m.title)}</div>` : ""}</td><td>${esc(m.where)}${m.code ? ", code" : ""}</td>`
      + cats.map(c => { const n = mine.filter(f => f.c === c).reduce((a, f) => a + f.n1, 0); return `<td class="num">${n || ""}</td>`; }).join("") + `</tr>`;
  }
  $("modtable").innerHTML = t;
  for (const tr of $("modtable").querySelectorAll("tr[data-mod]")) tr.onclick = () => showMod(tr.dataset.mod);
}
// One mod in full: what its file holds, what it requires, its load-order rules, and every finding it is in (hidden kinds too), each kind drawn
// only when opened.
function showMod(name) {
  const m = MODS.find(x => x.name === name), at = MODS.indexOf(m), [records, made, edits, copies, deletes, types, requires] = m.file || [];
  const mine = F.filter(f => f.mods.includes(name));
  let h = `<h2>#${m.order} ${esc(m.name)}</h2>${m.title ? `<div class="sub">${esc(m.title)}</div>` : ""}<p>${esc(m.where)}${m.code ? ", code mod" : ""}. <button id="modFindings">Show its findings in the Findings tab</button></p>`;
  if (records != null) {
    h += `<p>Its file holds ${records} record${records === 1 ? "" : "s"}: ${made} it makes, ${edits} edits of existing records (only the changed fields), ${copies} full copies of records made elsewhere (the original game or other mods)${deletes ? `, ${deletes} deletions` : ""}.</p>`;
    if (types) h += `<details><summary>By type</summary>${Object.entries(types).sort((a, b) => b[1] - a[1]).map(([k, n]) => `${esc(k)} ${n}`).join(", ")}</details>`;
  }
  if (requires) h += `<p>Requires: ${requires.map(r => esc(r) + (MODS.some(x => x.name === r) ? "" : ` <span class="sub">(not enabled)</span>`)).join(", ")}</p>`;
  if (LO) {
    const rs = RULES.filter(r => r.a === m.name0 || r.b === m.name0);
    if (rs.length) h += `<p>Load order rules:</p><ul>` + rs.map(r => `<li>${esc(ruleText(r))} (${CONF[r.c]}; ${POS[r.b] < POS[r.a] ? "kept now" : `<span class="warn">broken now</span>`})</li>`).join("") + `</ul>`;
  }
  h += `<h3>Findings it is in</h3>` + (mine.length ? Object.keys(CAT).map(c => {
    const fs = mine.filter(f => f.c === c);
    if (!fs.length) return "";
    const n = fs.reduce((a, f) => a + f.n1, 0);
    return `<details data-cat="${c}"><summary>${esc(CAT[c])}: ${fs.length}${n > fs.length ? ` (${n} records)` : ""}</summary></details>`;
  }).join("") : `<p class="sub">None.</p>`);
  $("modpanel").innerHTML = h;
  $("modpanel").hidden = false;
  $("modFindings").onclick = () => { $("mod").value = name; tab(true); draw(); };
  for (const d of $("modpanel").querySelectorAll("details[data-cat]"))
    d.ontoggle = () => {
      if (!d.open || d.dataset.done) return;
      d.dataset.done = 1;
      const fs = mine.filter(f => f.c === d.dataset.cat);
      d.insertAdjacentHTML("beforeend", fs.map((f, i) => card(f, i)).join(""));
      for (const x of d.querySelectorAll("details[data-at]")) lazyList(x, fs);
    };
  $("modpanel").scrollIntoView?.();
}
function tab(which) {
  if (which === true) which = "findings"; else if (which === false) which = "permod";
  for (const [id, b] of [["findings", "tabF"], ["permod", "tabM"], ["order", "tabL"]]) { $(id).hidden = id !== which; $(b).classList.toggle("on", id === which); }
}
$("tabF").onclick = () => tab("findings");
$("tabM").onclick = () => { perMod(); tab("permod"); };
$("tabL").onclick = () => { loadOrder(); tab("order"); };
// ---- Load order: the same rules and order as the scanner (Ordering.cs), worked out here for What if and preferences. ----
const LO = D.lo;
const CONF = ["required", "your rule", "likely"];
const POS = {}; D.mods.forEach((m, i) => POS[m[0]] = i);           // name index -> place now (0-based)
const NOW = D.mods.map(m => m[0]);                                   // name indexes in the order now
const CONTESTED = new Set(["RealConflict", "ListConflict", "DeletedAndEdited", "ReplacedWhole", "Expected"]);
const CONTESTS = F.filter(f => CONTESTED.has(f.c) && f.k !== "code-override").map(f => {
  const seen = new Set(), mods = [];
  if (f.v && f.v.length) { for (const [m, val] of f.v) if (!seen.has(m)) { seen.add(m); mods.push([m, val]); } }
  else for (const m of f.m) if (!seen.has(m)) { seen.add(m); mods.push([m, "#" + m]); }
  return { f, mods, w: f.n1 };
}).filter(c => c.mods.length >= 2);
const RULES = LO ? LO.r.map(([b, a, c, src, why, ev, rr]) => ({ b, a, c, src, why, ev, rr })) : [];
D.mods.forEach((m, i) => MODS[i].name0 = m[0]);
// A rule's evidence: the quoted sentence or the first records, and every record behind a "creator" rule.
function evidence(r) {
  if (!r.ev && !r.rr) return "";
  return `<details><summary>Evidence</summary>${esc(r.ev || "")}${r.rr ? `<div class="sub">All ${r.rr.length} record${r.rr.length === 1 ? "" : "s"} ${esc(NAME(r.a))} changes that ${esc(NAME(r.b))} made:</div><div>${r.rr.map(esc).join(", ")}</div>` : ""}</details>`;
}
function placesOf(order) { const p = {}; order.forEach((m, i) => p[m] = i); return p; }
function winner(c, p) { let best = null; for (const x of c.mods) if (p[x[0]] !== undefined && (best === null || p[x[0]] > p[best[0]])) best = x; return best; }
const WIN_NOW = CONTESTS.map(c => winner(c, placesOf(NOW)));
function changes(order) {
  const p = placesOf(order), out = [];
  CONTESTS.forEach((c, i) => { const w = winner(c, p), was = WIN_NOW[i]; if (w[0] !== was[0] && w[1] !== was[1]) out.push({ c, from: was[0], to: w[0] }); });
  return out;
}
function broken(order, rules) { const p = placesOf(order); return rules.map((r, i) => i).filter(i => p[rules[i].b] > p[rules[i].a]); }

// Solve: the order of n mods (now 0..n-1) keeping every edge [before, after] and moving the fewest (Dilworth / König), as Ordering.Solve.
function findCycle(n, edges) {
  const out = Array.from({ length: n }, () => []); edges.forEach(([b, a], e) => { if (b !== a) out[b].push(e); });
  const state = new Uint8Array(n), via = new Int32Array(n);
  for (let s = 0; s < n; s++) {
    if (state[s]) continue;
    const stack = [[s, 0]]; state[s] = 1; via[s] = -1;
    while (stack.length) {
      const top = stack.pop(), [node, next] = top;
      if (next >= out[node].length) { state[node] = 2; continue; }
      stack.push([node, next + 1]);
      const e = out[node][next], to = edges[e][1];
      if (!state[to]) { state[to] = 1; via[to] = e; stack.push([to, 0]); }
      else if (state[to] === 1) { const cyc = [e]; for (let at = node; at !== to; at = edges[via[at]][0]) cyc.push(via[at]); return cyc.reverse(); }
    }
  }
  return [];
}
function closure(n, succ) {
  const reach = new Array(n), state = new Uint8Array(n);
  for (let u = 0; u < n; u++) {
    if (state[u]) continue;
    const stack = [[u, 0]]; state[u] = 1;
    while (stack.length) {
      const [node, next] = stack.pop();
      if (next < succ[node].length) { stack.push([node, next + 1]); const v = succ[node][next]; if (!state[v]) { state[v] = 1; stack.push([v, 0]); } continue; }
      const r = new Uint8Array(n); for (const v of succ[node]) { r[v] = 1; const rv = reach[v]; for (let w = 0; w < n; w++) if (rv[w]) r[w] = 1; }
      reach[node] = r; state[node] = 2;
    }
  }
  return reach;
}
function konig(n, q) {
  const mR = new Int32Array(n).fill(-1), mL = new Int32Array(n).fill(-1);
  function aug(u, seen) { for (const v of q[u]) { if (seen[v]) continue; seen[v] = 1; if (mR[v] < 0 || aug(mR[v], seen)) { mR[v] = u; mL[u] = v; return true; } } return false; }
  for (let u = 0; u < n; u++) if (q[u].length) aug(u, new Uint8Array(n));
  const zl = new Uint8Array(n), zr = new Uint8Array(n), queue = [];
  for (let u = 0; u < n; u++) if (mL[u] < 0) { zl[u] = 1; queue.push(u); }
  while (queue.length) { const u = queue.shift(); for (const v of q[u]) { if (zr[v]) continue; zr[v] = 1; const w = mR[v]; if (w >= 0 && !zl[w]) { zl[w] = 1; queue.push(w); } } }
  const moved = new Set(); for (let v = 0; v < n; v++) if (!zl[v] || zr[v]) moved.add(v); return moved;
}
function build(n, edges, moved) {
  const succ = Array.from({ length: n }, () => []), deg = new Int32Array(n);
  const edge = (b, a) => { if (b === a) return; succ[b].push(a); deg[a]++; };
  for (const [b, a] of edges) edge(b, a);
  let last = -1; for (let i = 0; i < n; i++) { if (moved.has(i)) continue; if (last >= 0) edge(last, i); last = i; }
  const ready = []; for (let i = 0; i < n; i++) if (!deg[i]) ready.push(i);
  const order = [];
  while (ready.length) {
    let k = 0; for (let j = 1; j < ready.length; j++) if (ready[j] < ready[k]) k = j;
    const u = ready.splice(k, 1)[0]; order.push(u);
    for (const v of succ[u]) if (--deg[v] === 0) ready.push(v);
  }
  return order.length === n ? order : build(n, edges, new Set(Array.from({ length: n }, (_, i) => i)));
}
function* combos(items, k) {
  const at = Array.from({ length: k }, (_, i) => i);
  while (true) {
    yield at.map(i => items[i]);
    let j = k - 1; while (j >= 0 && at[j] === items.length - k + j) j--;
    if (j < 0) return;
    at[j]++; for (let x = j + 1; x < k; x++) at[x] = at[x - 1] + 1;
  }
}
function choose(n, k) { let r = 1; for (let i = 1; i <= k; i++) { r = r * (n - k + i) / i; if (r > 1e6) return r; } return r; }
function solve(n, edges, cost) {
  const cycle = findCycle(n, edges);
  if (cycle.length) return { order: null, cycle, moved: new Set() };
  const succ = Array.from({ length: n }, () => []); for (const [b, a] of edges) if (b !== a) succ[b].push(a);
  const reach = closure(n, succ), q = [], pairs = [];
  for (let u = 0; u < n; u++) { q.push([]); for (let v = 0; v < u; v++) if (reach[u][v]) { q[u].push(v); pairs.push([u, v]); } }
  if (!pairs.length) return { order: Array.from({ length: n }, (_, i) => i), cycle: [], moved: new Set() };
  let moved = konig(n, q), best = build(n, edges, moved);
  const involved = [...new Set(pairs.flat())].sort((x, y) => y - x);
  const dist = o => o.reduce((s, m, i) => s + Math.abs(m - i), 0);
  if (cost && involved.length <= 22 && moved.size < involved.length && choose(involved.length, moved.size) <= 20000) {
    let score = [cost(best), dist(best)];
    for (const pick of combos(involved, moved.size)) {
      const set = new Set(pick);
      if (pairs.some(([u, v]) => !set.has(u) && !set.has(v))) continue;
      const o = build(n, edges, set), s = [cost(o), dist(o)];
      if (s[0] < score[0] || (s[0] === score[0] && s[1] < score[1])) { score = s; best = o; moved = set; }
    }
  }
  return { order: best, cycle: [], moved };
}
// The closest order keeping these rules: {order (name indexes) | null, cycle (rule indexes), moves}.
function closest(rules) {
  const edges = rules.map(r => [POS[r.b], POS[r.a]]);
  const cost = o => changes(o.map(i => NOW[i])).reduce((s, x) => s + x.c.w, 0);
  const sol = solve(NOW.length, edges, cost);
  if (!sol.order) return { order: null, cycle: sol.cycle, moves: [] };
  const order = sol.order.map(i => NOW[i]), moves = [];
  sol.order.forEach((m, p) => {
    if (!sol.moved.has(m)) return;
    let because = rules.map((r, i) => i).filter(i => (edges[i][0] === m || edges[i][1] === m) && edges[i][0] > edges[i][1]);
    if (!because.length) because = rules.map((r, i) => i).filter(i => (edges[i][0] === m && sol.moved.has(edges[i][1])) || (edges[i][1] === m && sol.moved.has(edges[i][0])));
    moves.push({ mod: NOW[m], from: m + 1, to: p + 1, below: p === 0 ? -1 : order[p - 1], conf: because.length ? Math.min(...because.map(i => rules[i].c)) : 2, rules: because });
  });
  return { order, cycle: [], moves };
}

const fromDesc = r => /description/.test(r.src);
function ruleText(r) { return `${NAME(r.a)} after ${NAME(r.b)}: ${r.why}`; }
function movesTable(moves, rules, filter) {
  const rows = moves.filter(m => !filter || filter.has(m.conf));
  if (!rows.length) return `<p class="sub">No moves${filter ? " with the ticked confidence" : ""}.</p>`;
  return `<table><tr><th>Step</th><th>Move</th><th>To</th><th>Why</th><th>Confidence</th></tr>` + rows.map((m, i) => {
    const rs = m.rules.map(x => rules[x]);
    const why = rs.length ? rs.map(r => esc(r.why) + evidence(r)).join("<br>")
      : "to keep the order of the mods it sits between after the other moves";
    const desc = rs.some(r => fromDesc(r) && r.c === m.conf) ? " (from a description: check it)" : "";
    return `<tr><td>${i + 1}</td><td>${esc(NAME(m.mod))} <span class="sub">(now #${m.from})</span></td><td>${m.below < 0 ? "the top of the list" : "just below " + esc(NAME(m.below))} <span class="sub">(#${m.to})</span></td><td>${why}</td><td>${CONF[m.conf]}${desc}</td></tr>`;
  }).join("") + `</table>`;
}
function changesList(list, limit = 200) {
  if (!list.length) return `<p class="sub">No conflict changes its winner.</p>`;
  const total = list.reduce((s, x) => s + x.c.w, 0);
  return `<p>${total} conflict${total === 1 ? "" : "s"} would get another winner:</p><table><tr><th>Conflict</th><th>Kind</th><th>Wins now</th><th>Would win</th></tr>`
    + list.slice(0, limit).map(x => `<tr><td>${esc(x.c.f.t)}${x.c.w > 1 ? ` <span class="sub">(${x.c.w} records)</span>` : ""}</td><td>${esc(CAT[x.c.f.c])}</td><td>${esc(NAME(x.from))}</td><td>${esc(NAME(x.to))}</td></tr>`).join("")
    + `</table>` + (list.length > limit ? `<p class="sub">and ${list.length - limit} more.</p>` : "");
}
function cycleText(cycle, rules) {
  return `<p class="warn">These rules contradict each other, so no order can keep them all:</p><ul>` + cycle.map(i => rules[i])
    .map(r => `<li>${esc(NAME(r.a))} must load after ${esc(NAME(r.b))} (${CONF[r.c]}${fromDesc(r) ? ", from a description" : ""}: ${esc(r.why)})</li>`).join("") + `</ul>`;
}
function copyOrder(order, button) {
  const text = order.map(NAME).join("\n");
  const done = ok => { button.textContent = ok ? "Copied" : "Select the text below and copy it"; if (!ok) { const t = document.createElement("textarea"); t.value = text; t.rows = 10; t.cols = 60; button.after(t); t.select(); } };
  if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(text).then(() => done(true), () => done(false)); else done(false);
}
const APPLY = `How to apply: Dr Feelgood never changes your mod list. In the Meitou launcher, open Mods and sort by Load order. Select a mod and drag it by its handle to its new place (or move it with Alt+Up / Alt+Down or the move buttons, 1 or 10 places at a time; Ctrl+click selects several). Do the moves in the order listed: each puts a mod just below the mod named. The launcher saves the list at once, and its Arrange button can also place mods after their declared requirements.`;

function loadOrder() {
  const el = $("order");
  if (el.dataset.done) return;
  el.dataset.done = 1;
  if (!LO) { el.innerHTML = `<p>This report has no load order suggestions (it was made by an older version). Scan again.</p>`; return; }
  const moves = LO.mv.map(([mod, from, to, below, conf, rules]) => ({ mod, from, to, below, conf, rules }));
  const counts = [0, 1, 2].map(c => moves.filter(m => m.conf === c).length);
  let head;
  if (LO.cy.length) head = cycleText(LO.cy, RULES) + `<p>Fix one of these (in rules.json, or by turning a mod off) and scan again.</p>`;
  else if (!moves.length) head = `<p class="good"><b>Your load order is fine:</b> it keeps all ${RULES.length} rules (${RULES.filter(r => r.c === 0).length} required, ${RULES.filter(r => r.c === 2).length} likely${RULES.some(r => r.c === 1) ? `, ${RULES.filter(r => r.c === 1).length} yours` : ""}). Nothing to move.</p>`;
  else head = `<p><b>${moves.length} suggested move${moves.length === 1 ? "" : "s"}:</b> ${counts[0]} required, ${counts[2]} likely${counts[1] ? `, ${counts[1]} for your rules` : ""}.</p>`;
  const sugg = LO.s ? LO.s : null;
  const winners = sugg && moves.length ? changes(sugg) : [];
  let html = `<p class="sub">For the load order at the time of the scan (${esc(D.h.finished.replace("T", " ").replace("Z", " UTC"))}). If you changed your mods since, scan again.</p>` + head;
  if (moves.length) {
    html += `<div class="group">` + [0, 1, 2].map(c => `<label><input type="checkbox" data-conf="${c}" checked> ${CONF[c]} (${counts[c]})</label>`).join("") + `</div><div id="movelist"></div>`;
    html += `<p><button id="copySugg">Copy suggested order</button> <span class="sub">(every enabled mod, one name per line)</span></p>`;
    html += `<h3>What the suggested order changes</h3>` + (LO.fx.length ? `<p>It fixes: ${LO.fx.map(esc).join("; ")}.</p>` : "") + changesList(winners);
    if (LO.ch) {
      const k = LO.ch;
      html += `<p>Checked by scanning the suggested order again (${k.s.toFixed(1)} s, nothing written): <b class="${k.rb ? "warn" : "good"}">${k.rb ? k.rb + " required rules broken" : "no required rule broken"}</b>; mods loading before a mod they need: ${k.lb} now, ${k.la} after.</p>`
        + [["Findings that go", k.g], ["Findings that appear", k.n], ["Records whose findings change", k.c]].filter(x => x[1].length)
          .map(([t, l]) => `<details><summary>${t} (${l.length})</summary><ul>${l.map(x => `<li>${esc(x)}</li>`).join("")}</ul></details>`).join("");
    }
  } else if (LO.s) html += `<p><button id="copySugg">Copy the current order</button></p>`;
  html += `<p class="apply">${esc(APPLY)}</p>`;
  html += `<h3>Rules (${RULES.length})</h3>` + (RULES.length ? `<table><tr><th>Mod</th><th>loads after</th><th>Why</th><th>Confidence</th><th>Kept now</th></tr>`
    + RULES.map(r => `<tr><td>${esc(NAME(r.a))}</td><td>${esc(NAME(r.b))}</td><td>${esc(r.why)}${evidence(r)}</td><td>${CONF[r.c]}${fromDesc(r) ? " (from a description)" : ""}</td><td>${POS[r.b] < POS[r.a] ? "yes" : `<span class="warn">no</span>`}</td></tr>`).join("") + `</table>` : `<p class="sub">None.</p>`);
  if (LO.no.length) html += `<h3>Notes</h3><ul>` + LO.no.map(n => `<li>${esc(n)}</li>`).join("") + `</ul>`;
  html += `<h3>What if</h3><p class="sub">Move a mod and see what would change, worked out in this page from the scan. Nothing is saved.</p>
<p><select id="wiMod"></select> to place <input id="wiPos" type="number" min="1" max="${NOW.length}" style="width:5em"> <button id="wiGo">Move</button> <button id="wiReset">Back to the order now</button> <button id="wiCopy">Copy this order</button></p>
<div id="wiOut"></div><details><summary>Drag mods in the list</summary><ol id="wiList" class="drag"></ol></details>`;
  html += `<h3>Your choice: who wins the real conflicts</h3><p class="sub">Who wins each real conflict between two mods now, and what to move if you prefer the other mod's values. Nothing here is recommended. Tick the ones you want the other way round, then work out the closest order.</p>
<p><label><input type="checkbox" id="prLikely" checked> also keep the likely rules</label> <button id="prGo">Work out the order</button> <button id="prCopy" hidden>Copy this order</button></p><div id="prOut"></div><div id="prList"></div>`;
  el.innerHTML = html;

  const filter = new Set([0, 1, 2]);
  const drawMoves = () => { const m = $("movelist"); if (m) m.innerHTML = movesTable(moves, RULES, filter); };
  for (const box of el.querySelectorAll("input[data-conf]")) box.onchange = () => { box.checked ? filter.add(+box.dataset.conf) : filter.delete(+box.dataset.conf); drawMoves(); };
  drawMoves();
  if ($("copySugg")) $("copySugg").onclick = e => copyOrder(LO.s || NOW, e.target);

  // What if.
  let wi = NOW.slice();
  for (const m of NOW) { const o = document.createElement("option"); o.value = m; o.textContent = `#${POS[m] + 1} ${NAME(m)}`; $("wiMod").append(o); }
  const drawWhatIf = () => {
    const before = new Set(broken(NOW, RULES)), after = broken(wi, RULES), now = new Set(after);
    const appear = after.filter(i => !before.has(i)), gone = [...before].filter(i => !now.has(i));
    const reqBroken = appear.filter(i => RULES[i].c === 0);
    let out = wi.every((m, i) => m === NOW[i]) ? `<p class="sub">The order now.</p>` : "";
    if (reqBroken.length) out += `<p class="warn"><b>Warning: this breaks a required rule.</b> ` + reqBroken.map(i => esc(ruleText(RULES[i]))).join("; ") + `</p>`;
    if (appear.length - reqBroken.length) out += `<p class="warn">Breaks: ` + appear.filter(i => RULES[i].c !== 0).map(i => `${esc(ruleText(RULES[i]))} (${CONF[RULES[i].c]})`).join("; ") + `</p>`;
    if (gone.length) out += `<p class="good">Now kept: ` + gone.map(i => esc(ruleText(RULES[i]))).join("; ") + `</p>`;
    $("wiOut").innerHTML = out + changesList(changes(wi));
    $("wiList").innerHTML = wi.map((m, i) => `<li draggable="true" data-m="${m}">${esc(NAME(m))}${m !== NOW[i] ? ` <span class="sub">(was #${POS[m] + 1})</span>` : ""}</li>`).join("");
    for (const li of $("wiList").children) {
      li.ondragstart = e => e.dataTransfer.setData("text/plain", li.dataset.m);
      li.ondragover = e => e.preventDefault();
      li.ondrop = e => { e.preventDefault(); const m = +e.dataTransfer.getData("text/plain"), to = wi.indexOf(+li.dataset.m); wi = wi.filter(x => x !== m); wi.splice(to, 0, m); drawWhatIf(); };
    }
  };
  $("wiGo").onclick = () => { const m = +$("wiMod").value, p = Math.max(1, Math.min(NOW.length, +$("wiPos").value || 1)); wi = wi.filter(x => x !== m); wi.splice(p - 1, 0, m); drawWhatIf(); };
  $("wiReset").onclick = () => { wi = NOW.slice(); drawWhatIf(); };
  $("wiCopy").onclick = e => copyOrder(wi, e.target);
  drawWhatIf();

  // Preferences (rule 7): per pair, who wins now; ticking asks for the other to load later.
  $("prList").innerHTML = LO.co.length ? `<table><tr><th>I want</th><th>Wins now</th><th>Over</th><th>Conflicts</th><th>If you prefer the other</th></tr>` + LO.co.map(([w, o, n, ex, blocked], i) =>
    `<tr><td><input type="checkbox" data-pref="${i}"></td><td>${esc(NAME(w))}</td><td>${esc(NAME(o))}</td><td>${n}<div class="sub">${esc(ex)}</div></td><td>${blocked.length
      ? `<span class="warn">Not without breaking: ${blocked.map(x => esc(ruleText(RULES[x]))).join("; ")}</span>`
      : `If you want ${esc(NAME(o))}'s values, load ${esc(NAME(o))} after ${esc(NAME(w))}.`}</td></tr>`).join("") + `</table>` : `<p class="sub">No real conflicts between two mods.</p>`;
  let prOrder = null;
  $("prGo").onclick = () => {
    const picked = [...el.querySelectorAll("input[data-pref]:checked")].map(b => LO.co[+b.dataset.pref]);
    const rules = RULES.filter(r => r.c !== 2 || $("prLikely").checked).concat(picked.map(([w, o]) => ({ b: w, a: o, c: 1, src: "preference", why: `you want ${NAME(o)} to win over ${NAME(w)}` })));
    const res = closest(rules);
    $("prCopy").hidden = !res.order;
    prOrder = res.order;
    $("prOut").innerHTML = !res.order ? `<p class="warn"><b>Impossible:</b></p>` + cycleText(res.cycle, rules)
      : (res.moves.length ? movesTable(res.moves, rules) : `<p class="good">The order now already gives this.</p>`) + changesList(changes(res.order));
  };
  $("prCopy").onclick = e => copyOrder(prOrder || NOW, e.target);
}

draw();
</script>
</body>
</html>
""";
}
