using System.Numerics;
using System.Security.Cryptography;
using DrFeelgood.Core;
using Meitou.Data.Fcs;

namespace CoreTests;

/// <summary>
/// A made-up Kenshi install in a temporary folder, laid out as a Steam library (<c>steamapps/common/Kenshi</c>, with the Workshop folder
/// <c>steamapps/workshop/content/233860</c>): a small base game, mods written with MeitouClient's <see cref="FcsWriter"/>, and mods.cfg.
/// </summary>
sealed class Fake : IDisposable
{
    public string Library { get; }
    public string Root { get; }
    public string Workshop { get; }
    public string Data => Path.Combine(Root, "data");
    public string Mods => Path.Combine(Root, "mods");

    /// <summary>The base game: Food Store (building, 18 x 18, max slope 25, a "limit inventory" list with Bread), Bread (item), Rope (item).</summary>
    public const string FoodStore = "882-gamedata.base", Bread = "100-gamedata.base", Rope = "101-gamedata.base", Hut = "200-gamedata.base";

    public Fake()
    {
        Library = Path.Combine(Path.GetTempPath(), "drfeelgood-tests", Guid.NewGuid().ToString("N"));
        Root = Path.Combine(Library, "steamapps", "common", "Kenshi");
        Workshop = Path.Combine(Library, "steamapps", "workshop", "content", "233860");
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(Mods);
        Directory.CreateDirectory(Workshop);

        var food = Record(FoodStore, "Food Store", FcsRecordType.Building, r =>
        {
            r.Ints["storage size width"] = 18;
            r.Ints["storage size height"] = 18;
            r.Floats["max slope"] = 25;
            r.Floats["stackable bonus mult"] = 4;
            r.Bools["is feature"] = false;
            r.Strings["description"] = "A general storage for all food items.";
            r.References["limit inventory"] = [new FcsReference(Bread, 0, 0, 0)];
        }, whole: true);
        var hut = Record(Hut, "Hut", FcsRecordType.Building, r => { r.Floats["max slope"] = 25; r.Ints["floors"] = 1; }, whole: true);
        var bread = Record(Bread, "Bread", FcsRecordType.Item, r => r.Ints["value"] = 10, whole: true);
        var rope = Record(Rope, "Rope", FcsRecordType.Item, r => r.Ints["value"] = 5, whole: true);
        Write(Path.Combine(Data, "gamedata.base"), [food, hut, bread, rope]);
    }

    /// <summary>A record: a change (MODIFIED flag) unless <paramref name="whole"/>.</summary>
    public static FcsRecord Record(string id, string name, FcsRecordType type, Action<FcsRecord>? fill = null, bool whole = false, bool renamed = false)
    {
        var r = new FcsRecord { StringId = id, Name = name, Type = (int)type, Flags = (whole ? 0u : 1u) | (renamed ? 2u : 0u) };
        fill?.Invoke(r);
        return r;
    }

    /// <summary>A change of one int field of a base record.</summary>
    public static FcsRecord Int(string id, string field, int value, string name = "Food Store") =>
        Record(id, name, FcsRecordType.Building, r => r.Ints[field] = value);

    /// <summary>A record that deletes <paramref name="id"/>.</summary>
    public static FcsRecord Delete(string id, string name = "Food Store") =>
        Record(id, name, FcsRecordType.Building, r => r.Bools[FcsRecord.RemovedKey] = true);

    /// <summary>A record that sets (or removes, with null) one list entry.</summary>
    public static FcsRecord Entry(string id, string list, string target, (int, int, int)? values) =>
        Record(id, "Food Store", FcsRecordType.Building, r => r.References[list] =
            [values is { } v ? new FcsReference(target, v.Item1, v.Item2, v.Item3) : FcsReference.Removed(target)]);

    static void Write(string path, IEnumerable<FcsRecord> records, string description = "", IEnumerable<string>? requires = null,
        IEnumerable<string>? references = null)
    {
        var file = new FcsFile { FileType = FcsFileType.V17, Description = description };
        file.Records.AddRange(records);
        file.Dependencies.AddRange(requires ?? []);
        file.References.AddRange(references ?? []);
        FcsWriter.WriteFile(file, path);
    }

    /// <summary>
    /// A local mod <c>mods/&lt;name&gt;/&lt;name&gt;.mod</c> (or a Workshop item when <paramref name="workshopId"/> is set); returns its folder.
    /// </summary>
    public string Mod(string name, IEnumerable<FcsRecord> records, IEnumerable<string>? requires = null, IEnumerable<string>? references = null,
        string description = "", string? workshopId = null)
    {
        string folder = workshopId is null ? Path.Combine(Mods, name) : Path.Combine(Workshop, workshopId);
        Directory.CreateDirectory(folder);
        Write(Path.Combine(folder, name + ".mod"), records, description, requires, references);
        return folder;
    }

    /// <summary>Writes mods.cfg with these lines as given.</summary>
    public void Cfg(params string[] lines) => File.WriteAllText(Path.Combine(Data, "mods.cfg"), string.Join("\n", lines) + "\n");

    /// <summary>Writes mods.cfg naming <paramref name="names"/> in order.</summary>
    public void Enable(params string[] names) => Cfg([.. names.Select(n => n + ".mod")]);

    /// <summary>Scans.</summary>
    public ScanResult Scan(string? meitou = "0.33.0", string? log = null, CancellationToken cancel = default) =>
        DrFeelgood.Core.Scan.Run(new ScanOptions { GameRoot = Root, MeitouVersion = meitou, LogFile = log, Cancel = cancel });

    /// <summary>Every file under the library with its hash, to show a scan changed nothing.</summary>
    public Dictionary<string, string> Hashes() =>
        Directory.EnumerateFiles(Library, "*", SearchOption.AllDirectories)
            .ToDictionary(f => f, f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))) + File.GetLastWriteTimeUtc(f).Ticks);

    public void Dispose()
    {
        try
        {
            Directory.Delete(Library, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    /// <summary>A 3D point, for placed parts.</summary>
    public static Vector3 At(float x) => new(x, 0, 0);
}
