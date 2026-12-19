namespace DrFeelgood.Core;

/// <summary>
/// Turns repeated findings into one finding each, after the scan (it reads only the findings and the mod list, so it also works on an older
/// report, and running it again on its own output changes nothing):
/// <list type="bullet">
/// <item>"Probably needs" hints read from descriptions that name a generic phrase ("compatibility patch") rather than a mod are dropped, unless
/// the game's log confirms them (<see cref="KeepNeed"/>).</item>
/// <item>Code-mod overrides are what those code mods do: all of them are <see cref="Category.CodeChanges"/>, one finding per code mod and field
/// (whatever the other mods), and the lone ones left over one per code mod. A single override of a record the other mod only carries as an old
/// copy (made by another mod) is expected, as before.</item>
/// <item>List conflicts become one finding per set of mods, record type and list; field conflicts one per set of mods, the fields listed.</item>
/// <item>A missing-files finding whose files are mostly stand-ins for mods that are not there (<see cref="StandIns"/>) is marked
/// "no action needed" and rated cosmetic.</item>
/// <item>Same-value findings become one per set of mods, expected ones one per set of mods, winner and kind.</item>
/// </list>
/// A group keeps its members as <see cref="Finding.Items"/> (each with its own values, original value and importance) and counts as them
/// (<see cref="Finding.Grouped"/>). Two or more findings make a group; a lone one stays as it is.
/// </summary>
public static class Grouping
{
    /// <summary>The fewest records a code mod must change over one other mod's field for its old copies to stay in the group (more than 3).</summary>
    public const int CodeGroupMin = 4;

    /// <summary>The share of a mod's missing files that must be stand-ins for the finding to be "known stand-ins" (90%).</summary>
    public const double StandInShare = 0.9;

    /// <summary>The findings with the repeated ones grouped (the order is left to the caller).</summary>
    public static List<Finding> Apply(List<Finding> findings, IReadOnlyList<ScannedMod> mods)
    {
        var byName = new Dictionary<string, ScannedMod>(StringComparer.Ordinal);
        foreach (var m in mods) byName.TryAdd(m.Name, m);

        var output = new List<Finding>();
        var code = new List<Finding>();
        foreach (var f in Explode(Notices(findings)))
        {
            if (f.Grouped == 0 && f.Kind == "code-override" && f.Winner is not null && f.Overridden.Count == 1 && f.Category != Category.Expected) code.Add(f);
            else output.Add(f);
        }
        output.AddRange(Code(code, byName));
        output = Lists(output);
        output = Fields(output);

        var enabled = new HashSet<string>(mods.Select(m => m.Name), StringComparer.Ordinal);
        foreach (var f in output) MarkStandIns(f, enabled);

        return Others(Others(output, Category.SameValue, f => string.Join("\u0001", f.Mods), Same),
            Category.Expected, f => $"{string.Join("\u0001", f.Mods)}\u0002{f.Winner}\u0002{f.Kind}", Expected);
    }

    #region Patches

    /// <summary>Rule sources that make a mod a patch for another (a requirement alone does not, but counts for the other mods of a pair).</summary>
    static readonly string[] PatchSources = ["patch-name", "patch-description"];

    /// <summary>
    /// Marks each field or list conflict whose mods all have an installed patch (<see cref="Finding.Patch"/>): a mod with a load-order rule after
    /// every one of them (a requirement or a patch rule), at least one of which is a patch rule ("X is by its name a patch for Y"), and that is not
    /// itself one of the card's mods. Reads the load-order rules; changes nothing else.
    /// </summary>
    public static void MarkPatches(ScanResult result)
    {
        if (result.LoadOrder is not { } lo) return;
        var after = lo.Rules.Where(r => r.Source.Contains("requirement", StringComparison.Ordinal) || PatchSources.Any(r.Source.Contains))
            .GroupBy(r => r.After).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        var enabled = result.Mods.Select(m => m.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var f in result.Findings)
        {
            f.Patch = null;
            if (f.Category is not (Category.RealConflict or Category.ListConflict) || f.Kind is not ("field" or "list-entry") || f.Mods.Count < 2) continue;
            var patches = after.Where(p => enabled.Contains(p.Key) && !f.Mods.Contains(p.Key)
                    && f.Mods.All(m => p.Value.Any(r => r.Before == m))
                    && p.Value.Any(r => f.Mods.Contains(r.Before) && PatchSources.Any(r.Source.Contains)))
                .Select(p => p.Key).OrderBy(n => n, StringComparer.Ordinal).ToList();
            if (patches.Count > 0) f.Patch = Conflicts.Join(patches);
        }
    }

