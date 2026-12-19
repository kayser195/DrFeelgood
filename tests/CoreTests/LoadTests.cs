using DrFeelgood.Core;
using Meitou.Data.Fcs;
using static CoreTests.Fake;

namespace CoreTests;

/// <summary>
/// Every "can't load" check, on made-up installs: missing, duplicate and ignored mods.cfg entries, bad and damaged files, empty mods,
/// requirements, code mods (API, game version, DLL, built in), RE_Kenshi plugins, missing files, copies, description hints and the game log.
/// </summary>
static class LoadTests
{
    public static readonly (string Name, Action<Checks> Run)[] All =
    [
        ("can't load: mods.cfg names a mod that is not installed", Missing),
        ("can't load: a mod listed twice in mods.cfg", Duplicate),
        ("can't load: a mods.cfg line the game ignores", IgnoredLine),
        ("can't load: a file too short to be a mod", TooShort),
        ("can't load: a file of an unknown type", WrongType),
        ("can't load: a damaged (cut off) file", Damaged),
        ("can't load: an empty mod; a code mod's placeholder is not empty", Empty),
        ("can't load: a requirement not installed, turned off, or loading later", Requirements),
        ("can't load: a code mod for another API version", CodeApi),
        ("can't load: a code mod for another MeitouClient version (TimeLight Sword Sparks style)", CodeGameVersion),
        ("can't load: a code mod whose DLL is missing", CodeDll),
        ("can't load: a mod MeitouClient has built in", BuiltIn),
        ("can't load: an RE_Kenshi plugin mod", Plugin),
        ("can't load: files a mod names that do not exist", Assets),
        ("can't load: one mod in two folders", TwoCopies),
        ("can't load: the same file enabled under two names", SameFileTwice),
        ("notice: a description that says a mod needs another (Meitou Rotation style)", DescribedNeed),
        ("notice: what the game's log said", Log),
    ];

    static List<Finding> Kind(ScanResult r, string kind) => [.. r.Findings.Where(f => f.Kind == kind)];

    static string All_(ScanResult r) => string.Join(" | ", r.Findings.Select(f => $"{f.Kind}: {f.Title}"));

    static void Missing(Checks c)
    {
        using var g = new Fake();
        g.Mod("Here", [Int(FoodStore, "floors", 1)]);
        g.Enable("Here", "Gone");
        var r = g.Scan();
        var f = Kind(r, "missing-mod");
        c.That(f.Count == 1 && f[0].Mods.SequenceEqual(["Gone"]) && f[0].Category == Category.CantLoad && f[0].Importance == Importance.Critical,
            "Gone is reported, critical", All_(r));
        c.That(r.Mods.Single(m => m.Name == "Gone").Origin == ModOrigin.Missing, "and marked missing");
    }

    static void Duplicate(Checks c)
    {
        using var g = new Fake();
        g.Mod("Twice", [Int(FoodStore, "floors", 1)]);
        g.Cfg("Twice.mod", "Twice.mod");
        var r = g.Scan();
        c.That(Kind(r, "duplicate-entry").Count == 1 && r.Mods.Count == 1, "listed twice, loaded once", All_(r));
    }

    static void IgnoredLine(Checks c)
    {
        using var g = new Fake();
        g.Mod("Spaced", [Int(FoodStore, "floors", 1)]);
        g.Cfg("Spaced.mod ", "# a comment.mod");
        var r = g.Scan();
        c.That(Kind(r, "ignored-line").Count == 1 && r.Mods.Count == 0, "the line with a trailing space is ignored (the comment is not reported)", All_(r));
    }

    static void TooShort(Checks c)
    {
        using var g = new Fake();
        Directory.CreateDirectory(Path.Combine(g.Mods, "Tiny"));
        File.WriteAllBytes(Path.Combine(g.Mods, "Tiny", "Tiny.mod"), [1, 2, 3]);
        g.Enable("Tiny");
        var r = g.Scan();
        c.That(Kind(r, "invalid-file").Count == 1 && !r.Mods[0].Loads, "a 3-byte file does not load", All_(r));
    }

    static void WrongType(Checks c)
    {
        using var g = new Fake();
        Directory.CreateDirectory(Path.Combine(g.Mods, "Odd"));
        File.WriteAllBytes(Path.Combine(g.Mods, "Odd", "Odd.mod"), [99, 0, 0, 0, 0, 0, 0, 0]);
        g.Enable("Odd");
        var r = g.Scan();
        c.That(Kind(r, "invalid-file").Count == 1 && Kind(r, "invalid-file")[0].Text.Contains("type 99"), "type 99 is refused", All_(r));
    }

    static void Damaged(Checks c)
    {
        using var g = new Fake();
        string folder = g.Mod("Cut", [Int(FoodStore, "storage size width", 4), Int(Hut, "floors", 3, "Hut")]);
        string path = Path.Combine(folder, "Cut.mod");
        var bytes = File.ReadAllBytes(path);
        File.WriteAllBytes(path, bytes[..(bytes.Length - 20)]);
        g.Enable("Cut");
        var r = g.Scan();
        c.That(Kind(r, "damaged-file").Count == 1, "a cut-off file is damaged", All_(r));
    }

