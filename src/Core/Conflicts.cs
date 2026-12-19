using Meitou.Data;

namespace DrFeelgood.Core;

/// <summary>
/// Works out how the enabled mods overlap, record by record, from each mod's <see cref="Touch"/> in load order and the base game's values.
/// </summary>
/// <param name="mods">The enabled mods, in load order (a touch's <see cref="Touch.Mod"/> indexes it).</param>
/// <param name="baseGame">The merged base game (the core files), for the original values.</param>
/// <param name="declares">Whether the mod at the first index names the mod at the second as a requirement or reference (a patch for it).</param>
/// <param name="nameOf">A record's display name by string id (the base game's, else a mod's).</param>
public sealed class Conflicts(IReadOnlyList<ScannedMod> mods, GameDatabase baseGame, Func<int, int, bool> declares, Func<string, string> nameOf)
{
    /// <summary>Each mod's index by name.</summary>
    readonly Dictionary<string, int> _index = mods.Select((m, i) => (m.Name, i)).ToDictionary(x => x.Name, x => x.i, StringComparer.Ordinal);

    /// <summary>
    /// Every overlap of one record's touches (two or more mods), appended to <paramref name="findings"/>.
    /// </summary>
    public void Record(string id, List<Touch> touches, List<Finding> findings)
    {
        if (touches.Select(t => t.Mod).Distinct().Count() < 2) return;

        var known = baseGame.Find(id);
        var type = known?.Type ?? touches[0].Type;
        string name = Words.Record(known?.Name ?? touches.First(t => !t.Removed).Name, id);
        if (type == Meitou.Data.Fcs.FcsRecordType.DialogueLine && (name == "DIALOGUE_LINE" || name == id))
        {
            string? line = known?.Strings.GetValueOrDefault("text0")
                ?? touches.SelectMany(t => t.Statements).FirstOrDefault(x => x.Key == "f:string:text0")?.Value?.Trim('"');
            if (!string.IsNullOrWhiteSpace(line)) name = $"line \"{Words.Short(line, 50)}\"";
        }
        string typeWords = Words.Type(type);

        if (touches.Any(t => t.Removed))
        {
            Deleted(id, name, typeWords, touches, findings);
            return;
        }

        var sameValue = new List<(Statement Key, List<int> Mods)>();
        var whole = new Dictionary<int, List<(Statement S, List<Touch> By, string? Base)>>();
        var expected = new Dictionary<int, List<(Statement S, List<(int Mod, string Why)> Overridden, FieldValues Values)>>();
        int? owner = Owner(id) is { } made && _index.TryGetValue(made, out int o) ? o : null;

        foreach (var group in touches.SelectMany(t => t.Statements.Select(s => (Touch: t, S: s))).GroupBy(x => x.S.Key))
        {
            var said = group.ToList();
            if (said.Select(x => x.Touch.Mod).Distinct().Count() < 2) continue;

            var first = said[0].S;
            string? original = Statements.BaseValue(known, first);
            var changers = said.Where(x => x.S.Value != original).ToList();
            if (changers.Count == 0) continue;

            var last = said[^1];
            string? final = last.S.Value;
            var overridden = said.Take(said.Count - 1).Where(x => x.S.Value != final && x.S.Value != original).Select(x => x.Touch).ToList();

            if (overridden.Count == 0)
            {
                if (changers.Select(x => x.Touch.Mod).Distinct().Count() >= 2) sameValue.Add((first, [.. changers.Select(x => x.Touch.Mod).Distinct()]));
                continue;
            }

            int winner = last.Touch.Mod;
            var why = overridden.Select(t => t.Mod).Distinct().Select(t => (Mod: t, Why: Meant(winner, t, owner))).ToList();
            if (why.All(w => w.Why is not null))
            {
                if (!expected.TryGetValue(winner, out var list)) expected[winner] = list = [];
                list.Add((first, [.. why.Select(w => (w.Mod, w.Why!))], new FieldValues(FieldWords(first),
                    [.. said.Select(x => new ModValue(mods[x.Touch.Mod].Name, mods[x.Touch.Mod].Order, Shown(x.S)))], original is null ? null : Words.Short(original))));
                continue;
            }

            if (last.Touch.Whole && final == original)
            {
                if (!whole.TryGetValue(winner, out var list)) whole[winner] = list = [];
                list.Add((first, overridden, original));
                continue;
            }

            findings.Add(One(id, name, typeWords, type, said.Select(x => (x.Touch.Mod, x.S)).ToList(), original, final == original && final is not null));
        }

        foreach (var (winner, list) in whole) findings.Add(Whole(id, name, typeWords, type, winner, list));
        foreach (var (winner, list) in expected) findings.Add(Expected(id, name, typeWords, type, winner, list, owner == winner));
        if (sameValue.Count > 0) findings.Add(Same(id, name, typeWords, type, sameValue));
    }

