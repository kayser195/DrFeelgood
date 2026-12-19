using Meitou.Data;
using Meitou.Data.Fcs;

namespace DrFeelgood.Core;

/// <summary>
/// What code mods changed in the game data at start (their data phase), seen from the outcome: the running game's merged records against what
/// the data files alone give. MeitouClient keeps only a fingerprint of those changes (<see cref="GameDatabase.CodeEdits"/>), but it counts each
/// changed record as modified by the code mod's <c>.mod</c> file (<see cref="GameRecord.ModifiedBy"/>), so the records are known and their
/// on/off and number fields can be compared. Read-only; reads the live data from the scanning thread (nothing writes records after the start).
/// </summary>
public static class CodeEdits
{
    /// <summary>
    /// The records of <paramref name="live"/> that an enabled code mod changed, by string id, with those mods' names.
    /// </summary>
    public static Dictionary<string, List<string>> Touched(GameDatabase live, IReadOnlyList<ScannedMod> mods)
    {
        var files = mods.Where(m => m.IsCode && m.Loads).ToDictionary(m => m.Name + ".mod", m => m.Name, StringComparer.Ordinal);
        var touched = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        if (files.Count == 0) return touched;

        foreach (var type in Enum.GetValues<FcsRecordType>().Distinct())
        {
            foreach (var record in live.OfType(type))
            {
                List<string>? by = null;
                foreach (var file in record.ModifiedBy)
                    if (files.TryGetValue(file, out var name)) (by ??= []).Add(name);
                if (by is not null) touched[record.StringId] = [.. by.Distinct()];
            }
        }
        return touched;
    }

    /// <summary>
    /// The code mods' changes that override a data mod's change, as findings; counts of all their changes in <paramref name="stats"/>.
    /// </summary>
    public static List<Finding> Compare(GameDatabase live, Dictionary<string, List<string>> touched, Dictionary<string, List<Touch>> touches,
        GameDatabase baseGame, IReadOnlyList<ScannedMod> mods, List<HashSet<string>> declared, Func<string, string> nameOf, Dictionary<string, long> stats)
    {
        var findings = new List<Finding>();
        long changed = 0, overriding = 0;
        var index = mods.Select((m, i) => (m.Name, i)).ToDictionary(x => x.Name, x => x.i);

        foreach (var (id, by) in touched)
        {
            if (live.Find(id) is not { } now) continue;
            var original = baseGame.Find(id);
            var said = touches.GetValueOrDefault(id) ?? [];

            foreach (var (kind, field, value) in Fields(now))
            {
                string key = $"f:{kind}:{field}";
                var last = said.LastOrDefault(t => !t.Removed && t.Statements.Any(s => s.Key == key));
                // A code mod's own .mod records count as data files: only what differs from every data file is the code's.
                if (last is not null && by.Contains(mods[last.Mod].Name)) continue;

                string? expected = last?.Statements.First(s => s.Key == key).Value
                    ?? Statements.BaseValue(original, new Statement { Key = key, Part = Part.Field, FieldType = kind, Field = field });
                if (expected == value || expected is null) continue;
                changed++;

                if (last is null) continue; // the code changed an original value no data mod touched: no conflict
                overriding++;

                var dataMod = mods[last.Mod];
                string who = Conflicts.Join(by);
                bool expectedByDesign = by.All(c => declared[index[c]].Contains(dataMod.Name));
                string name = Words.Record(now.Name, id);
                findings.Add(new Finding
                {
                    Id = $"code:{id}:{key}",
                    Category = expectedByDesign ? Category.Expected : by.Count == 1 ? Category.RealConflict : Category.Notice,
                    WouldBe = expectedByDesign ? Category.RealConflict : null,
                    Importance = Words.Of(now.Type, kind, field),
                    Kind = "code-override",
                    Title = $"{name}: {field} (changed by code)",
                    Text = by.Count == 1
                        ? $"{dataMod.Name} sets {name}'s {field} to {Words.Short(expected, 60)}, but the code mod {who} changes it to {Words.Short(value, 60)} when the "
                          + "game starts. Code mods' changes come after every mod file, so the code mod's value is used."
                        : $"{dataMod.Name} sets {name}'s {field} to {Words.Short(expected, 60)}, but in the running game it is {Words.Short(value, 60)}: one of the "
                          + $"code mods {who} changed it at start (the scan cannot tell which).",
                    Advice = Grouping.CodeAdvice(who, dataMod.Name),
                    Mods = [dataMod.Name, .. by],
                    Record = id, RecordName = name, RecordType = Words.Type(now.Type), Field = field,
                    BaseValue = Statements.BaseValue(original, new Statement { Key = key, Part = Part.Field, FieldType = kind, Field = field }) ?? Words.NotSet,
                    Values = [new ModValue(dataMod.Name, dataMod.Order, expected), .. by.Select(c => new ModValue(c, mods[index[c]].Order, value))],
                    Winner = by.Count == 1 ? by[0] : null,
                    Overridden = [dataMod.Name],
                    Reason = expectedByDesign ? $"{who} names {dataMod.Name} as a mod it builds on" : null,
                });
            }
        }

        stats["fields changed by code mods"] = changed;
        stats["code mod changes over another mod's"] = overriding;
        stats["records changed by code mods"] = touched.Count;
        return findings;
    }

    /// <summary>A record's on/off and number fields, as the statements name and write them.</summary>
    static IEnumerable<(string Kind, string Field, string Value)> Fields(GameRecord r)
    {
        foreach (var (k, v) in r.Bools) if (k != FcsRecord.RemovedKey) yield return ("bool", k, Words.Of(v));
        foreach (var (k, v) in r.Ints) yield return ("int", k, Words.Of(v));
        foreach (var (k, v) in r.Floats) yield return ("float", k, Words.Of(v));
    }
}
