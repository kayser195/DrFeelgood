using System.Diagnostics;
using System.Text.RegularExpressions;
using Meitou.Content;
using Meitou.Data;
using Meitou.Data.Fcs;

namespace DrFeelgood.Core;

/// <summary>
/// What to scan.
/// </summary>
public sealed class ScanOptions
{
    /// <summary>The Kenshi folder (the one with <c>data/</c>).</summary>
    public required string GameRoot { get; init; }
    /// <summary>The <c>mods.cfg</c> to read; null: the install's.</summary>
    public string? ModsCfg { get; init; }
    /// <summary>The MeitouClient version code mods are checked against (<c>0.34.0</c>); null: not checked.</summary>
    public string? MeitouVersion { get; init; }
    /// <summary>The game's log to read code mods' own messages from; null: none.</summary>
    public string? LogFile { get; init; }
    /// <summary>The running game's merged data, to see what code mods changed at start; null outside the game.</summary>
    public GameDatabase? Live { get; init; }
    /// <summary>Progress text, called from the scanning thread.</summary>
    public Action<string>? Progress { get; init; }
    /// <summary>A record string id whose statements are written to <see cref="Progress"/> as they are compared (for checking the scan).</summary>
    public string? Explain { get; init; }
    /// <summary>Stops the scan between steps.</summary>
    public CancellationToken Cancel { get; init; }
    /// <summary>The player's load-order rules (<c>rules.json</c>); null: none.</summary>
    public string? RulesFile { get; init; }
    /// <summary>A load order to scan instead of mods.cfg's (the check of the suggested order); null: mods.cfg.</summary>
    public IReadOnlyList<string>? Order { get; init; }
    /// <summary>Leave the findings ungrouped (the order check compares them one by one).</summary>
    public bool Raw { get; init; }
    /// <summary>Whether to scan the suggested order again to check it (not when this scan is that check).</summary>
    public bool CheckOrder { get; init; } = true;
}

/// <summary>
/// The scan: reads the load order, each enabled mod's file and the base game, all read-only, and returns what it found. Runs on any thread;
/// it touches no game state (the live data, when given, is only read).
/// </summary>
public static partial class Scan
{
    /// <summary>The scanner's version, in reports.</summary>
    public const string Version = "2.2.1";

    /// <summary>
    /// Scans. A cancelled scan returns what it found so far, marked <see cref="ScanResult.Cancelled"/>.
    /// </summary>
    public static ScanResult Run(ScanOptions options)
    {
        var clock = Stopwatch.StartNew();
        var result = new ScanResult();
        var cancel = options.Cancel;
        void Say(string text) => options.Progress?.Invoke(text);

        Ordering.RuleSet? rules = null;
        try
        {
            rules = Steps(options, result, Say, cancel);
        }
        catch (OperationCanceledException)
        {
            result.Cancelled = true;
            result.Limits.Insert(0, "The scan was cancelled before it finished: the results are incomplete.");
        }

        if (!result.Cancelled && rules is not null) Advise(options, result, rules, Say);

        if (!options.Raw)
        {
            result.Findings = [.. Sorted(Grouping.Apply(result.Findings, result.Mods))];
            Grouping.MarkPatches(result);
        }
        result.Seconds = Math.Round(clock.Elapsed.TotalSeconds, 2);
        result.Finished = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ");
        return result;
    }

    /// <summary>
    /// The load-order suggestions (they only suggest: nothing is written), and the suggested order scanned again in memory to check it: what changes,
    /// and that it breaks no required rule.
    /// </summary>
    static void Advise(ScanOptions options, ScanResult result, Ordering.RuleSet rules, Action<string> say)
    {
        say("Working out the load order");
        var advice = Ordering.Advise(result.Mods, result.Findings, rules.Rules(), rules.Notes);
        result.LoadOrder = advice;
        if (!options.CheckOrder || advice.Suggested is not { } suggested || advice.Moves.Count == 0) return;

        var clock = Stopwatch.StartNew();
        var check = Run(new ScanOptions
        {
            GameRoot = options.GameRoot, ModsCfg = options.ModsCfg, MeitouVersion = options.MeitouVersion, LogFile = options.LogFile,
            RulesFile = options.RulesFile, Order = suggested, CheckOrder = false, Cancel = options.Cancel,
            Progress = text => say("Checking the suggested order: " + text),
            Raw = true,
        });
        if (check.Cancelled) return;
        var verdict = new OrderCheck
        {
            Seconds = Math.Round(clock.Elapsed.TotalSeconds, 2),
            RequiredBroken = Broken(check, Confidence.Required),
            LoadsTooLateBefore = result.Findings.Count(f => f.Kind == "requirement-later"),
            LoadsTooLateAfter = check.Findings.Count(f => f.Kind == "requirement-later"),
        };
        Ordering.Compare(verdict, result.Findings, check.Findings);
        advice.Check = verdict;
    }