    #endregion

    #region Notices

    /// <summary>Words that alone make a generic phrase, not a mod's name ("compatibility patch", "this mod", "here").</summary>
    static readonly HashSet<string> GenericWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "a", "an", "the", "this", "that", "these", "it", "its", "my", "other", "and", "or", "of", "for", "with", "to", "from", "on", "in", "by",
        "compatibility", "compatible", "compat", "patch", "patches", "fix", "fixes", "here", "link", "links", "mod", "mods", "required",
        "requirement", "requirements", "require", "requires", "need", "needed", "needs", "click", "download", "page", "workshop", "item", "items",
        "part", "original", "main", "base", "version", "versions", "update", "updated", "previous", "below", "above", "file", "files", "steam",
        "addon", "add", "dependency", "dependencies", "see", "read", "first",
    };

    /// <summary>Whether a name read from a description is only a generic phrase (every word is a <see cref="GenericWords">generic word</see>).</summary>
    public static bool Generic(string name)
    {
        var words = System.Text.RegularExpressions.Regex.Split(name, @"[^\p{L}\p{N}]+").Where(w => w.Length > 0).ToList();
        return words.All(GenericWords.Contains);
    }

    /// <summary>The thing a "probably needs" hint names, as its title says it ("\"compatibility patch\"", "Workshop item 123"); null when unknown.</summary>
    public static string? NeedLabel(Finding f)
    {
        int at = f.Title.IndexOf(" probably needs ", StringComparison.Ordinal);
        return at < 0 ? null : f.Title[(at + 16)..];
    }

    /// <summary>
    /// Whether a "probably needs" hint is kept: always when it names a Workshop item by number, a mod that is installed but turned off, or a real
    /// title; when it names only a generic phrase, only if the game's log (<paramref name="logSaid"/>) says something for the same mod that names
    /// the phrase or the Workshop item.
    /// </summary>
    public static bool KeepNeed(Finding f, IEnumerable<Finding> logSaid)
    {
        if (f.Kind != "described-need" || NeedLabel(f) is not { } label) return true;
        if (label.StartsWith("Workshop item ", StringComparison.Ordinal) || f.Text.Contains("installed but turned off", StringComparison.Ordinal)) return true;
        string name = label.Trim('"');
        if (!Generic(name)) return true;
        string id = f.Id[(f.Id.LastIndexOf(':') + 1)..];
        string mod = f.Mods.FirstOrDefault() ?? "";
        return logSaid.Any(l => l.Mods.Contains(mod)
            && (l.Text.Contains(name, StringComparison.OrdinalIgnoreCase) || id.Length >= 6 && l.Text.Contains(id, StringComparison.Ordinal)));
    }

    /// <summary>The findings without the "probably needs" hints <see cref="KeepNeed"/> drops.</summary>
    static List<Finding> Notices(List<Finding> findings)
    {
        var said = findings.Where(f => f.Kind == "log-said").ToList();
        return [.. findings.Where(f => KeepNeed(f, said))];
    }

    #endregion

    #region Stand-ins

    /// <summary>
    /// Whether a missing-files finding is mostly stand-ins: at least <see cref="StandInShare"/> of its files belong to mods that are not there.
    /// A file counts when the scan found it in a mod that is not installed, or when the record naming it was made by another mod that is not
    /// enabled (<paramref name="enabled"/>; such a record is itself a stand-in kept for that mod).
    /// </summary>
    public static bool StandIns(Finding f, IReadOnlySet<string>? enabled = null)
    {
        if (f.Kind != "missing-files" || f.Items is not { Count: > 0 } items) return false;
        string mod = f.Mods.FirstOrDefault() ?? "";
        var makers = new Dictionary<string, bool>(StringComparer.Ordinal);
        bool Absent(string maker)
        {
            if (!makers.TryGetValue(maker, out bool absent))
                makers[maker] = absent = !SameMod(maker, mod) && enabled is not null && !enabled.Any(e => SameMod(e, maker));
            return absent;
        }
        int stand = items.Count(i => i.Note is { } note && note.StartsWith("it is in the mod \"", StringComparison.Ordinal) && note.Contains("not installed", StringComparison.Ordinal)
            || i.Record is { } id && Conflicts.Owner(id) is { } maker && Absent(maker));
        return stand >= StandInShare * items.Count;
    }

    /// <summary>Marks a stand-ins finding (<see cref="StandIns"/>): no action needed, rated cosmetic, listed after the real problems.</summary>
    static void MarkStandIns(Finding f, IReadOnlySet<string> enabled)
    {
        if (f.StandIn == true || f.Category != Category.CantLoad || !StandIns(f, enabled)) return;
        f.StandIn = true;
        f.Importance = Importance.Cosmetic;
        f.Title += " (known stand-ins, no action needed)";
        string mod = f.Mods.FirstOrDefault() ?? "this mod";
        f.Advice = $"Nothing to do. Almost all of these files belong to mods you do not have: {mod} carries stand-ins for those mods, which do "
            + "nothing until the mods themselves are installed. Install one of them only if you want it.";
    }

    #endregion

    #region Lists and fields

    /// <summary>A list entry's list and entry ("list \"weapons\", entry Combat Cleaver" → weapons, "entry Combat Cleaver"); null when not one.</summary>
    public static (string List, string Entry)? ListOf(string? field)
    {
        if (field is null || !field.StartsWith("list \"", StringComparison.Ordinal)) return null;
        int end = field.IndexOf("\", entry ", 6, StringComparison.Ordinal);
        return end < 0 ? null : (field[6..end], field[(end + 3)..]);
    }

    /// <summary>The list conflicts grouped: one per set of mods, record type and list.</summary>
    static List<Finding> Lists(List<Finding> findings) =>
        Regroup(findings, f => f.Category == Category.ListConflict && f.Kind == "list-entry" && f.Grouped == 0,
            f => $"{string.Join("\u0001", f.Mods)}\u0002{f.RecordType}\u0002{ListOf(f.Field)?.List ?? f.Field}", ListGroup);

    /// <summary>The field conflicts grouped: one per set of mods, with the fields listed.</summary>
    static List<Finding> Fields(List<Finding> findings) =>
        Regroup(findings, f => f.Category == Category.RealConflict && f.Kind == "field" && f.Grouped == 0, f => string.Join("\u0001", f.Mods), FieldGroup);

    /// <summary>The findings that pass <paramref name="which"/> grouped by <paramref name="key"/> (two or more make a group), the rest as they are.</summary>
    static List<Finding> Regroup(List<Finding> findings, Func<Finding, bool> which, Func<Finding, string> key, Func<List<Finding>, Finding> make)
    {
        var output = new List<Finding>();
        foreach (var group in findings.Where(which).GroupBy(key))
        {
            var list = group.ToList();
            output.Add(list.Count >= 2 ? make(list) : list[0]);
        }
        output.AddRange(findings.Where(f => !which(f)));
        return output;
    }

    /// <summary>The mods' names joined with "vs", for a group's title.</summary>
    static string Versus(IEnumerable<string> mods) => string.Join(" vs ", mods);

    /// <summary>Who wins the members of a group: the one mod when it is the same for all, else null (and the advice says it is the last each time).</summary>
    static string? OneWinner(List<Finding> list) => list.Select(f => f.Winner).Distinct().ToList() is [{ } one] ? one : null;

    /// <summary>One set of mods' conflicts on the entries of one list of one record type.</summary>
    static Finding ListGroup(List<Finding> list)
    {
        var first = list[0];
        string listName = ListOf(first.Field)?.List ?? first.Field ?? "";
        string type = first.RecordType ?? "";
        int n = list.Count, records = list.Select(f => f.Record).Distinct().Count();
        string? winner = OneWinner(list);
        var losers = winner is null ? [] : list.SelectMany(f => f.Overridden).Distinct().ToList();
        string them = Conflicts.Join(first.Mods);
        string typed = type.Length > 0 ? $"{type} " : "";
        return new Finding
        {
            Id = $"list-group:{string.Join("+", first.Mods)}:{type}:{listName}",
            Category = Category.ListConflict,
            Importance = list.Min(f => f.Importance),
            Kind = "list-entry",
            Title = $"{Versus(first.Mods)}: {n:N0} entries in the {typed}\"{listName}\" lists, " + (winner is null ? "the last one wins each" : $"{winner} wins"),
            Text = $"{them} change the same {n:N0} entries of the \"{listName}\" lists of {records:N0} {typed}record{(records == 1 ? "" : "s")}. "
                + (winner is null
                    ? "The mod that loads last among those that change an entry has its version used; the list says who for each entry."
                    : $"{winner} loads later, so its version is used for all of them."),
            Advice = list.Select(f => f.Advice).Distinct().Count() == 1 ? first.Advice
                : "If you want another mod's version of these entries, load it after the others (lower in the mod list). If all should apply, a patch that combines them is needed.",
            Mods = first.Mods,
            RecordType = first.RecordType,
            Field = $"list \"{listName}\"",
            Winner = winner,
            Overridden = losers,
            Count = n,
            Grouped = n,
            Items = [.. list.Select(f => new Item
            {
                Record = f.Record, Name = f.RecordName, Field = ListOf(f.Field)?.Entry ?? f.Field, Values = f.Values, BaseValue = f.BaseValue,
                Importance = f.Importance, Note = winner is null && f.Winner is { } w ? $"{w} wins" : null,
            })],
        };
    }

    /// <summary>One set of mods' different values for fields of the same records, the fields listed.</summary>
    static Finding FieldGroup(List<Finding> list)
    {
        var first = list[0];
        int n = list.Count, records = list.Select(f => f.Record).Distinct().Count();
        var fields = list.Select(f => f.Field ?? "").GroupBy(x => x).OrderByDescending(g => g.Count()).Select(g => g.Key).ToList();
        var types = list.Select(f => f.RecordType ?? "").Distinct().ToList();
        string? winner = OneWinner(list);
        var losers = winner is null ? [] : list.SelectMany(f => f.Overridden).Distinct().ToList();
        string them = Conflicts.Join(first.Mods);
        string typed = types is [{ Length: > 0 } t] ? $"{t} " : "";
        string fieldList = fields.Count <= 6 ? Conflicts.Join(fields) : string.Join(", ", fields.Take(5)) + $" and {fields.Count - 5} more";
        string what = fields.Count == 1 ? $"{fields[0]} on {n:N0} {typed}records" : $"{fields.Count} fields on {records:N0} {typed}records";
        return new Finding
        {
            Id = $"field-group:{string.Join("+", first.Mods)}",
            Category = Category.RealConflict,
            Importance = list.Min(f => f.Importance),
            Kind = "field",
            Title = $"{Versus(first.Mods)}: {what}, " + (winner is null ? "the last one wins each" : $"{winner} wins"),
            Text = $"{them} set different values on {records:N0} {typed}record{(records == 1 ? "" : "s")}"
                + (types.Count > 1 ? $" ({Conflicts.Join(types.Where(x => x.Length > 0))})" : "")
                + $": {n:N0} value{(n == 1 ? "" : "s")} in all, for {fieldList}. "
                + (winner is null
                    ? "The mod that loads last among those that set a value has it used; the list says who for each."
                    : $"{winner} loads later, so its values are used for all of them."),
            Advice = list.Select(f => f.Advice).Distinct().Count() == 1 ? first.Advice
                : "If you want another mod's values, load it after the others (lower in the mod list). If all should apply, a patch that combines them is needed.",
            Mods = first.Mods,
            RecordType = types.Count == 1 && types[0].Length > 0 ? types[0] : null,
            Field = fields.Count == 1 ? fields[0] : null,
            Winner = winner,
            Overridden = losers,
            Count = n,
            Grouped = n,
            Items = [.. list.Select(f => new Item
            {
                Record = f.Record, Name = f.RecordName, Type = types.Count == 1 ? null : f.RecordType, Field = f.Field, Values = f.Values,
                BaseValue = f.BaseValue, Importance = f.Importance, Note = winner is null && f.Winner is { } w ? $"{w} wins" : null,
            })],
        };
    }

    #endregion

    #region Code mods

    /// <summary>Code-mod groups of an earlier pass (or an older report) as their single overrides again, so they are grouped by today's rules.</summary>
    static IEnumerable<Finding> Explode(List<Finding> findings)
    {
        foreach (var f in findings)
        {
            if (f.Kind != "code-changes" || f.Items is not { Count: > 0 } items || f.Winner is not { } code)
            {
                yield return f;
                continue;
            }
            foreach (var item in items)
            {
                string field = item.Field ?? f.Field ?? "";
                var values = item.Values ?? [];
                string other = values.FirstOrDefault(v => v.Mod != code)?.Mod ?? f.Overridden.FirstOrDefault() ?? "";
                string name = Words.Record(item.Name ?? "", item.Record ?? "");
                string was = values.FirstOrDefault(v => v.Mod == other)?.Value ?? "?", now = values.LastOrDefault(v => v.Mod == code)?.Value ?? "?";
                yield return new Finding
                {
                    Id = $"code:{item.Record}:{field}",
                    Category = Category.RealConflict,
                    Importance = item.Importance ?? f.Importance,
                    Kind = "code-override",
                    Title = $"{name}: {field} (changed by code)",
                    Text = $"{other} sets {name}'s {field} to {was}, but the code mod {code} changes it to {now} when the game starts. Code mods' changes "
                        + "come after every mod file, so the code mod's value is used.",
                    Advice = CodeAdvice(code, other),
                    Mods = [other, code],
                    Record = item.Record,
                    RecordName = item.Name,
                    RecordType = item.Type ?? f.RecordType,
                    Field = field,
                    BaseValue = item.BaseValue,
                    Values = values,
                    Winner = code,
                    Overridden = [other],
                };
            }
        }
    }

    /// <summary>
    /// The code-mod overrides as findings: an old copy among 1 to 3 records of one code mod, other mod and field is expected; the rest are
    /// "changes by code mods", one group per code mod and field, and the lone ones left one group per code mod.
    /// </summary>
    static IEnumerable<Finding> Code(List<Finding> code, IReadOnlyDictionary<string, ScannedMod> mods)
    {
        var kept = new List<(Finding F, string? Copy)>();
        foreach (var set in code.GroupBy(f => (Code: f.Winner!, Other: f.Overridden[0], Field: f.Field ?? "")))
        {
            var list = set.ToList();
            bool big = list.Count >= CodeGroupMin;
            foreach (var f in list)
            {
                string? copy = OldCopy(f, mods);
                if (!big && copy is not null) yield return CodeSingle(f, copy);
                else kept.Add((f, copy));
            }
        }

        var left = new List<(Finding F, string? Copy)>();
        foreach (var bucket in kept.GroupBy(x => (Code: x.F.Winner!, Field: x.F.Field ?? "")))
        {
            var list = bucket.ToList();
            if (list.Count >= 2) yield return CodeGroup(list, mods);
            else left.AddRange(list);
        }
        foreach (var bucket in left.GroupBy(x => x.F.Winner!))
        {
            var list = bucket.ToList();
            if (list.Count >= 2) yield return CodeGroup(list, mods);
            else yield return CodeSingle(list[0].F, null);
        }
    }

    /// <summary>
    /// Why the mod a code mod overrode only carries an old copy of the record: the record's id names another mod as its maker, and that mod is
    /// not enabled, or loads after the copy (the scanner's rule for copies); null when the record is the mod's own (also under an older file name
    /// of the same mod, "Forgotten Buildings 10" for "Forgotten Buildings"), a core record, or the mod names the maker as its requirement.
    /// </summary>
    public static string? OldCopy(Finding f, IReadOnlyDictionary<string, ScannedMod> mods)
    {
        if (f.Record is not { } id || Conflicts.Owner(id) is not { } maker || f.Overridden.Count != 1) return null;
        string holder = f.Overridden[0];
        if (SameMod(maker, holder) || !mods.TryGetValue(holder, out var held)) return null;
        if (held.Requires.Contains(maker) || held.References.Contains(maker)) return null;
        if (!mods.TryGetValue(maker, out var made))
            return $"{holder} carries a copy of this record, which the mod \"{maker}\" made; that mod is not enabled, so this is an old copy kept for compatibility";
        if (made.Order > held.Order || maker == f.Winner) return $"{holder} carries a copy of this record, which {maker} made and which loads after it";
        return null;
    }

    /// <summary>Whether two mod names are one mod (one name starts with the other, letters and digits only: an older file name of the mod).</summary>
    public static bool SameMod(string a, string b)
    {
        static string Plain(string n) => new([.. n.ToLowerInvariant().Where(char.IsLetterOrDigit)]);
        string x = Plain(a), y = Plain(b);
        return x == y || x.Length >= 4 && y.Length >= 4 && (x.StartsWith(y, StringComparison.Ordinal) || y.StartsWith(x, StringComparison.Ordinal));
    }

    /// <summary>What a code mod's override means for the player (code mods' changes come after every mod file).</summary>
    public static string CodeAdvice(string code, string other) =>
        $"Nothing to do if you want {code}'s change: its value is the one the game uses, and {other}'s value for this field has no effect. "
        + "Changing the load order does not change that, because code mods make their changes after every mod file is loaded.";

    /// <summary>
    /// A lone override: a change by a code mod (what it is made to do), worded by what it means; expected when the other mod only carries an old
    /// copy.
    /// </summary>
    static Finding CodeSingle(Finding f, string? copy)
    {
        f.Advice = CodeAdvice(f.Winner!, f.Overridden[0]);
        if (copy is not null && f.Category == Category.RealConflict)
        {
            f.Category = Category.Expected;
            f.WouldBe = Category.RealConflict;
            f.Reason = copy;
            f.Text += $" This is meant: {copy}.";
        }
        else if (f.Category == Category.RealConflict) f.Category = Category.CodeChanges;
        return f;
    }

    /// <summary>One code mod's changes of one field (or, for the lone ones, of several) over one or more other mods.</summary>
    static Finding CodeGroup(List<(Finding F, string? Copy)> list, IReadOnlyDictionary<string, ScannedMod> mods)
    {
        string code = list[0].F.Winner!;
        var others = list.Select(x => x.F.Overridden[0]).Distinct()
            .OrderBy(m => mods.TryGetValue(m, out var s) ? s.Order : int.MaxValue).ThenBy(m => m, StringComparer.Ordinal).ToList();
        var fields = list.Select(x => x.F.Field ?? "").Distinct().ToList();
        int n = list.Count, old = list.Count(x => x.Copy is not null);
        var types = list.Select(x => x.F.RecordType).Distinct().ToList();
        string records = types is [{ Length: > 0 } type] ? $"{type} records" : "records";
        string values = others.Count == 1 ? $"{others[0]}'s values" : $"the values of {Conflicts.Join(others)}";
        string holders = others.Count == 1 ? others[0] : "those mods";
        string copiesNote = old == n ? $" (all of them are old copies of other mods' records that {holders} carr{(others.Count == 1 ? "ies" : "y")})"
            : old > 0 ? $" ({old:N0} of them are old copies of other mods' records that {holders} carr{(others.Count == 1 ? "ies" : "y")})" : "";
        bool one = fields.Count == 1;
        string field = one ? fields[0] : "these fields";
        return new Finding
        {
            Id = $"code-group:{code}:{string.Join("+", others)}:{string.Join("+", fields)}",
            Category = Category.CodeChanges,
            Importance = list.Min(x => x.F.Importance),
            Kind = "code-changes",
            Title = one ? $"{code} changes {fields[0]} on {n:N0} {records}" : $"{code} changes {fields.Count} fields on {n:N0} {records}",
            Text = $"{code} changes {(one ? fields[0] : Conflicts.Join(fields))} on {n:N0} {records} over {values}{copiesNote}. This is what {code} does: "
                + $"it sets {(one ? "this field" : "these fields")} itself when the game starts. In your game {code}'s values are used for these records, "
                + $"and {values} for {field} have no effect.",
            Advice = $"Nothing to do: this is {code}'s purpose. Only if you need {values} for {field} would you have to turn {code} off.",
            Mods = [.. others, code],
            RecordType = types.Count == 1 ? types[0] : null,
            Field = one ? fields[0] : null,
            Winner = code,
            Overridden = others,
            Count = n,
            Grouped = n,
            Reason = old > 0 ? $"{old:N0} of the records are old copies {holders} carr{(others.Count == 1 ? "ies" : "y")} of records other mods made" : null,
            Items = [.. list.Select(x => new Item
            {
                Record = x.F.Record, Name = x.F.RecordName, Type = types.Count == 1 ? null : x.F.RecordType, Field = one ? null : x.F.Field,
                Values = x.F.Values, BaseValue = x.F.BaseValue, Importance = x.F.Importance,
                Note = x.Copy is null ? null : $"old copy of a record made by {Conflicts.Owner(x.F.Record!)}",
            })],
        };
    }

    #endregion

    #region Same value and expected

    /// <summary>The single findings of <paramref name="category"/> grouped by <paramref name="key"/> (two or more make a group).</summary>
    static List<Finding> Others(List<Finding> findings, Category category, Func<Finding, string> key, Func<List<Finding>, Finding> make)
    {
        var output = new List<Finding>();
        foreach (var group in findings.Where(f => f.Category == category && f.Grouped == 0).GroupBy(key))
        {
            var list = group.ToList();
            output.Add(list.Count >= 2 ? make(list) : list[0]);
        }
        output.AddRange(findings.Where(f => f.Category != category || f.Grouped != 0));
        return output;
    }

    /// <summary>Records on which the same mods set the same values.</summary>
    static Finding Same(List<Finding> list)
    {
        var who = list[0].Mods;
        int n = list.Count;
        return new Finding
        {
            Id = $"same-group:{string.Join("+", who)}",
            Category = Category.SameValue,
            Importance = list.Min(f => f.Importance),
            Kind = "same-value",
            Title = $"{Conflicts.Join(who)}: the same values on {n:N0} records",
            Text = $"{Conflicts.Join(who)} {(who.Count == 2 ? "both" : "all")} set the same values on {n:N0} records. Nothing is lost: the game gets "
                + "those values whichever loads last.",
            Mods = who,
            Count = n,
            Grouped = n,
            Items = [.. list.Select(f => new Item { Record = f.Record, Name = f.RecordName, Type = f.RecordType, Field = f.Field, Importance = f.Importance })],
        };
    }

    /// <summary>Records on which one mod overrides the same others, for the same kind of reason.</summary>
    static Finding Expected(List<Finding> list)
    {
        var first = list[0];
        string winner = first.Winner ?? first.Mods[^1];
        var others = first.Mods.Where(m => m != winner).ToList();
        string them = Conflicts.Join(others);
        int n = list.Count;
        var reasons = list.Select(WhyOf).Distinct().ToList();
        string meant = reasons switch
        {
            [{ } one] => $" This is meant: {Plural(one)}.",
            [null] => " The scan rates this as meant (the later mod builds on the other, or the records are copies).",
            _ => " This is meant; the list says why for each record.",
        };
        string s = others.Count == 1 ? "s" : "";
        string title = first.Kind switch
        {
            "owner-wins" => $"{winner}'s own records win over copies in {them} ({n:N0})",
            "patch" => $"{winner} adjusts {them} on {n:N0} records",
            "deleted-and-edited" => $"{winner} deletes {n:N0} records that {them} change{s}",
            "code-override" => $"{winner} changes {n:N0} old copies carried by {them}",
            _ => $"{winner} over {them} on {n:N0} records",
        };
        string text = first.Kind switch
        {
            "deleted-and-edited" => $"{winner} deletes {n:N0} records that {them} change{s}; {winner} loads last, so the records are gone and those changes do nothing.",
            "code-override" => $"The code mod {winner} changes {n:N0} records that {them} carr{(others.Count == 1 ? "ies" : "y")} as copies, so {winner}'s values are used.",
            _ => $"{winner} loads after {them} and its values are used on {n:N0} records.",
        };
        return new Finding
        {
            Id = $"expected-group:{string.Join("+", first.Mods)}:{first.Kind}",
            Category = Category.Expected,
            WouldBe = list.GroupBy(f => f.WouldBe).OrderByDescending(g => g.Count()).First().Key,
            Importance = list.Min(f => f.Importance),
            Kind = first.Kind,
            Title = title,
            Text = text + meant,
            Advice = "",
            Mods = first.Mods,
            Winner = winner,
            Overridden = others,
            Count = n,
            Grouped = n,
            Reason = reasons is [{ } r] ? r : null,
            Items = [.. list.Select(f => new Item
            {
                Record = f.Record, Name = f.RecordName, Type = f.RecordType, Field = f.Field, Values = f.Values.Count > 0 ? f.Values : null,
                BaseValue = f.BaseValue, Importance = f.Importance, Fields = f.Fields,
                Note = reasons.Count == 1 ? null : WhyOf(f),
            })],
        };
    }

    /// <summary>A single record's reason said of a group's records.</summary>
    static string Plural(string reason) => reason.Replace("a copy of this record, which", "copies of these records, which", StringComparison.Ordinal)
        .Replace("this record", "these records", StringComparison.Ordinal);

    /// <summary>Why an expected finding is meant: its reason, or (a report from before reasons were kept) the end of its text.</summary>
    static string? WhyOf(Finding f)
    {
        if (f.Reason is not null) return f.Reason;
        int at = f.Text.IndexOf("This is meant: ", StringComparison.Ordinal);
        return at < 0 ? null : f.Text[(at + 15)..].TrimEnd('.');
    }

    #endregion
}
