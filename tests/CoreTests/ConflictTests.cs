using DrFeelgood.Core;
using Meitou.Data.Fcs;
using static CoreTests.Fake;

namespace CoreTests;

/// <summary>
/// The five conflict kinds, same-value overlaps, the by-design group, ordering and importance, each on a made-up install.
/// </summary>
static class ConflictTests
{
    public static readonly (string Name, Action<Checks> Run)[] All =
    [
        ("1 real conflict: two mods set one field differently, the later wins", RealConflict),
        ("1 real conflict: the load order decides the winner", Ordering),
        ("1 real conflict: three mods change max slope (BBS, Slopeless, Unofficial Patches style)", MaxSlope),
        ("1 real conflict: a later mod puts the original value back", PutsBack),
        ("2 same value: two mods set the same value", SameValue),
        ("2 an earlier mod restating the original value is no conflict", EarlierRestate),
        ("3 list conflict: one mod adds an entry, a later one removes it", ListAddRemove),
        ("3 list conflict: two mods give one entry different values", ListEdit),
        ("3 list: different entries of one list do not conflict", ListDifferentEntries),
        ("4 deleted and edited: the deletion loads last", DeletedLast),
        ("4 deleted and edited: an edit after the deletion makes the record again", EditedAfterDelete),
        ("5 replaced whole: a later full copy wipes earlier changes", ReplacedWhole),
        ("expected: a patch that names the mod it overrides", ExpectedDeclared),
        ("expected: a patch named after the mod it overrides", ExpectedNamed),
        ("expected: the mod that made a record wins over an older copy", ExpectedOwner),
        ("not expected: a copy-holder that needs the owner but loads before it", OwnerWrongOrder),
        ("importance: names and texts are cosmetic, switches gameplay, numbers balance", Importance_),
        ("plain words: names, field and values in the sentence", Wording),
        ("only records of two or more mods are compared", SingleMod),
    ];

    static List<Finding> Of(ScanResult r, Category c) => [.. r.Findings.Where(f => f.Category == c)];

    static void RealConflict(Checks c)
    {
        using var g = new Fake();
        g.Mod("Mod A", [Int(FoodStore, "storage size width", 4)]);
        g.Mod("Mod B", [Int(FoodStore, "storage size width", 8)]);
        g.Enable("Mod A", "Mod B");
        var r = g.Scan();
        var f = Of(r, Category.RealConflict);
        c.That(f.Count == 1, "one real conflict", $"{f.Count}: {string.Join(" | ", r.Findings.Select(x => x.Title))}");
        if (f.Count != 1) return;
        c.That(f[0].Winner == "Mod B" && f[0].Overridden.SequenceEqual(["Mod A"]), "B wins, A is overridden", $"{f[0].Winner} over {string.Join(",", f[0].Overridden)}");
        c.That(f[0].Values.Select(v => v.Value).SequenceEqual(["4", "8"]) && f[0].BaseValue == "18", "every mod's value and the original", string.Join(",", f[0].Values));
        c.That(f[0].Importance == Importance.Balance, "a number is balance", f[0].Importance.ToString());
    }

    static void Ordering(Checks c)
    {
        using var g = new Fake();
        g.Mod("Mod A", [Int(FoodStore, "storage size width", 4)]);
        g.Mod("Mod B", [Int(FoodStore, "storage size width", 8)]);
        g.Enable("Mod B", "Mod A");
        var f = Of(g.Scan(), Category.RealConflict);
        c.That(f.Count == 1 && f[0].Winner == "Mod A" && f[0].Text.Contains("Mod A loads later, so 4 is used"), "A loads last and wins", f.FirstOrDefault()?.Text);
    }