    /// <summary>How many rules of <paramref name="confidence"/> the scanned order breaks (a mod above one it must load after).</summary>
    public static int Broken(ScanResult result, Confidence confidence)
    {
        var at = result.Mods.Select((m, i) => (m.Name, i)).GroupBy(x => x.Name).ToDictionary(g => g.Key, g => g.First().i, StringComparer.Ordinal);
        return result.LoadOrder?.Rules.Count(r => r.Confidence == confidence && at[r.Before] > at[r.After]) ?? 0;
    }

    static Ordering.RuleSet Steps(ScanOptions options, ScanResult result, Action<string> say, CancellationToken cancel)
    {
        say("Reading the mod list");
        var install = GameInstall.Open(options.GameRoot);
        var order = new LoadOrderReader(install, options.ModsCfg, options.Order);
        result.Game = install.Root;
        result.ModsCfg = order.ModsCfg;
        result.Stamp = order.Stamp();
        CodeModVersion? meitou = options.MeitouVersion is { } v && CodeModVersion.TryParse(v.TrimStart('v'), out var parsed) ? parsed : null;
        result.MeitouVersion = meitou?.ToString() ?? "";

        var mods = Describe(order);
        result.Mods = mods;
        var findings = result.Findings;

        // Can't-load checks that need no records.
        findings.AddRange(LoadChecks.Lines(order));
        foreach (var mod in mods) findings.AddRange(LoadChecks.File(order, mod));
        foreach (var mod in mods) findings.AddRange(LoadChecks.Requirements(order, mods, mod));
        findings.AddRange(LoadChecks.Code(order, mods, meitou));
        cancel.ThrowIfCancellationRequested();

        say("Loading the original game data");
        var baseGame = GameDatabase.Load(LoadOrder.BaseGame(install));
        cancel.ThrowIfCancellationRequested();

        var readable = mods.Where(m => m.Loads).ToList();
        var index = mods.Select((m, i) => (m.Name, i)).ToDictionary(x => x.Name, x => x.i);

        // What code mods changed at start (only in the running game).
        var codeTouched = options.Live is { } live ? CodeEdits.Touched(live, mods) : [];

        // Pass 1: which records two or more mods touch.
        var count = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < readable.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            say($"Looking through mod {i + 1} of {readable.Count}: {readable[i].Name}");
            // Every record of the file (MeitouClient's ModRecordScan lists only those its path check needs, so it is not used here).
            FcsFile file;
            try
            {
                file = FcsReader.ReadFile(readable[i].Path);
            }
            catch (Exception e) when (Unreadable(e))
            {
                continue; // reported in pass 2
            }
            foreach (var id in file.Records.Select(r => r.StringId).Distinct())
                count[id] = count.GetValueOrDefault(id) + 1;
        }
        var interesting = new HashSet<string>(count.Where(c => c.Value >= 2).Select(c => c.Key), StringComparer.Ordinal);
        interesting.UnionWith(codeTouched.Keys);
        result.Stats["records touched by mods"] = count.Count;
        result.Stats["records touched by two or more mods"] = count.Count(c => c.Value >= 2);
        count.Clear();

        say("Indexing the game's files");
        var assets = new Assets(install.Root,
            [install.DataDirectory, .. readable.Select(m => Path.GetDirectoryName(m.Path)!)],
            name => order.OnDisk.TryGetValue(name, out var info) ? info.Folder : null, cancel);
        result.Stats["files indexed"] = assets.Indexed;
        bool IsEnabled(string name) => index.ContainsKey(name);