    #region Kinds

    /// <summary>
    /// Kinds 1 and 3: mods set one field (or list entry, or placed part) to different values; the last one is used.
    /// </summary>
    Finding One(string id, string name, string typeWords, Meitou.Data.Fcs.FcsRecordType type, List<(int Mod, Statement S)> said, string? original,
        bool putsBack)
    {
        var s = said[0].S;
        var (winnerMod, winnerS) = said[^1];
        string winner = mods[winnerMod].Name;
        var values = said.Select(x => new ModValue(mods[x.Mod].Name, mods[x.Mod].Order, Shown(x.S))).ToList();
        var overridden = said.Take(said.Count - 1).Where(x => x.S.Value != winnerS.Value && x.S.Value != original)
            .Select(x => mods[x.Mod].Name).Distinct().ToList();
        string field = FieldWords(s);
        bool list = s.Part is Part.ListEntry or Part.Placed;

        string text;
        if (list)
        {
            text = $"{Join(values.Select(v => v.Mod).Distinct())} change the same {(s.Part == Part.Placed ? "placed part" : "list entry")} of {name} ({field}): "
                + string.Join("; ", values.Select(v => $"{v.Mod} {Did(v.Value)}")) + $". {winner} loads later, so its version is used"
                + (winnerS.Value is null ? " and the entry is gone." : ".");
        }
        else if (putsBack)
        {
            text = $"{Join(overridden)} {(overridden.Count == 1 ? "changes" : "change")} {name}'s {field}, but {winner} loads later and sets it back to the "
                + $"original value {Words.Short(original ?? Words.NotSet, 60)}, undoing the change.";
        }
        else
        {
            var who = values.Select(v => v.Mod).Distinct().ToList();
            text = $"{Join(who)} {(who.Count == 2 ? "both" : "all")} change {name}'s {field}: "
                + string.Join(", ", values.Select(v => $"{v.Mod} sets {Words.Short(v.Value, 60)}")) + $". {winner} loads later, so "
                + $"{Words.Short(Shown(winnerS), 60)} is used.";
        }

        return new Finding
        {
            Id = $"{(list ? "list" : "field")}:{id}:{s.Key}",
            Category = list ? Category.ListConflict : Category.RealConflict,
            Importance = Words.Of(type, s.Kind, s.Field),
            Kind = list ? (s.Part == Part.Placed ? "placed-part" : "list-entry") : putsBack ? "puts-back" : "field",
            Title = $"{name}: {field}",
            Text = text,
            Advice = overridden.Count == 1
                ? $"If you want {overridden[0]}'s version, load it after {winner} (lower in the mod list). If both should apply, a patch that combines them is needed."
                : $"If you want the version of one of {Join(overridden)}, load that mod after {winner} (lower in the mod list). If they should all apply, a patch that combines them is needed.",
            Mods = [.. said.Select(x => mods[x.Mod].Name).Distinct()],
            Record = id, RecordName = name, RecordType = typeWords, Field = field,
            BaseValue = original is null ? Words.NotSet : Words.Short(original),
            Values = values, Winner = winner, Overridden = overridden,
        };
    }