    static void MaxSlope(Checks c)
    {
        using var g = new Fake();
        FcsRecord Slope(string id, float v) => Record(id, "x", FcsRecordType.Building, r => r.Floats["max slope"] = v);
        g.Mod("Better Building System", [Slope(FoodStore, 9999), Slope(Hut, 9999)]);
        g.Mod("Slopeless", [Slope(FoodStore, 90), Slope(Hut, 90)]);
        g.Mod("Unofficial Patches for Kenshi", [Slope(Hut, 45)]);
        g.Enable("Better Building System", "Slopeless", "Unofficial Patches for Kenshi");
        var f = Of(g.Scan(), Category.RealConflict);
        var food = f.FirstOrDefault(x => x.RecordName == "Food Store");
        var hut = f.FirstOrDefault(x => x.RecordName == "Hut");
        c.That(f.Count == 2, "one conflict per building", $"{f.Count}");
        c.That(food is { Winner: "Slopeless", Field: "max slope" } && food.Overridden.SequenceEqual(["Better Building System"]), "Food Store: Slopeless over BBS",
            food?.Text);
        c.That(hut is { Winner: "Unofficial Patches for Kenshi" } && hut.Overridden.SequenceEqual(["Better Building System", "Slopeless"]),
            "Hut: Unofficial Patches over both", hut?.Text);
    }

    static void PutsBack(Checks c)
    {
        using var g = new Fake();
        g.Mod("Mod A", [Int(FoodStore, "storage size width", 4)]);
        g.Mod("Mod B", [Int(FoodStore, "storage size width", 18)]);
        g.Enable("Mod A", "Mod B");
        var f = Of(g.Scan(), Category.RealConflict);
        c.That(f.Count == 1 && f[0].Kind == "puts-back" && f[0].Text.Contains("sets it back to the original value 18"), "B undoes A's change", f.FirstOrDefault()?.Text);
    }

    static void SameValue(Checks c)
    {
        using var g = new Fake();
        g.Mod("Drinkable Water", [Int(FoodStore, "storage size width", 20)]);
        g.Mod("Crunk", [Int(FoodStore, "storage size width", 20)]);
        g.Enable("Drinkable Water", "Crunk");
        var r = g.Scan();
        c.That(Of(r, Category.SameValue).Count == 1 && Of(r, Category.RealConflict).Count == 0, "a same-value overlap, no conflict",
            string.Join(" | ", r.Findings.Select(x => x.Category + " " + x.Title)));
    }

    static void EarlierRestate(Checks c)
    {
        using var g = new Fake();
        g.Mod("Mod A", [Int(FoodStore, "storage size width", 18)]);
        g.Mod("Mod B", [Int(FoodStore, "storage size width", 8)]);
        g.Enable("Mod A", "Mod B");
        var r = g.Scan();
        c.That(!r.Findings.Any(f => f.Record == FoodStore), "nothing: B's change applies", string.Join(" | ", r.Findings.Select(x => x.Title)));
    }

    static void ListAddRemove(Checks c)
    {
        using var g = new Fake();
        g.Mod("Adder", [Entry(FoodStore, "limit inventory", Rope, (0, 0, 0))]);
        g.Mod("Remover", [Entry(FoodStore, "limit inventory", Rope, null)]);
        g.Enable("Adder", "Remover");
        var f = Of(g.Scan(), Category.ListConflict);
        c.That(f.Count == 1 && f[0].Winner == "Remover" && f[0].Text.Contains("entry is gone") && f[0].Field!.Contains("Rope"), "the removal wins, by name",
            f.FirstOrDefault()?.Text);
    }

    static void ListEdit(Checks c)
    {
        using var g = new Fake();
        g.Mod("Mod A", [Entry(FoodStore, "limit inventory", Bread, (1, 0, 0))]);
        g.Mod("Mod B", [Entry(FoodStore, "limit inventory", Bread, (2, 0, 0))]);
        g.Enable("Mod A", "Mod B");
        var f = Of(g.Scan(), Category.ListConflict);
        c.That(f.Count == 1 && f[0].Winner == "Mod B" && f[0].Importance == Importance.Gameplay, "B's entry values win", f.FirstOrDefault()?.Text);
    }