        // Pass 2: what each mod says about those records; missing files.
        var touches = new Dictionary<string, List<Touch>>(StringComparer.Ordinal);
        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        var descriptions = new Dictionary<string, string>(StringComparer.Ordinal);
        long records = 0;
        for (int i = 0; i < readable.Count; i++)
        {
            cancel.ThrowIfCancellationRequested();
            var mod = readable[i];
            int at = index[mod.Name];
            say($"Reading mod {i + 1} of {readable.Count}: {mod.Name}");

            FcsFile file;
            try
            {
                file = FcsReader.ReadFile(mod.Path);
            }
            catch (Exception e) when (Unreadable(e))
            {
                findings.Add(LoadChecks.Damaged(mod, e.Message));
                continue;
            }

            mod.Records = file.Records.Count;
            var types = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (var record in file.Records)
            {
                string type = Words.Type(record.RecordType);
                types[type] = types.GetValueOrDefault(type) + 1;
                if (record.IsRemoved) mod.Deletes++;
                else if (record.IsModified) mod.Edits++;
                else if (Conflicts.Owner(record.StringId) is { } maker ? Grouping.SameMod(maker, mod.Name) : baseGame.Find(record.StringId) is null) mod.Made++;
                else mod.Copies++;
            }
            mod.Types = types;
            records += file.Records.Count;
            var missing = new List<(string Record, string Field, string File, string Why)>();
            var missingIds = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var record in file.Records)
            {
                var known = baseGame.Find(record.StringId);
                if (known is null && record.Name.Length > 0) names.TryAdd(record.StringId, record.Name);

                if (!record.IsRemoved)
                {
                    foreach (var (field, value) in record.Filenames)
                    {
                        if (known is not null && known.Filenames.TryGetValue(field, out var was) && was == value) continue;
                        if (assets.Missing(value, IsEnabled) is { } why)
                        {
                            missing.Add((Words.Record(record.Name, record.StringId), field, value, why));
                            missingIds.TryAdd(value, record.StringId);
                        }
                    }
                }

                if (!interesting.Contains(record.StringId)) continue;

                bool exists = known is not null || touches.ContainsKey(record.StringId);
                var touch = Statements.Of(record, at, record.IsRenamed || !exists);
                if (!touches.TryGetValue(record.StringId, out var list)) touches[record.StringId] = list = [];
                list.RemoveAll(t => t.Mod == at);
                list.Add(touch);
            }