    /// <summary>
    /// Kind 4: one mod deletes the record, another changes it.
    /// </summary>
    void Deleted(string id, string name, string typeWords, List<Touch> touches, List<Finding> findings)
    {
        var last = touches[^1];
        var removers = touches.Where(t => t.Removed).Select(t => mods[t.Mod].Name).Distinct().ToList();
        var editors = touches.Where(t => !t.Removed).Select(t => mods[t.Mod].Name).Distinct().ToList();
        if (editors.Count == 0) return; // several mods delete it: the same thing twice

        string text;
        if (last.Removed)
        {
            var lost = touches.Where(t => !t.Removed && t.Mod < last.Mod).Select(t => mods[t.Mod].Name).Distinct().ToList();
            text = $"{Join(removers)} {(removers.Count == 1 ? "deletes" : "delete")} the {typeWords} {name}, which {Join(editors)} "
                + $"{(editors.Count == 1 ? "changes" : "change")}. {mods[last.Mod].Name} loads last, so the record is gone and "
                + $"{Join(lost)}'s changes to it do nothing.";
        }
        else
        {
            int cut = touches.FindLastIndex(t => t.Removed);
            var after = touches.Skip(cut + 1).Select(t => mods[t.Mod].Name).Distinct().ToList();
            text = $"{mods[touches[cut].Mod].Name} deletes the {typeWords} {name}, but {Join(after)} {(after.Count == 1 ? "loads" : "load")} later and "
                + $"{(after.Count == 1 ? "makes" : "make")} it again with only {(after.Count == 1 ? "its" : "their")} own values: "
                + "everything else the record had (the original game's values and earlier mods' changes) is lost.";
        }

        int winner = last.Mod;
        var others = touches.Where(t => t.Mod != winner).Select(t => t.Mod).Distinct().ToList();
        int? made = Owner(id) is { } m && _index.TryGetValue(m, out int at) ? at : null;
        var reasons = others.Select(o => Meant(winner, o, made)).ToList();
        bool expected = reasons.All(r => r is not null);
        findings.Add(new Finding
        {
            Id = $"deleted:{id}",
            Category = expected ? Category.Expected : Category.DeletedAndEdited,
            WouldBe = expected ? Category.DeletedAndEdited : null,
            Importance = Importance.Gameplay,
            Kind = "deleted-and-edited",
            Title = $"{name}: deleted and changed",
            Text = text,
            Advice = "Keep only one of these mods, or check their pages for a compatibility patch.",
            Mods = [.. touches.Select(t => mods[t.Mod].Name).Distinct()],
            Record = id, RecordName = name, RecordType = typeWords, Field = "the whole record",
            Values = [.. touches.Select(t => new ModValue(mods[t.Mod].Name, mods[t.Mod].Order, t.Removed ? "deletes it" : $"changes {t.Statements.Count} values"))],
            Winner = mods[winner].Name,
            Overridden = [.. others.Select(o => mods[o].Name)],
            Reason = expected ? string.Join("; ", reasons) : null,
        });
    }

