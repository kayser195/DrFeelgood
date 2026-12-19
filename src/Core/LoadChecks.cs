using System.Text.RegularExpressions;
using Meitou.Content;

namespace DrFeelgood.Core;

/// <summary>
/// The "can't load" checks: problems one mod has whatever the others do. Every finding says why and what to do, in plain words.
/// </summary>
public static partial class LoadChecks
{
    /// <summary>Lowest and highest data file type the game loads (docs/formats/fcs-mod.md "Files that fail to load").</summary>
    const int OldestType = 8, NewestType = 17;

    #region mods.cfg

    /// <summary>
    /// Lines of <c>mods.cfg</c> the game skips though they look like mods, and names listed more than once.
    /// </summary>
    public static IEnumerable<Finding> Lines(LoadOrderReader order)
    {
        foreach (var line in order.Lines)
        {
            if (line.Name is not null || line.Text.Length == 0 || line.Text[0] is '#' or '/' or ';') continue;
            string trimmed = line.Text.Trim();
            if (!trimmed.EndsWith(".mod", StringComparison.OrdinalIgnoreCase)) continue;
            if (ModList.CoreModNames.Contains(trimmed[..^4])) continue;

            yield return CantLoad("ignored-line", $"cfg:{line.Line}", Importance.Critical, trimmed[..^4],
                $"mods.cfg line {line.Line} is ignored",
                $"Line {line.Line} of mods.cfg reads \"{line.Text}\". The game only reads a line that ends exactly in \".mod\" (lower case, no spaces "
                + "after it), so this mod is not loaded.",
                "Turn the mod off and on again in the launcher, which writes the line correctly.");
        }

        foreach (var group in order.Lines.Where(l => l.Name is not null).GroupBy(l => l.Name!, StringComparer.Ordinal).Where(g => g.Count() > 1))
        {
            var at = group.Select(l => l.Line).ToList();
            yield return CantLoad("duplicate-entry", $"dup:{group.Key}", Importance.Cosmetic, group.Key,
                $"{group.Key} is listed {at.Count} times",
                $"mods.cfg names {group.Key} on lines {Conflicts.Join(at.Select(n => n.ToString()))}. The game loads it once, at its first place (line {at[0]}); "
                + "the other lines are skipped.",
                "Nothing breaks, but if you meant it to load at the later place, move it there in the launcher.");
        }
    }

    #endregion

    #region Files

    /// <summary>
    /// Whether an enabled mod is on disk and its <c>.mod</c> file is one the game loads; fills <paramref name="mod"/>'s file facts.
    /// </summary>
    public static IEnumerable<Finding> File(LoadOrderReader order, ScannedMod mod)
    {
        if (!order.OnDisk.TryGetValue(mod.Name, out var info))
        {
            mod.Origin = ModOrigin.Missing;
            mod.Loads = false;
            string hint = Misplaced(order, mod.Name);
            yield return CantLoad("missing-mod", $"missing:{mod.Name}", Importance.Critical, mod.Name, $"{mod.Name} is not installed",
                $"mods.cfg turns on {mod.Name}, but there is no such mod in the Workshop folder or in Kenshi's mods folder, so it is skipped.{hint}",
                "Subscribe to it again (or put it back in Kenshi's mods folder), or turn it off in the launcher.");
            yield break;
        }

        var file = new FileInfo(info.Path);
        if (!file.Exists)
        {
            mod.Loads = false;
            yield return CantLoad("unreadable-name", $"name:{mod.Name}", Importance.Critical, mod.Name, $"{mod.Name}: the name cannot be read",
                $"The mod's file name has characters the game cannot read on this system, so it looks for \"{info.Path}\", which does not exist.",
                "Ask the author to rename the mod with plain letters, or rename the local copy yourself.");
            yield break;
        }

        int type = -1;
        string? error = null;
        try
        {
            using var stream = file.OpenRead();
            var head = new byte[4];
            if (stream.ReadAtLeast(head, 4, throwOnEndOfStream: false) == 4) type = BitConverter.ToInt32(head);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            error = e.Message;
        }

        if (error is not null)
        {
            mod.Loads = false;
            yield return CantLoad("unreadable-file", $"io:{mod.Name}", Importance.Critical, mod.Name, $"{mod.Name}: the file cannot be opened",
                $"{info.Path} could not be read ({error}). The game will fail to load it the same way.",
                "Check the file's permissions, or unsubscribe and subscribe again so Steam downloads it fresh.");
            yield break;
        }

        if (file.Length < 4 || type is < OldestType or > NewestType)
        {
            mod.Loads = false;
            yield return CantLoad("invalid-file", $"invalid:{mod.Name}", Importance.Critical, mod.Name, $"{mod.Name}: not a Kenshi data file",
                file.Length < 4
                    ? $"{mod.Name}.mod is {file.Length} bytes long: too short to be a mod file. The game says \"Failed to load mod: {mod.Name}\" and skips it."
                    : $"{mod.Name}.mod does not start like a Kenshi data file (type {type}, the game reads 8 to 17). The game says \"Failed to load mod: {mod.Name}\" and skips it.",
                "Unsubscribe and subscribe again so Steam downloads it fresh; if it stays broken, tell its author.");
        }
    }