    static void ListDifferentEntries(Checks c)
    {
        using var g = new Fake();
        g.Mod("Drinkable Water", [Entry(FoodStore, "limit inventory", Rope, (0, 0, 0))]);
        g.Mod("New Weapons", [Entry(FoodStore, "limit inventory", "5-other.mod", (0, 0, 0))]);
        g.Enable("Drinkable Water", "New Weapons");
        var r = g.Scan();
        c.That(!r.Findings.Any(f => f.Record == FoodStore), "two different entries merge", string.Join(" | ", r.Findings.Select(x => x.Title)));
    }

    static void DeletedLast(Checks c)
    {
        using var g = new Fake();
        g.Mod("Editor", [Int(FoodStore, "storage size width", 4)]);
        g.Mod("Deleter", [Delete(FoodStore)]);
        g.Enable("Editor", "Deleter");
        var f = Of(g.Scan(), Category.DeletedAndEdited);
        c.That(f.Count == 1 && f[0].Text.Contains("the record is gone"), "the record is gone and the edit does nothing", f.FirstOrDefault()?.Text);
    }

    static void EditedAfterDelete(Checks c)
    {
        using var g = new Fake();
        g.Mod("Deleter", [Delete(FoodStore)]);
        g.Mod("Editor", [Int(FoodStore, "storage size width", 4)]);
        g.Enable("Deleter", "Editor");
        var f = Of(g.Scan(), Category.DeletedAndEdited);
        c.That(f.Count == 1 && f[0].Text.Contains("makes it again with only its own values"), "made again from the edit alone", f.FirstOrDefault()?.Text);
    }

    static void ReplacedWhole(Checks c)
    {
        using var g = new Fake();
        g.Mod("Changer", [Int(FoodStore, "storage size width", 4)]);
        g.Mod("Full Copy", [Record(FoodStore, "Food Store", FcsRecordType.Building, r =>
        {
            r.Ints["storage size width"] = 18;
            r.Ints["storage size height"] = 18;
            r.Floats["max slope"] = 30;
        }, whole: true)]);
        g.Enable("Changer", "Full Copy");
        var r = g.Scan();
        var f = Of(r, Category.ReplacedWhole);
        c.That(f.Count == 1 && f[0].Winner == "Full Copy" && f[0].Overridden.SequenceEqual(["Changer"]) && f[0].Field == "storage size width",
            "the full copy wipes the width change", f.FirstOrDefault()?.Text ?? string.Join(" | ", r.Findings.Select(x => x.Category + " " + x.Title)));
        c.That(Of(r, Category.RealConflict).Count == 0, "not also a real conflict");
    }

    static void ExpectedDeclared(Checks c)
    {
        using var g = new Fake();
        g.Mod("Big Mod", [Int(FoodStore, "storage size width", 4)]);
        g.Mod("Compat", [Int(FoodStore, "storage size width", 8)], requires: ["Big Mod.mod"]);
        g.Enable("Big Mod", "Compat");
        var r = g.Scan();
        var f = Of(r, Category.Expected);
        c.That(f.Count == 1 && f[0].WouldBe == Category.RealConflict && Of(r, Category.RealConflict).Count == 0, "expected, not real", f.FirstOrDefault()?.Text);
    }

    static void ExpectedNamed(Checks c)
    {
        using var g = new Fake();
        g.Mod("LivingWorld", [Int(FoodStore, "storage size width", 4)]);
        g.Mod("Livingworld ally patch", [Int(FoodStore, "storage size width", 8)]);
        g.Enable("LivingWorld", "Livingworld ally patch");
        var r = g.Scan();
        c.That(Of(r, Category.Expected).Count == 1 && Of(r, Category.RealConflict).Count == 0, "a patch by name is expected",
            string.Join(" | ", r.Findings.Select(x => x.Category + " " + x.Text)));
    }