    /// <summary>
    /// Kind 5: a later mod states the record whole and puts the original values back over earlier mods' changes.
    /// </summary>
    Finding Whole(string id, string name, string typeWords, Meitou.Data.Fcs.FcsRecordType type, int winner, List<(Statement S, List<Touch> By, string? Base)> wiped)
    {
        var lost = wiped.SelectMany(w => w.By).Select(t => t.Mod).Distinct().Order().Select(m => mods[m].Name).ToList();
        string fields = string.Join(", ", wiped.Take(8).Select(w => FieldWords(w.S))) + (wiped.Count > 8 ? $" and {wiped.Count - 8} more" : "");
        var importance = wiped.Select(w => Words.Of(type, w.S.Kind, w.S.Field)).Min();
        return new Finding
        {
            Id = $"whole:{id}:{mods[winner].Name}",
            Category = Category.ReplacedWhole,
            Importance = importance,
            Kind = "replaced-whole",
            Title = $"{name}: replaced whole by {mods[winner].Name}",
            Text = $"{mods[winner].Name} carries a full copy of the {typeWords} {name} and loads after {Join(lost)}, so it puts the original "
                + $"values back and wipes their changes to {fields}.",
            Advice = $"Load {mods[winner].Name} before {Join(lost)} (higher in the mod list) if its other changes still matter to you, or ask its author to save only the changes.",
            Mods = [.. lost.Append(mods[winner].Name)],
            Record = id, RecordName = name, RecordType = typeWords, Field = fields,
            Values = [.. wiped.SelectMany(w => w.By).DistinctBy(t => t.Mod).Select(t => new ModValue(mods[t.Mod].Name, mods[t.Mod].Order, "its changes are wiped")),
                new ModValue(mods[winner].Name, mods[winner].Order, "puts the original values back")],
            Winner = mods[winner].Name, Overridden = lost, Count = wiped.Count,
        };
    }

    /// <summary>
    /// An overlap that is meant (<see cref="Meant"/>): every mod the later one overrides has a reason.
    /// </summary>
    Finding Expected(string id, string name, string typeWords, Meitou.Data.Fcs.FcsRecordType type, int winner,
        List<(Statement S, List<(int Mod, string Why)> Overridden, FieldValues Values)> list, bool ownerWins)
    {
        var over = list.SelectMany(x => x.Overridden).DistinctBy(x => x.Mod).OrderBy(x => x.Mod).ToList();
        var names = over.Select(x => mods[x.Mod].Name).ToList();
        string fields = string.Join(", ", list.Take(8).Select(x => FieldWords(x.S))) + (list.Count > 8 ? $" and {list.Count - 8} more" : "");
        return new Finding
        {
            Id = $"expected:{id}:{mods[winner].Name}",
            Category = Category.Expected,
            WouldBe = list.All(x => x.S.Part is Part.ListEntry or Part.Placed) ? Category.ListConflict : Category.RealConflict,
            Importance = list.Select(x => Words.Of(type, x.S.Kind, x.S.Field)).Min(),
            Kind = ownerWins ? "owner-wins" : "patch",
            Title = ownerWins ? $"{name}: {mods[winner].Name}'s own record wins over copies" : $"{name}: {mods[winner].Name} adjusts {Join(names)}",
            Text = $"{mods[winner].Name} loads after {Join(names)} and its values for {fields} of the {typeWords} {name} are used. This is meant: "
                + string.Join("; ", over.Select(x => x.Why)) + ".",
            Mods = [.. names.Append(mods[winner].Name)],
            Record = id, RecordName = name, RecordType = typeWords, Field = fields,
            Winner = mods[winner].Name, Overridden = names, Count = list.Count,
            Reason = string.Join("; ", over.Select(x => x.Why)),
            Fields = [.. list.Select(x => x.Values)],
        };
    }

    /// <summary>
    /// Why the later mod <paramref name="winner"/> overriding <paramref name="earlier"/> on a record made by <paramref name="owner"/> is meant; null
    /// when it is not known to be: <paramref name="winner"/> names it as a requirement or reference, or says by its name that it is a patch for it,
    /// or <paramref name="earlier"/> holds a copy of a record another mod made (the owner wins over copies; a copy-holder that names the owner as
    /// its requirement is a patch in the wrong order, and stays a conflict).
    /// </summary>
    string? Meant(int winner, int earlier, int? owner)
    {
        string w = mods[winner].Name, e = mods[earlier].Name;
        if (declares(winner, earlier)) return $"{w} names {e} as a mod it builds on";
        if (NamedPatch(w, e)) return $"{w} is by its name a patch for {e}";
        if (owner is { } o && o != earlier && !declares(earlier, o))
        {
            if (o == winner) return $"{e} carries a copy of this record, which {w} made (usually an older copy kept for compatibility)";
            if (o > earlier) return $"{e} carries a copy of this record, which {mods[o].Name} made and which loads after it";
        }
        return null;
    }