    static void Empty(Checks c)
    {
        using var g = new Fake();
        g.Mod("Nothing", []);
        string code = g.Mod("Code Mod", []);
        File.WriteAllText(Path.Combine(code, "meitou.json"), """{ "id": "code.mod", "apiVersion": 9, "assemblies": ["Code.dll"], "entry": "Code.Mod" }""");
        File.WriteAllBytes(Path.Combine(code, "Code.dll"), [0]);
        string textures = g.Mod("Retexture", []);
        File.WriteAllBytes(Path.Combine(textures, "rock.dds"), [0]);
        string names = g.Mod("More Names", []);
        File.WriteAllText(Path.Combine(names, "namesM.txt"), "Gristleflap");
        string notes = g.Mod("Nothing Either", []);
        File.WriteAllText(Path.Combine(notes, "README.txt"), "notes");
        File.WriteAllText(Path.Combine(notes, "workshop_description.txt"), "text");
        g.Enable("Nothing", "Code Mod", "Retexture", "More Names", "Nothing Either");
        var r = g.Scan();
        var f = Kind(r, "empty-mod");
        c.That(f.Select(x => x.Mods[0]).Order().SequenceEqual(["Nothing", "Nothing Either"]), "only the mods with nothing in them are empty (a name list counts)", All_(r));
    }

    static void Requirements(Checks c)
    {
        using var g = new Fake();
        g.Mod("Base A", [Int(FoodStore, "floors", 1)]);
        g.Mod("Off B", [Int(FoodStore, "floors", 1)]);
        g.Mod("Needs", [Int(Hut, "floors", 2, "Hut")], requires: ["Base A.mod", "Off B.mod", "Absent C.mod"]);
        g.Enable("Needs", "Base A");
        var r = g.Scan();
        c.That(Kind(r, "requirement-missing").Any(f => f.Mods.Contains("Absent C")), "Absent C is not installed", All_(r));
        c.That(Kind(r, "requirement-off").Any(f => f.Mods.Contains("Off B")), "Off B is turned off", All_(r));
        c.That(Kind(r, "requirement-later").Any(f => f.Mods.Contains("Base A")), "Base A loads after the mod that needs it", All_(r));
    }

    static string CodeMod(Fake g, string name, string manifest, bool dll = true)
    {
        string folder = g.Mod(name, []);
        File.WriteAllText(Path.Combine(folder, "meitou.json"), manifest);
        if (dll) File.WriteAllBytes(Path.Combine(folder, name + ".dll"), [0]);
        return folder;
    }

    static void CodeApi(Checks c)
    {
        using var g = new Fake();
        CodeMod(g, "Future", """{ "id": "future", "apiVersion": 99, "assemblies": ["Future.dll"], "entry": "F.Mod" }""");
        g.Enable("Future");
        var r = g.Scan();
        c.That(Kind(r, "code-refused").Count == 1 && Kind(r, "code-refused")[0].Text.Contains("API 99"), "API 99 is refused", All_(r));
    }

    static void CodeGameVersion(Checks c)
    {
        using var g = new Fake();
        CodeMod(g, "TimeLightSwordSparksShaders",
            """{ "id": "timelight", "apiVersion": 4, "assemblies": ["TimeLightSwordSparksShaders.dll"], "entry": "T.Mod", "gameVersion": ">=0.28.0 <0.30.0" }""");
        g.Enable("TimeLightSwordSparksShaders");
        var r = g.Scan("0.33.0");
        var f = Kind(r, "code-version");
        c.That(f.Count == 1 && f[0].Text.Contains("0.33.0") && f[0].Importance == Importance.Critical, "refused on 0.33.0", All_(r));
        c.That(Kind(g.Scan("0.29.1"), "code-version").Count == 0, "accepted on 0.29.1");
    }

    static void CodeDll(Checks c)
    {
        using var g = new Fake();
        CodeMod(g, "NoDll", """{ "id": "nodll", "apiVersion": 9, "assemblies": ["NoDll.dll"], "entry": "N.Mod" }""", dll: false);
        g.Enable("NoDll");
        var r = g.Scan();
        c.That(Kind(r, "code-dll-missing").Count == 1, "the missing DLL is reported", All_(r));
    }

    static void BuiltIn(Checks c)
    {
        using var g = new Fake();
        g.Mod("Copper drill", [Int(Hut, "floors", 2, "Hut")]);
        g.Enable("Copper drill");
        var r = g.Scan();
        c.That(Kind(r, "built-in").Count == 1, "Copper drill is built into MeitouClient", All_(r));
    }

