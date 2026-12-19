using System.Globalization;
using System.Numerics;
using Meitou.Data.Fcs;

namespace DrFeelgood.Core;

/// <summary>
/// Values as short text, record types and fields in words, and how much a field matters (<see cref="Importance"/>).
/// </summary>
public static class Words
{
    #region Values

    /// <summary>Text of a value that is not there (an absent field, a list entry not in the list, a removed record).</summary>
    public const string NotSet = "(not set)";

    /// <summary>Text of a list entry or placed part that is removed (the same as not set when compared).</summary>
    public const string Removed = "(removed)";

    public static string Of(bool v) => v ? "true" : "false";

    public static string Of(int v) => v.ToString(CultureInfo.InvariantCulture);

    /// <summary>A float as the shortest text that reads back to it.</summary>
    public static string Of(float v) => v.ToString(CultureInfo.InvariantCulture);

    public static string Of(Vector3 v) => $"({Of(v.X)}, {Of(v.Y)}, {Of(v.Z)})";

    public static string Of(Vector4 v) => $"({Of(v.X)}, {Of(v.Y)}, {Of(v.Z)}, {Of(v.W)})";

    public static string Of(string s) => "\"" + s + "\"";

    /// <summary>A list entry's three numbers.</summary>
    public static string Entry(int v0, int v1, int v2) => $"in the list ({v0}, {v1}, {v2})";

    /// <summary>A placed part: what it places and where.</summary>
    public static string Placed(string target, Vector3 at, Quaternion rotation, IEnumerable<string> states) =>
        $"{target} at ({Round(at.X)}, {Round(at.Y)}, {Round(at.Z)}) turned ({Round(rotation.W)}, {Round(rotation.X)}, {Round(rotation.Y)}, {Round(rotation.Z)})"
        + (states.Any() ? " states " + string.Join("|", states) : "");

    static string Round(float v) => MathF.Round(v, 3).ToString(CultureInfo.InvariantCulture);

    /// <summary>A value cut for display (the comparison uses the whole value).</summary>
    public static string Short(string value, int max = 120) => value.Length <= max ? value : value[..(max - 1)] + "…";

    #endregion

    #region Names

    /// <summary>A record type in words: <c>Building</c> → "building", <c>ItemPlacementGroup</c> → "item placement group".</summary>
    public static string Type(FcsRecordType type)
    {
        string name = type.ToString();
        var text = new System.Text.StringBuilder();
        for (int i = 0; i < name.Length; i++)
        {
            if (i > 0 && char.IsUpper(name[i])) text.Append(' ');
            text.Append(char.ToLowerInvariant(name[i]));
        }
        return text.ToString();
    }

    /// <summary>A record shown by its name, with its id when the name is empty.</summary>
    public static string Record(string name, string id) => name.Length > 0 ? name : id;

    /// <summary>A list and its entry in words.</summary>
    public static string ListEntry(string list, string targetName) => $"list \"{list}\", entry {targetName}";

    #endregion

    #region Importance

    /// <summary>Record types whose fields only change how things look or sound.</summary>
    static readonly HashSet<FcsRecordType> CosmeticTypes =
    [
        FcsRecordType.ColorData, FcsRecordType.Light, FcsRecordType.MaterialSpecsClothing, FcsRecordType.MaterialSpecsWeapon,
        FcsRecordType.MaterialSpecsCollection, FcsRecordType.MaterialSpec, FcsRecordType.WordSwaps, FcsRecordType.FoliageLayer,
        FcsRecordType.FoliageMesh, FcsRecordType.Grass, FcsRecordType.EnvironmentResources, FcsRecordType.Camera, FcsRecordType.AmbientSound,
        FcsRecordType.TerrainDecals, FcsRecordType.EffectFogVolume, FcsRecordType.WildlifeBirds, FcsRecordType.AnimationFile,
    ];

    /// <summary>Words in a field name that mark it as looks or text.</summary>
    static readonly string[] CosmeticWords =
    [
        "name", "description", "desc", "icon", "sort", "colour", "color", "texture", "material", "mesh", "model", "portrait", "tooltip",
        "sound", "audio", "music", "anim", "particle", "effect", "decal", "lod", "tint", "label", "text", "title", "image", "camera",
        "fog", "light", "glow", "shadow", "skin", "hair", "beard", "tattoo", "paint", "hue",
    ];

    /// <summary>Words in a number field's name that make it a rule rather than an amount.</summary>
    static readonly string[] RuleWords = ["type", "slot", "class", "category", "mode", "flag", "enabled", "state", "layout", "shape", "link"];

    /// <summary>
    /// How much a change to <paramref name="field"/> (of kind <paramref name="kind"/>: <c>bool</c>, <c>int</c>, <c>float</c>, <c>vec3</c>,
    /// <c>vec4</c>, <c>string</c>, <c>filename</c>, <c>list</c>, <c>part</c>, <c>name</c>, <c>record</c>) of a record of <paramref name="type"/>
    /// matters.
    /// </summary>
    public static Importance Of(FcsRecordType type, string kind, string field)
    {
        if (kind is "name" or "string" or "filename") return Importance.Cosmetic;
        if (CosmeticTypes.Contains(type)) return Importance.Cosmetic;

        string f = field.ToLowerInvariant();
        if (kind is "list" or "part" or "record") return kind == "list" && HasWord(f, CosmeticWords) ? Importance.Cosmetic : Importance.Gameplay;
        if (HasWord(f, CosmeticWords)) return Importance.Cosmetic;
        if (kind == "bool") return Importance.Gameplay;
        if (kind is "vec3" or "vec4") return Importance.Cosmetic;
        if (kind == "int" && HasWord(f, RuleWords)) return Importance.Gameplay;
        return Importance.Balance;
    }

    /// <summary>Whether <paramref name="field"/> holds one of <paramref name="words"/> as a word or word start (so "sort order", "icon", "meshes").</summary>
    static bool HasWord(string field, string[] words)
    {
        foreach (var word in words)
        {
            int at = field.IndexOf(word, StringComparison.Ordinal);
            while (at >= 0)
            {
                if (at == 0 || !char.IsLetter(field[at - 1])) return true;
                at = field.IndexOf(word, at + 1, StringComparison.Ordinal);
            }
        }
        return false;
    }

    /// <summary>A category in words, for the page and the report.</summary>
    public static string Of(Category c) => c switch
    {
        Category.CantLoad => "Can't load",
        Category.RealConflict => "Real conflict",
        Category.ListConflict => "List conflict",
        Category.DeletedAndEdited => "Deleted and edited",
        Category.ReplacedWhole => "Replaced whole",
        Category.SameValue => "Same value (harmless)",
        Category.Expected => "Expected (by design)",
        Category.Notice => "Notice",
        Category.CodeChanges => "Changes by code mods",
        _ => c.ToString(),
    };

    #endregion
}