    /// <summary>
    /// A hint for a mod not found: a local folder holding a file of that name under another folder name, or a Workshop file named alike.
    /// </summary>
    static string Misplaced(LoadOrderReader order, string name)
    {
        if (Directory.Exists(order.Install.ModsDirectory))
        {
            foreach (var folder in Directory.EnumerateDirectories(order.Install.ModsDirectory))
            {
                if (System.IO.File.Exists(Path.Combine(folder, name + ".mod")))
                    return $" A file {name}.mod is in the folder mods/{Path.GetFileName(folder)}, but the game only looks in mods/{name}/.";
            }
        }

        var similar = order.OnDisk.Keys.FirstOrDefault(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase));
        return similar is not null ? $" A mod named \"{similar}\" is installed: names must match exactly, capitals included." : "";
    }

    /// <summary>
    /// A mod whose <c>.mod</c> loads but holds nothing, without code or other files that could do something.
    /// </summary>
    public static Finding? Empty(ScannedMod mod, string folder)
    {
        if (mod.Records > 0 || mod.IsCode || mod.IsPlugin || !mod.Loads) return null;

        // Files that do nothing in the game: the mod's own file, Steam's and FCS's files, pictures and notes for people. Anything else (a
        // texture, a name list such as namesM.txt, a sound) may be what the mod is.
        string[] idle = [".mod", ".info", ".img", ".md", ".jpg", ".jpeg", ".png", ".gif", ".webp"];
        string[] notes = ["readme", "changelog", "change log", "license", "licence", "credits", "workshop_", "description", "preview"];
        bool more = Directory.EnumerateFileSystemEntries(folder).Any(p =>
        {
            if (Directory.Exists(p)) return true;
            string file = Path.GetFileName(p).ToLowerInvariant(), ext = Path.GetExtension(p).ToLowerInvariant();
            if (ext == ".txt") return !notes.Any(file.StartsWith);
            return !idle.Contains(ext);
        });
        if (more) return null;

        return CantLoad("empty-mod", $"empty:{mod.Name}", Importance.Gameplay, mod.Name, $"{mod.Name} is empty",
            $"{mod.Name}.mod ({mod.Size} bytes) holds no records, and its folder has no code, plugin or other game files, so it changes nothing. "
            + "This is usually a placeholder whose real content is missing (a code mod without its meitou.json and DLL, or a failed download).",
            "Unsubscribe and subscribe again; if it stays empty, check the mod's page for what it needs.");
    }

    /// <summary>
    /// A file the game would fail to read past some point.
    /// </summary>
    public static Finding Damaged(ScannedMod mod, string error) =>
        CantLoad("damaged-file", $"damaged:{mod.Name}", Importance.Critical, mod.Name, $"{mod.Name}: the file is damaged",
            $"{mod.Name}.mod could not be read to the end ({error}). The game loads it up to the damage and silently ignores the rest, so part "
            + "of the mod is missing. Its conflicts could not be checked.",
            "Unsubscribe and subscribe again so Steam downloads it fresh; if it stays broken, tell its author.");

    #endregion

    #region Requirements

    /// <summary>
    /// The <c>.mod</c> header's required mods that are not installed, not enabled, or load after the mod.
    /// </summary>
    public static IEnumerable<Finding> Requirements(LoadOrderReader order, IReadOnlyList<ScannedMod> mods, ScannedMod mod)
    {
        foreach (var need in mod.Requires.Distinct())
        {
            if (need == mod.Name || ModList.CoreModNames.Contains(need) || need == "gamedata") continue;

            var at = mods.FirstOrDefault(m => m.Name == need);
            if (at is null)
            {
                bool installed = order.OnDisk.ContainsKey(need);
                yield return CantLoad(installed ? "requirement-off" : "requirement-missing", $"needs:{mod.Name}:{need}", Importance.Critical, mod.Name,
                    $"{mod.Name} needs {need}",
                    installed
                        ? $"{mod.Name} says it requires {need}, which is installed but turned off. Without it, {mod.Name} refers to records that do not exist and may not work."
                        : $"{mod.Name} says it requires {need}, which is not installed. Without it, {mod.Name} refers to records that do not exist and may not work.",
                    installed ? $"Turn {need} on in the launcher, above {mod.Name}." : $"Subscribe to {need} (see {mod.Name}'s Workshop page) and turn it on above {mod.Name}.",
                    [mod.Name, need]);
            }
            else if (at.Order > mod.Order)
            {
                yield return CantLoad("requirement-later", $"order:{mod.Name}:{need}", Importance.Gameplay, mod.Name,
                    $"{mod.Name} loads before {need}, which it needs",
                    $"{mod.Name} requires {need}, but {need} is lower in the load order (#{at.Order}, after #{mod.Order}). A mod should load after the mods "
                    + $"it builds on, or {need} can undo its changes.",
                    $"Move {need} above {mod.Name} in the launcher.", [mod.Name, need]);
            }
        }
    }

    #endregion

    #region Code and plugins

    /// <summary>
    /// The MeitouClient code mods the game would refuse (wrong API or game version, a missing DLL, a bad manifest, a missing or later code
    /// dependency), with MeitouClient's own rules (<see cref="CodeModChecks"/>); built-in mods; RE_Kenshi plugin mods.
    /// </summary>
    public static IEnumerable<Finding> Code(LoadOrderReader order, IReadOnlyList<ScannedMod> mods, CodeModVersion? meitou)
    {
        var enabled = mods.Where(m => m.Loads && order.OnDisk.ContainsKey(m.Name)).Select(m => order.OnDisk[m.Name]).ToList();
        var list = enabled.Select(m => CodeModDependencies.ReadEntry(m, true))
            .Concat(order.OnDisk.Values.Where(m => m.HasCode && !mods.Any(x => x.Name == m.Name)).Select(m => CodeModDependencies.ReadEntry(m, false)))
            .ToList();

        var refused = CodeModChecks.Check(list, meitou);
        foreach (var info in enabled)
        {
            var mod = mods.First(m => m.Name == info.Name);
            var entry = list.First(e => e.Name == info.Name);

            if (CoveredMods.BuiltInOf(info) is { } built)
            {
                yield return CantLoad("built-in", $"builtin:{mod.Name}", Importance.Gameplay, mod.Name, $"{mod.Name} is built into MeitouClient",
                    $"MeitouClient already has what {mod.Name} does ({built.Setting}), so the game does not run this mod.",
                    $"Use {built.Setting} instead, and turn {mod.Name} off.");
                continue;
            }

            if (refused.TryGetValue(info.Name, out var why))
            {
                bool version = why.Any(w => w.StartsWith("built for Meitou", StringComparison.Ordinal));
                yield return CantLoad(version ? "code-version" : "code-refused", $"code:{mod.Name}", Importance.Critical, mod.Name,
                    version ? $"{mod.Name} was made for another MeitouClient version" : $"MeitouClient refuses {mod.Name}",
                    $"MeitouClient will not run {mod.Name}'s code: {string.Join("; ", why)}.",
                    version
                        ? $"Look for an update of {mod.Name} for MeitouClient {meitou?.ToString() ?? "(this version)"}, or turn it off until there is one."
                        : $"Fix what is named above (usually: install or turn on the mod it needs, or change the order), or turn {mod.Name} off.");
            }

            if (entry.Manifest is { } manifest)
            {
                var missing = manifest.Assemblies.Where(a => !System.IO.File.Exists(Path.Combine(info.Folder, a))).ToList();
                if (missing.Count > 0)
                {
                    yield return CantLoad("code-dll-missing", $"dll:{mod.Name}", Importance.Critical, mod.Name, $"{mod.Name}: program file missing",
                        $"{mod.Name}'s meitou.json lists {Conflicts.Join(missing)}, which {(missing.Count == 1 ? "is" : "are")} not in its folder, so MeitouClient refuses it at start.",
                        "Unsubscribe and subscribe again so Steam downloads it whole; if it stays missing, tell the author.");
                }
            }

            if (info.HasNativePlugin && !info.HasCode)
            {
                var port = CoveredMods.PortOf(info);
                yield return info.DeclaresMeitouCompatible
                    ? Make(Category.Notice, "plugin-compatible", $"plugin:{mod.Name}", Importance.Cosmetic, mod.Name, $"{mod.Name}: RE_Kenshi part skipped",
                        $"{mod.Name} carries an RE_Kenshi plugin, which MeitouClient does not run. Its author says the mod works in MeitouClient anyway.", "")
                    : CantLoad("plugin", $"plugin:{mod.Name}", Importance.Critical, mod.Name, $"{mod.Name} needs RE_Kenshi",
                        $"{mod.Name} works through an RE_Kenshi plugin (a DLL listed in its RE_Kenshi.json). MeitouClient does not run RE_Kenshi plugins, so "
                        + "that part of the mod does nothing; only its data changes (if any) load.",
                        port is not null
                            ? $"Use the MeitouClient port \"{port.Port}\" by {port.Maintainer} (Steam Workshop {port.PortWorkshopId}) instead, and turn {mod.Name} off."
                            : $"Turn {mod.Name} off unless its data changes alone are what you want, or look for a MeitouClient version of it.");
            }
        }
    }

    #endregion

    #region Copies

    /// <summary>
    /// A mod name found in more than one folder (the game takes one; the others are ignored), and one mod enabled twice under two names.
    /// </summary>
    public static IEnumerable<Finding> Copies(LoadOrderReader order, IReadOnlyList<ScannedMod> mods)
    {
        foreach (var mod in mods)
        {
            if (!order.Copies.TryGetValue(mod.Name, out var copies) || copies.Count < 2 || !order.OnDisk.TryGetValue(mod.Name, out var used)) continue;

            var ignored = copies.Where(c => c.Path != used.Path).Select(c => Where(order, c)).ToList();
            yield return CantLoad("two-copies", $"copies:{mod.Name}", Importance.Gameplay, mod.Name, $"{mod.Name} is installed {copies.Count} times",
                $"{mod.Name} is in {copies.Count} folders. The game uses the one in {Where(order, new ModCopy(mod.Name, used.Path, used.Source == ModSource.Local ? ModOrigin.Local : ModOrigin.Workshop))} "
                + $"and ignores {Conflicts.Join(ignored)}. If you update or edit the other copy, nothing changes in the game.",
                "Delete or unsubscribe the copy you do not want, so it is clear which one runs.");
        }

        var bySize = mods.Where(m => m.Size > 0 && m.Records > 0).GroupBy(m => m.Size).Where(g => g.Count() > 1);
        foreach (var group in bySize)
        {
            foreach (var same in group.GroupBy(m => Hash(m.Path)).Where(g => g.Count() > 1))
            {
                var names = same.Select(m => m.Name).ToList();
                yield return CantLoad("same-file-twice", $"twice:{string.Join("|", names)}", Importance.Gameplay, names[0],
                    $"The same mod is on twice: {Conflicts.Join(names)}",
                    $"{Conflicts.Join(names)} have byte-for-byte the same .mod file, so the same mod loads {names.Count} times (a copy under another name).",
                    "Keep one of them on and turn the others off.", names);
            }
        }
    }

    static string Where(LoadOrderReader order, ModCopy copy) =>
        copy.Origin == ModOrigin.Local ? $"Kenshi's mods/{copy.Name}/" : $"Workshop item {Path.GetFileName(Path.GetDirectoryName(copy.Path))}";

    static string Hash(string path)
    {
        using var stream = System.IO.File.OpenRead(path);
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(stream));
    }

    #endregion

    #region Hints

    /// <summary>
    /// A Workshop item a mod's description says it needs ("requires", "needs", "you need" near a Workshop link) that is not enabled. A hint,
    /// not a certainty: <see cref="Category.Notice"/>.
    /// </summary>
    public static IEnumerable<Finding> DescribedNeeds(LoadOrderReader order, IReadOnlyList<ScannedMod> mods, ScannedMod mod, string description)
    {
        var enabledItems = mods.Where(m => m.WorkshopId is not null).ToDictionary(m => m.WorkshopId!, m => m.Name);
        var installedItems = order.OnDisk.Values.Where(m => m.Source == ModSource.Workshop)
            .GroupBy(m => Path.GetFileName(m.Folder)).ToDictionary(g => g.Key, g => g.First().Name);
        var seen = new HashSet<string>();

        foreach (Match link in WorkshopLink().Matches(description))
        {
            string id = link.Groups[1].Value;
            if (id == mod.WorkshopId || enabledItems.ContainsKey(id) || !seen.Add(id)) continue;

            int from = Math.Max(0, link.Index - 160), to = Math.Min(description.Length, link.Index + link.Length + 160);
            string around = description[from..to];
            if (!NeedWords().IsMatch(around)) continue;
            if (NotNeeded().IsMatch(around)) continue;

            bool installed = installedItems.TryGetValue(id, out var installedName);
            string label = LinkLabel(description, link) ?? (installed ? installedName! : $"Workshop item {id}");
            yield return Make(Category.Notice, "described-need", $"described:{mod.Name}:{id}", Importance.Gameplay, mod.Name,
                $"{mod.Name} probably needs {label}",
                $"{mod.Name}'s description says it needs {label} (Steam Workshop {id}), which is {(installed ? "installed but turned off" : "not installed")}. "
                + "Its file does not list it as a requirement, so this is read from the text and may be wrong.",
                installed ? $"Turn {installedName} on in the launcher." : $"Read {mod.Name}'s Workshop page; if it needs that item, subscribe to it and turn it on.");
        }
    }

    /// <summary>The text of a BBCode link <c>[url=...id=N]text[/url]</c>, if the link is one.</summary>
    static string? LinkLabel(string description, Match link)
    {
        int close = description.IndexOf(']', link.Index);
        int end = close < 0 ? -1 : description.IndexOf("[/url]", close, StringComparison.OrdinalIgnoreCase);
        if (end < 0 || end - close > 120 || description.LastIndexOf("[url=", link.Index, StringComparison.OrdinalIgnoreCase) < link.Index - 80) return null;
        string text = description[(close + 1)..end].Trim();
        return text.Length > 0 && !text.Contains("http", StringComparison.OrdinalIgnoreCase) ? "\"" + text + "\"" : null;
    }

    [GeneratedRegex(@"steamcommunity\.com/(?:sharedfiles|workshop)/filedetails/\?(?:[^ \]""]*&)?id=(\d{6,12})", RegexOptions.IgnoreCase)]
    private static partial Regex WorkshopLink();

    [GeneratedRegex(@"\b(requires?|required|needs?|needed|you need|depends on|dependency|must have|must be (?:installed|enabled))\b", RegexOptions.IgnoreCase)]
    private static partial Regex NeedWords();

    [GeneratedRegex(@"\b(not (?:required|needed)|no longer (?:required|needed)|does not need|doesn't need|optional|instead of|replaces?|incompatible)\b", RegexOptions.IgnoreCase)]
    private static partial Regex NotNeeded();

    /// <summary>
    /// What the game itself logged about mods in its last session: refused code mods, and mods saying something they need is missing.
    /// </summary>
    public static IEnumerable<Finding> FromLog(string logPath, IReadOnlyList<ScannedMod> mods, Func<string, string?> modOfCodeId, HashSet<string> alreadyRefused)
    {
        if (!System.IO.File.Exists(logPath)) yield break;

        List<string> lines;
        try
        {
            using var stream = new FileStream(logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            lines = [];
            while (reader.ReadLine() is { } line) if (line.StartsWith("mod ", StringComparison.Ordinal)) lines.Add(line);
        }
        catch (IOException)
        {
            yield break;
        }

        var said = new HashSet<string>();
        foreach (var line in lines)
        {
            var m = LogLine().Match(line);
            if (!m.Success) continue;
            string who = m.Groups[1].Value, what = m.Groups[2].Value.Trim();
            string mod = modOfCodeId(who) ?? mods.FirstOrDefault(x => x.Name == who)?.Name ?? who;
            if (!mods.Any(x => x.Name == mod)) continue;

            bool refused = what.StartsWith("not loaded", StringComparison.Ordinal) || what.StartsWith("refused", StringComparison.Ordinal);
            bool missing = MissingWords().IsMatch(what);
            if (!refused && !missing) continue;
            if (refused && alreadyRefused.Contains(mod)) continue;
            if (!said.Add(mod + "|" + what)) continue;

            yield return Make(refused ? Category.CantLoad : Category.Notice, refused ? "log-refused" : "log-said", $"log:{mod}:{said.Count}",
                refused ? Importance.Critical : Importance.Gameplay, mod, refused ? $"The game did not load {mod}" : $"{mod} reported a problem",
                $"In its last session the game logged for {mod}: \"{Words.Short(what, 300)}\"",
                refused ? $"Look for an update of {mod}, or turn it off." : "Follow what the message says; it comes from the mod itself.");
        }
    }

    [GeneratedRegex(@"^mod\s+([^:]+):\s*(.*)$")]
    private static partial Regex LogLine();

    [GeneratedRegex(@"\b(is not enabled|not found|is missing|not installed|cannot find|could not find)\b", RegexOptions.IgnoreCase)]
    private static partial Regex MissingWords();

    #endregion

    #region Making findings

    static Finding CantLoad(string kind, string id, Importance importance, string mod, string title, string text, string advice, List<string>? involved = null) =>
        Make(Category.CantLoad, kind, id, importance, mod, title, text, advice, involved);

    static Finding Make(Category category, string kind, string id, Importance importance, string mod, string title, string text, string advice,
        List<string>? involved = null) =>
        new()
        {
            Id = id, Category = category, Importance = importance, Kind = kind, Title = title, Text = text, Advice = advice,
            Mods = involved ?? [mod],
        };

    #endregion
}