    static void Plugin(Checks c)
    {
        using var g = new Fake();
        string folder = g.Mod("Plugin Mod", [Int(Hut, "floors", 2, "Hut")]);
        File.WriteAllText(Path.Combine(folder, "RE_Kenshi.json"), """{ "Plugins": ["PluginMod.dll"] }""");
        string ok = g.Mod("Both Ways", [Int(FoodStore, "floors", 2)]);
        File.WriteAllText(Path.Combine(ok, "RE_Kenshi.json"), """{ "Plugins": ["Both.dll"], "MeitouCompatibleMod": true }""");
        g.Enable("Plugin Mod", "Both Ways");
        var r = g.Scan();
        c.That(Kind(r, "plugin").Count == 1 && Kind(r, "plugin")[0].Mods[0] == "Plugin Mod", "the plugin mod can't work", All_(r));
        c.That(Kind(r, "plugin-compatible").Count == 1, "the one that says it works anyway is only a notice", All_(r));
    }

    static void Assets(Checks c)
    {
        using var g = new Fake();
        string folder = g.Mod("Models", [Record(Hut, "Hut", FcsRecordType.Building, r =>
        {
            r.Filenames["mesh"] = @".\mods\Models\hut.mesh";
            r.Filenames["icon"] = @".\mods\Models\icons\hut.png";
            r.Filenames["physics file"] = @".\mods\Other Mod\hut.xml";
        })]);
        File.WriteAllBytes(Path.Combine(folder, "hut.mesh"), [0]);
        g.Enable("Models");
        var r = g.Scan();
        var f = Kind(r, "missing-files");
        c.That(f.Count == 1 && f[0].Count == 2, "two of the three files are missing", f.FirstOrDefault()?.Field ?? All_(r));
        c.That(f.Count == 1 && f[0].Items is { Count: 2 } files && files.Any(i => i.File!.EndsWith("hut.png", StringComparison.Ordinal))
            && files.Any(i => i.Note!.Contains("\"Other Mod\", which is not installed")) && f[0].Tally!.Any(t => t.What == "the mod \"Other Mod\" (not installed)"),
            "says which mod holds a file and which file is gone, counted per place", string.Join(" | ", f.FirstOrDefault()?.Tally?.Select(t => $"{t.What}: {t.Count}") ?? []));
    }

    static void TwoCopies(Checks c)
    {
        using var g = new Fake();
        g.Mod("Twin", [Int(FoodStore, "floors", 1)], workshopId: "111");
        g.Mod("Twin", [Int(FoodStore, "floors", 1)]);
        g.Enable("Twin");
        var r = g.Scan();
        var f = Kind(r, "two-copies");
        c.That(f.Count == 1 && f[0].Text.Contains("mods/Twin/") && f[0].Text.Contains("Workshop item 111"), "the local copy is used, the Workshop one ignored",
            f.FirstOrDefault()?.Text ?? All_(r));
    }

    static void SameFileTwice(Checks c)
    {
        using var g = new Fake();
        g.Mod("Original", [Int(FoodStore, "floors", 1)]);
        File.Copy(Path.Combine(g.Mods, "Original", "Original.mod"), Path.Combine(Directory.CreateDirectory(Path.Combine(g.Mods, "Copy")).FullName, "Copy.mod"));
        g.Enable("Original", "Copy");
        var r = g.Scan();
        c.That(Kind(r, "same-file-twice").Count == 1, "the same file under two names", All_(r));
    }

    static void DescribedNeed(Checks c)
    {
        using var g = new Fake();
        CodeMod(g, "Rotation", """{ "id": "rotation", "apiVersion": 2, "assemblies": ["Rotation.dll"], "entry": "R.Mod" }""");
        File.WriteAllText(Path.Combine(g.Mods, "Rotation", "workshop_description.txt"),
            "This port contains no music: the songs stay in the original mod "
            + "[url=https://steamcommunity.com/sharedfiles/filedetails/?id=1000000001]Vanilla Style Music Expanded[/url], which you need.");
        g.Enable("Rotation");
        var r = g.Scan();
        var f = Kind(r, "described-need");
        c.That(f.Count == 1 && f[0].Title.Contains("\"Vanilla Style Music Expanded\"") && f[0].Category == Category.Notice, "the needed music pack is named",
            All_(r));

        g.Mod("Vanilla Style Music Expanded", [], workshopId: "1000000001");
        g.Enable("Vanilla Style Music Expanded", "Rotation");
        c.That(Kind(g.Scan(), "described-need").Count == 0, "no hint once the pack is enabled");
    }

    static void Log(Checks c)
    {
        using var g = new Fake();
        CodeMod(g, "Rotation", """{ "id": "vsme.rotation", "apiVersion": 2, "assemblies": ["Rotation.dll"], "entry": "R.Mod" }""");
        string log = Path.Combine(g.Library, "log.txt");
        File.WriteAllLines(log,
        [
            "world     loading",
            "mod       vsme.rotation: \"Vanilla Style Music Expanded\" is not enabled: it holds the songs this mod plays.",
            "mod       vsme.rotation: ready",
            "mod       Elsewhere: not loaded: built for Meitou >=0.28.0 <0.30.0; this is 0.34.0",
        ]);
        g.Enable("Rotation");
        var r = g.Scan(log: log);
        c.That(Kind(r, "log-said").Count == 1 && Kind(r, "log-said")[0].Mods[0] == "Rotation", "the mod's own message, under its name", All_(r));
        c.That(Kind(r, "log-refused").Count == 0, "a mod not in the list is left out");
    }
}