    /// <summary>Whether <paramref name="later"/>'s name says it is a patch for <paramref name="earlier"/> ("LivingWorld ally patch" for "LivingWorld").</summary>
    public static bool NamedPatch(string later, string earlier)
    {
        static string Plain(string n) => new([.. n.ToLowerInvariant().Where(char.IsLetterOrDigit)]);
        string l = Plain(later), e = Plain(earlier);
        return e.Length >= 4 && l != e && (l.Contains("patch", StringComparison.Ordinal) || l.Contains("fix", StringComparison.Ordinal)
            || l.Contains("compat", StringComparison.Ordinal) || l.Contains("addon", StringComparison.Ordinal)) && l.Contains(e, StringComparison.Ordinal);
    }

    /// <summary>
    /// Kind 2: several mods set the same value. Harmless; one finding per record.
    /// </summary>
    Finding Same(string id, string name, string typeWords, Meitou.Data.Fcs.FcsRecordType type, List<(Statement S, List<int> Mods)> list)
    {
        var who = list.SelectMany(x => x.Mods).Distinct().Order().Select(m => mods[m].Name).ToList();
        string fields = string.Join(", ", list.Take(8).Select(x => FieldWords(x.S) + " = " + Words.Short(Shown(x.S), 40))) + (list.Count > 8 ? $" and {list.Count - 8} more" : "");
        return new Finding
        {
            Id = $"same:{id}",
            Category = Category.SameValue,
            Importance = list.Select(x => Words.Of(type, x.S.Kind, x.S.Field)).Min(),
            Kind = "same-value",
            Title = $"{name}: same change in {who.Count} mods",
            Text = $"{Join(who)} make the same change to the {typeWords} {name} ({fields}). Nothing is lost.",
            Mods = who, Record = id, RecordName = name, RecordType = typeWords, Field = fields, Count = list.Count,
        };
    }

    #endregion

    #region Words

    /// <summary>The mod that made a record, from its string id (<c>&lt;n&gt;-&lt;file&gt;</c>): the file without <c>.mod</c>; null for the core files.</summary>
    public static string? Owner(string id)
    {
        int dash = id.IndexOf('-');
        if (dash < 0) return null;
        string file = id[(dash + 1)..];
        if (!file.EndsWith(".mod", StringComparison.OrdinalIgnoreCase)) return null;
        string name = file[..^4];
        return Meitou.Content.ModList.CoreModNames.Contains(name) ? null : name;
    }

    string FieldWords(Statement s) => s.Part switch
    {
        Part.ListEntry => Words.ListEntry(s.Field, nameOf(s.Target)),
        Part.Placed => $"placed part {s.Field}",
        Part.Name => "name",
        _ => s.Field,
    };

    string Shown(Statement s) => s.Value switch
    {
        null => s.Part is Part.ListEntry or Part.Placed ? Words.Removed : Words.NotSet,
        var v when s.Part == Part.ListEntry => v,
        var v when s.Part == Part.Placed => nameOf(s.Target) + v[s.Target.Length..],
        var v => v,
    };

    static string Did(string value) => value == Words.Removed ? "removes it" : "has it " + Words.Short(value, 60);

    /// <summary>Names joined as "A", "A and B", "A, B and C".</summary>
    public static string Join(IEnumerable<string> names)
    {
        var list = names.ToList();
        return list.Count switch
        {
            0 => "",
            1 => list[0],
            _ => string.Join(", ", list.Take(list.Count - 1)) + " and " + list[^1],
        };
    }

    #endregion
}