    static void ExpectedOwner(Checks c)
    {
        using var g = new Fake();
        const string armour = "7-Hiver_Expansion.mod";
        g.Mod("Animation Pack", [Record(armour, "Black Armour", FcsRecordType.Armour, r => r.Ints["class"] = 1, whole: true)]);
        g.Mod("Hiver_Expansion", [Record(armour, "Black Armour", FcsRecordType.Armour, r => r.Ints["class"] = 3, whole: true)]);
        g.Enable("Animation Pack", "Hiver_Expansion");
        var r = g.Scan();
        var f = Of(r, Category.Expected);
        c.That(f.Count == 1 && f[0].Kind == "owner-wins" && Of(r, Category.RealConflict).Count == 0, "the owner's values win over the copy",
            string.Join(" | ", r.Findings.Select(x => x.Category + " " + x.Text)));
    }

    static void OwnerWrongOrder(Checks c)
    {
        using var g = new Fake();
        const string armour = "7-Hiver_Expansion.mod";
        g.Mod("Hiver Tweaks", [Record(armour, "Black Armour", FcsRecordType.Armour, r => r.Ints["class"] = 1)], requires: ["Hiver_Expansion.mod"]);
        g.Mod("Hiver_Expansion", [Record(armour, "Black Armour", FcsRecordType.Armour, r => r.Ints["class"] = 3, whole: true)]);
        g.Enable("Hiver Tweaks", "Hiver_Expansion");
        var r = g.Scan();
        c.That(Of(r, Category.RealConflict).Count == 1, "a patch loaded before what it patches is a real conflict",
            string.Join(" | ", r.Findings.Select(x => x.Category + " " + x.Title)));
        c.That(r.Findings.Any(f => f.Kind == "requirement-later"), "and its requirement loads after it");
    }

    static void Importance_(Checks c)
    {
        c.That(Words.Of(FcsRecordType.Building, "name", "name") == Importance.Cosmetic, "a name is cosmetic");
        c.That(Words.Of(FcsRecordType.Item, "string", "description") == Importance.Cosmetic, "a description is cosmetic");
        c.That(Words.Of(FcsRecordType.Item, "int", "sort order") == Importance.Cosmetic, "sort order is cosmetic");
        c.That(Words.Of(FcsRecordType.Item, "filename", "icon") == Importance.Cosmetic, "an icon is cosmetic");
        c.That(Words.Of(FcsRecordType.Building, "bool", "is feature") == Importance.Gameplay, "a switch is gameplay");
        c.That(Words.Of(FcsRecordType.Building, "list", "limit inventory") == Importance.Gameplay, "a list is gameplay");
        c.That(Words.Of(FcsRecordType.Building, "float", "max slope") == Importance.Balance, "a number is balance");
        c.That(Words.Of(FcsRecordType.Weapon, "int", "skill category type") == Importance.Gameplay, "a type number is gameplay");
        c.That(Words.Of(FcsRecordType.Light, "float", "range") == Importance.Cosmetic, "a light is cosmetic");
    }

    static void Wording(Checks c)
    {
        using var g = new Fake();
        g.Mod("Mod A", [Int(FoodStore, "storage size width", 4)]);
        g.Mod("Mod B", [Int(FoodStore, "storage size width", 8)]);
        g.Enable("Mod A", "Mod B");
        var f = Of(g.Scan(), Category.RealConflict).Single();
        c.That(f.Text == "Mod A and Mod B both change Food Store's storage size width: Mod A sets 4, Mod B sets 8. Mod B loads later, so 8 is used.",
            "the plain sentence", f.Text);
        c.That(f.Advice.Contains("load it after Mod B"), "and what to do", f.Advice);
    }

    static void SingleMod(Checks c)
    {
        using var g = new Fake();
        g.Mod("Mod A", [Int(FoodStore, "storage size width", 4), Int(Hut, "floors", 2, "Hut")]);
        g.Enable("Mod A");
        var r = g.Scan();
        c.That(r.Findings.Count(f => f.Category != Category.CantLoad) == 0, "one mod alone has no conflicts", string.Join(" | ", r.Findings.Select(x => x.Title)));
    }
}