            if (missing.Count > 0) findings.Add(MissingFiles(mod, missing, missingIds));
            if (LoadChecks.Empty(mod, Path.GetDirectoryName(mod.Path)!) is { } empty) findings.Add(empty);
            string description = Description(order, mod, file);
            descriptions[mod.Name] = description;
            foreach (var need in LoadChecks.DescribedNeeds(order, mods, mod, description)) findings.Add(need);
        }
        result.Stats["records read"] = records;
        findings.AddRange(LoadChecks.Copies(order, mods)); // after pass 2, which counts each file's records

        say("Comparing the mods");
        string NameOf(string id) => baseGame.Find(id)?.Name is { Length: > 0 } n ? n : names.GetValueOrDefault(id) ?? id;
        var declared = Declared(order, mods);
        var conflicts = new Conflicts(mods, baseGame, (later, earlier) => declared[later].Contains(mods[earlier].Name), NameOf);
        int done = 0;
        foreach (var (id, list) in touches)
        {
            if ((++done & 1023) == 0)
            {
                cancel.ThrowIfCancellationRequested();
                say($"Comparing the mods: {done} of {touches.Count} records");
            }
            if (id == options.Explain)
            {
                foreach (var t in list)
                    say($"explain {id}: {mods[t.Mod].Name} {(t.Removed ? "removes" : t.Whole ? "whole" : "changes")}: "
                        + string.Join("; ", t.Statements.Select(x => $"{x.Key}={x.Value ?? "(removed)"} [base {Statements.BaseValue(baseGame.Find(id), x) ?? "-"}]")));
            }
            conflicts.Record(id, list, findings);
        }
        result.Stats["records compared"] = touches.Count;

        if (options.Live is { } running)
        {
            say("Comparing with what code mods changed at start");
            findings.AddRange(CodeEdits.Compare(running, codeTouched, touches, baseGame, mods, declared, NameOf, result.Stats));
        }

        if (options.LogFile is { } log)
        {
            var refused = findings.Where(f => f.Category == Category.CantLoad && f.Kind.StartsWith("code", StringComparison.Ordinal)).Select(f => f.Mods[0]).ToHashSet();
            var ids = CodeIds(order, mods);
            findings.AddRange(LoadChecks.FromLog(log, mods, id => ids.GetValueOrDefault(id), refused));
        }

        result.Limits.AddRange(Limits(options, mods));

        // Load-order rules (only suggestions; see Ordering).
        var rules = new Ordering.RuleSet(mods);
        Ordering.Requirements(rules, mods, CodeNeeds(order, mods));
        Ordering.Creators(rules, mods, touches, NameOf);
        Ordering.NamedPatches(rules, mods);
        foreach (var mod in mods)
            if (descriptions.TryGetValue(mod.Name, out var text)) Ordering.Described(rules, mod, text, mods);
        Ordering.UserRules(rules, options.RulesFile, mods);
        return rules;
    }

    /// <summary>Each enabled code mod's code dependencies and "load after" mods (its meitou.json) that are enabled, as mod names.</summary>
    static Dictionary<string, List<string>> CodeNeeds(LoadOrderReader order, List<ScannedMod> mods)
    {
        var ids = CodeIds(order, mods);
        var needs = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var mod in mods.Where(m => m.IsCode))
        {
            if (!order.OnDisk.TryGetValue(mod.Name, out var info) || CodeModDependencies.ReadEntry(info, true).Manifest is not { } manifest) continue;
            needs[mod.Name] = [.. manifest.DependsOn.Select(d => d.Id).Concat(manifest.LoadAfter).Select(id => ids.GetValueOrDefault(id)).OfType<string>().Distinct()];
        }
        return needs;
    }

    /// <summary>The exceptions a damaged or truncated data file makes the reader throw.</summary>
    static bool Unreadable(Exception e) => e is IOException or InvalidDataException or FormatException or ArgumentException
        or System.Text.DecoderFallbackException or OverflowException or IndexOutOfRangeException or InvalidOperationException;

    #region Mods

    /// <summary>
    /// The enabled mods in load order, with what their files say.
    /// </summary>
    static List<ScannedMod> Describe(LoadOrderReader order)
    {
        var mods = new List<ScannedMod>();
        foreach (var name in order.Enabled)
        {
            var mod = new ScannedMod { Order = mods.Count + 1, Name = name };
            mods.Add(mod);
            if (!order.OnDisk.TryGetValue(name, out var info)) continue;

            var file = new FileInfo(info.Path);
            mod.Origin = info.Source == ModSource.Local ? ModOrigin.Local : ModOrigin.Workshop;
            mod.WorkshopId = LoadOrderReader.WorkshopId(info);
            mod.Path = info.Path;
            mod.Size = file.Exists ? file.Length : -1;
            mod.Modified = file.Exists ? file.LastWriteTimeUtc.Ticks : 0;
            mod.IsCode = info.HasCode;
            mod.IsPlugin = info.HasNativePlugin;
            mod.Title = Title(info);
            if (info.Header is { } header)
            {
                mod.Requires = [.. header.Dependencies.Select(ModList.DependencyName).Distinct()];
                mod.References = [.. header.References.Select(ModList.DependencyName).Distinct()];
            }
        }
        return mods;
    }

    /// <summary>The Workshop title from the folder's <c>_&lt;name&gt;.info</c> or <c>workshop_title.txt</c>; empty when neither says.</summary>
    static string Title(ModInfo info)
    {
        try
        {
            string infoFile = Path.Combine(info.Folder, "_" + info.Name + ".info");
            if (File.Exists(infoFile) && TitleTag().Match(File.ReadAllText(infoFile)) is { Success: true } m)
                return System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            string titleFile = Path.Combine(info.Folder, "workshop_title.txt");
            if (File.Exists(titleFile)) return File.ReadAllText(titleFile).Trim();
        }
        catch (IOException)
        {
        }
        return "";
    }

    [GeneratedRegex("<title>(.*?)</title>", RegexOptions.Singleline)]
    private static partial Regex TitleTag();

    /// <summary>The mod's description: its <c>.mod</c> header's, and the folder's <c>workshop_description.txt</c> when there is one.</summary>
    static string Description(LoadOrderReader order, ScannedMod mod, FcsFile file)
    {
        string text = file.Description;
        if (order.OnDisk.TryGetValue(mod.Name, out var info))
        {
            string extra = Path.Combine(info.Folder, "workshop_description.txt");
            try
            {
                if (File.Exists(extra)) text += "\n" + File.ReadAllText(extra);
            }
            catch (IOException)
            {
            }
        }
        return text;
    }

    /// <summary>
    /// Each mod's declared requirements and references (its <c>.mod</c> header) and code dependencies (its <c>meitou.json</c>), as mod names.
    /// </summary>
    static List<HashSet<string>> Declared(LoadOrderReader order, List<ScannedMod> mods)
    {
        var ids = CodeIds(order, mods);
        var declared = new List<HashSet<string>>();
        foreach (var mod in mods)
        {
            var set = new HashSet<string>(mod.Requires.Concat(mod.References), StringComparer.Ordinal);
            if (mod.IsCode && order.OnDisk.TryGetValue(mod.Name, out var info) && CodeModDependencies.ReadEntry(info, true).Manifest is { } manifest)
            {
                foreach (var dependency in manifest.DependsOn)
                    if (ids.TryGetValue(dependency.Id, out var name)) set.Add(name);
            }
            declared.Add(set);
        }
        return declared;
    }

    /// <summary>The enabled code mods' manifest ids, to their mod names.</summary>
    static Dictionary<string, string> CodeIds(LoadOrderReader order, List<ScannedMod> mods)
    {
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var mod in mods.Where(m => m.IsCode))
        {
            if (order.OnDisk.TryGetValue(mod.Name, out var info) && CodeModManifest.TryReadId(info.CodeManifestPath) is { } id) ids.TryAdd(id, mod.Name);
        }
        return ids;
    }

    #endregion

    #region Findings

    /// <summary>
    /// One finding for the files a mod names that cannot be found.
    /// </summary>
    /// <param name="ids">Each file's record (string id), when known: the stand-in rule (<see cref="Grouping.StandIns"/>) reads who made it.</param>
    public static Finding MissingFiles(ScannedMod mod, List<(string Record, string Field, string File, string Why)> missing, IReadOnlyDictionary<string, string>? ids = null)
    {
        var files = missing.DistinctBy(m => m.File).ToList();
        string[] heavy = ["mesh", "model", "physics", "collision", "skeleton", "phs", "xml", "interior", "layout"];
        bool gameplay = files.Any(f => heavy.Any(h => f.Field.Contains(h, StringComparison.OrdinalIgnoreCase) || f.File.EndsWith("." + h, StringComparison.OrdinalIgnoreCase)));
        var otherMods = files.Select(f => f.Why).Where(w => w.StartsWith("it is in the mod", StringComparison.Ordinal)).Distinct().ToList();
        var tally = files.GroupBy(f => Where(f.File, f.Why)).Select(g => new Tally(g.Key, g.Count()))
            .OrderByDescending(t => t.Count).ThenBy(t => t.What, StringComparer.OrdinalIgnoreCase).ToList();
        string most = string.Join("; ", tally.Take(3).Select(t => $"{t.Count} in {t.What}")) + (tally.Count > 3 ? $"; and {tally.Count - 3} more places" : "");
        return new Finding
        {
            Id = $"assets:{mod.Name}",
            Category = Category.CantLoad,
            Importance = gameplay ? Importance.Gameplay : Importance.Cosmetic,
            Kind = "missing-files",
            Title = $"{mod.Name}: {files.Count} missing file{(files.Count == 1 ? "" : "s")}",
            Text = $"{mod.Name} uses {files.Count} file{(files.Count == 1 ? "" : "s")} (models, textures, icons and the like) that the game cannot find, "
                + $"so those things show wrong, invisible or not at all{(gameplay ? ", and a missing model or collision file can make objects unusable" : "")}. "
                + (files.Count == 1 ? $"The file: {files[0].File} ({files[0].Record}, {files[0].Field}): {files[0].Why}." : $"Where they should be: {most}."),
            Advice = otherMods.Count > 0
                ? "Install and turn on the mod named above, which holds these files."
                : "Unsubscribe and subscribe again; if the files are still missing, the mod is incomplete: tell its author.",
            Mods = [mod.Name],
            Count = files.Count,
            Tally = tally,
            Items = [.. files.Select(f => new Item { Record = ids?.GetValueOrDefault(f.File), Name = f.Record, Field = f.Field, File = f.File, Note = f.Why })],
        };
    }

    /// <summary>
    /// A missing-files finding of a report from before files were listed (one "record | field | file | why" line each in its field) in today's form.
    /// </summary>
    public static Finding Upgrade(Finding f, ScannedMod mod)
    {
        if (f.Kind != "missing-files" || f.Items is not null || f.Field is not { } lines) return f;
        var missing = lines.Split('\n').Select(l => l.Split(" | ")).Where(p => p.Length == 4).Select(p => (p[0], p[1], p[2], p[3])).ToList();
        return missing.Count == 0 ? f : MissingFiles(mod, missing);
    }

    /// <summary>Where a missing file should be: the other mod it is in, else its folder.</summary>
    static string Where(string file, string why)
    {
        if (why.StartsWith("it is in the mod \"", StringComparison.Ordinal))
        {
            int end = why.IndexOf('"', 18);
            if (end > 18) return $"the mod \"{why[18..end]}\"{(why.Contains("turned off", StringComparison.Ordinal) ? " (turned off)" : " (not installed)")}";
        }
        string path = file.Trim().Replace('\\', '/');
        while (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];
        int slash = path.LastIndexOf('/');
        return slash > 0 ? path[..slash] + "/" : "the game folder";
    }

    /// <summary>
    /// A finding's place in the order findings are shown in (lower first), the same in the report, the game page's top conflicts and the command
    /// line: 0 real problems (can't load, the game's log), 1 a later mod putting values back to the original game's (undoing other mods'
    /// changes), 2 deleted and edited, 3 gameplay and critical conflicts between mod files, 4 notices, 5 balance conflicts, 6 cosmetic conflicts,
    /// 7 missing files that are known stand-ins, 8 changes by code mods (what they are made to do), 9 same values, 10 expected.
    /// </summary>
    public static int Rank(Finding f) => f switch
    {
        { StandIn: true } => 7,
        { Category: Category.CantLoad } or { Kind: "log-said" or "log-refused" } => 0,
        { Category: Category.CodeChanges } or { Kind: "code-override" or "code-changes", Category: not Category.Expected } => 8,
        { Kind: "puts-back", Category: Category.RealConflict } or { Category: Category.ReplacedWhole } => 1,
        { Category: Category.DeletedAndEdited } => 2,
        { Category: Category.RealConflict or Category.ListConflict, Importance: Importance.Critical or Importance.Gameplay } => 3,
        { Category: Category.Notice } => 4,
        { Category: Category.RealConflict or Category.ListConflict, Importance: Importance.Balance } => 5,
        { Category: Category.RealConflict or Category.ListConflict } => 6,
        { Category: Category.SameValue } => 9,
        _ => 10,
    };

    /// <summary>
    /// The order findings are shown in (<see cref="Rank"/>); within a rank, the more important first, then the bigger groups, then by title.
    /// </summary>
    public static IEnumerable<Finding> Sorted(IEnumerable<Finding> findings) =>
        findings.OrderBy(Rank).ThenBy(f => f.Importance).ThenByDescending(f => Math.Max(1, f.Grouped)).ThenBy(f => f.Title, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// What this scan cannot see, said plainly.
    /// </summary>
    /// <summary>The limit of a scan in the game with code mods enabled.</summary>
    public const string LimitCodeLive = "Code mods' changes are read from the running game: only on/off and number fields are compared (not texts, lists or "
        + "placed parts), a record a code mod deletes is not seen, and when two code mods change one record the scan cannot tell which changed a field.";

    /// <summary>The limits of every scan.</summary>
    public const string LimitPrograms = "What code mods and RE_Kenshi plugins do while the game runs (their programs) cannot be checked: only their files and settings are.",
        LimitFiles = "Missing files are checked for file name fields only; sounds (played by name from sound banks) and level data are not checked.",
        LimitExpected = "\"Expected\" is a guess: the later mod names the other as a requirement, is named as a patch for it, or is the mod that made the "
            + "record. A patch that does none of these is listed as a real conflict.",
        LimitImportance = "Importance (gameplay, balance, cosmetic) is guessed from the field's name and type, so a few findings may be rated too high or too low.";

    /// <summary>The limits of a scan in the game, as one text (the game page's hint).</summary>
    public const string LimitsInGame = LimitCodeLive + " " + LimitPrograms + " " + LimitFiles + " " + LimitExpected + " " + LimitImportance;

    static IEnumerable<string> Limits(ScanOptions options, List<ScannedMod> mods)
    {
        var code = mods.Where(m => m.IsCode && m.Loads).Select(m => m.Name).ToList();
        if (options.Live is null)
        {
            if (code.Count > 0)
                yield return $"Code mods' changes are not seen: {code.Count} code mod(s) ({Conflicts.Join(code.Take(6))}{(code.Count > 6 ? ", ..." : "")}) may change "
                    + "game data when the game starts, and those changes are in no .mod file. Run the scan from inside the game to compare them too.";
        }
        else if (code.Count > 0)
        {
            yield return LimitCodeLive;
        }

        yield return LimitPrograms;
        yield return LimitFiles;
        yield return LimitExpected;
        yield return LimitImportance;
        if (options.MeitouVersion is null) yield return "The MeitouClient version was not known, so code mods were not checked against it.";
    }

    #endregion
}
