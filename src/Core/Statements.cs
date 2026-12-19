using Meitou.Data;
using Meitou.Data.Fcs;

namespace DrFeelgood.Core;

/// <summary>
/// What part of a record a statement is about.
/// </summary>
public enum Part
{
    /// <summary>A field (bool, int, float, vec3, vec4, string or filename).</summary>
    Field,
    /// <summary>An entry of a reference list.</summary>
    ListEntry,
    /// <summary>A placed part (an instance: a light, a node, a piece of a building).</summary>
    Placed,
    /// <summary>The record's name.</summary>
    Name,
}

/// <summary>
/// One thing a mod's record says: a field, list entry, placed part or name, and its value as text (null: removed or not set).
/// </summary>
public sealed class Statement
{
    /// <summary>What it is about: <c>f:&lt;type&gt;:&lt;field&gt;</c>, <c>r:&lt;list&gt;:&lt;target&gt;</c>, <c>p:&lt;id&gt;</c> or <c>n</c>.</summary>
    public required string Key { get; init; }
    public required Part Part { get; init; }
    /// <summary>For a field: <c>bool</c>, <c>int</c>, <c>float</c>, <c>vec3</c>, <c>vec4</c>, <c>string</c> or <c>filename</c>.</summary>
    public string FieldType { get; init; } = "";
    /// <summary>The field name, list name or part id.</summary>
    public string Field { get; init; } = "";
    /// <summary>For a list entry: the target record's string id.</summary>
    public string Target { get; init; } = "";
    /// <summary>The value as text; null when the statement removes it.</summary>
    public string? Value { get; init; }

    /// <summary>The kind used to rate importance (<see cref="Words.Of(FcsRecordType, string, string)"/>).</summary>
    public string Kind => Part switch { Part.Field => FieldType, Part.ListEntry => "list", Part.Placed => "part", _ => "name" };
}

/// <summary>
/// One mod's record entry for one record id.
/// </summary>
public sealed class Touch
{
    /// <summary>The mod's place in the scanned list (0-based index into the enabled mods).</summary>
    public required int Mod { get; init; }
    /// <summary>The record removes the record (REMOVED).</summary>
    public bool Removed { get; init; }
    /// <summary>The record is stated whole (the MODIFIED flag clear): FCS saved every field, not only the changed ones.</summary>
    public bool Whole { get; init; }
    public string Name { get; init; } = "";
    public FcsRecordType Type { get; init; }
    public List<Statement> Statements { get; } = [];
}

/// <summary>
/// Reads a data file's records into <see cref="Statement"/>s, and the merged base game's values for the same keys. Adapted from
/// KenshiPatchesAndFixesMeitou's DataGen <c>Statements</c> (which diffs a mod against the base game) to compare many mods with one another.
/// </summary>
public static class Statements
{
    /// <summary>
    /// What <paramref name="record"/> says. <paramref name="setsName"/>: whether its name applies (a rename, or a record that did not exist yet).
    /// </summary>
    public static Touch Of(FcsRecord record, int mod, bool setsName)
    {
        var touch = new Touch { Mod = mod, Removed = record.IsRemoved, Whole = !record.IsModified, Name = record.Name, Type = record.RecordType };
        if (touch.Removed) return touch;

        var s = touch.Statements;
        if (setsName) s.Add(new Statement { Key = "n", Part = Part.Name, Field = "name", Value = Words.Of(record.Name) });
        foreach (var (k, v) in record.Bools)
            if (k != FcsRecord.RemovedKey) s.Add(FieldOf("bool", k, Words.Of(v)));
        foreach (var (k, v) in record.Ints) s.Add(FieldOf("int", k, Words.Of(v)));
        foreach (var (k, v) in record.Floats) s.Add(FieldOf("float", k, Words.Of(v)));
        foreach (var (k, v) in record.Vector3S) s.Add(FieldOf("vec3", k, Words.Of(v)));
        foreach (var (k, v) in record.Vector4S) s.Add(FieldOf("vec4", k, Words.Of(v)));
        foreach (var (k, v) in record.Strings) s.Add(FieldOf("string", k, Words.Of(v)));
        foreach (var (k, v) in record.Filenames) s.Add(FieldOf("filename", k, Words.Of(v)));

        foreach (var (list, refs) in record.References)
        {
            foreach (var r in refs)
            {
                s.Add(new Statement
                {
                    Key = $"r:{list}:{r.TargetStringId}", Part = Part.ListEntry, Field = list, Target = r.TargetStringId,
                    Value = r.IsRemoved ? null : Words.Entry(r.Value0, r.Value1, r.Value2),
                });
            }
        }

        foreach (var i in record.Instances)
        {
            s.Add(new Statement
            {
                Key = "p:" + i.Id, Part = Part.Placed, Field = i.Id, Target = i.Target,
                Value = i.IsRemoved ? null : Words.Placed(i.Target, i.Position, i.Rotation, i.States),
            });
        }

        // A key a record lists twice: the later wins, as in the game's merge.
        if (s.Select(x => x.Key).Distinct().Count() != s.Count)
        {
            var last = new Dictionary<string, Statement>();
            foreach (var x in s) last[x.Key] = x;
            s.Clear();
            s.AddRange(last.Values);
        }

        return touch;
    }

    static Statement FieldOf(string type, string field, string value) =>
        new() { Key = $"f:{type}:{field}", Part = Part.Field, FieldType = type, Field = field, Value = value };

    /// <summary>
    /// The merged base game's value for <paramref name="s"/>'s key on <paramref name="record"/> (null: not set, or no such record).
    /// </summary>
    public static string? BaseValue(GameRecord? record, Statement s)
    {
        if (record is null) return null;

        switch (s.Part)
        {
            case Part.Name:
                return Words.Of(record.Name);
            case Part.ListEntry:
                foreach (var r in record.GetReferences(s.Field))
                    if (r.TargetStringId == s.Target) return Words.Entry(r.Values.Value0, r.Values.Value1, r.Values.Value2);
                return null;
            case Part.Placed:
                return record.Instances.TryGetValue(s.Field, out var i) && !i.IsCleared ? Words.Placed(i.Target, i.Position, i.Rotation, i.States) : null;
        }

        string f = s.Field;
        return s.FieldType switch
        {
            "bool" => record.Bools.TryGetValue(f, out var b) ? Words.Of(b) : null,
            "int" => record.Ints.TryGetValue(f, out var n) ? Words.Of(n) : null,
            "float" => record.Floats.TryGetValue(f, out var x) ? Words.Of(x) : null,
            "vec3" => record.Vector3S.TryGetValue(f, out var v) ? Words.Of(v) : null,
            "vec4" => record.Vector4S.TryGetValue(f, out var w) ? Words.Of(w) : null,
            "string" => record.Strings.TryGetValue(f, out var t) ? Words.Of(t) : null,
            "filename" => record.Filenames.TryGetValue(f, out var p) ? Words.Of(p) : null,
            _ => null,
        };
    }
}
