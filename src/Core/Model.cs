using System.Text.Json.Serialization;

namespace DrFeelgood.Core;

/// <summary>
/// What a finding is. The first group are the ways mods overlap in the game data, the last group are problems one mod has on its own.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<Category>))]
public enum Category
{
    /// <summary>A mod will not load, or loads but cannot work as meant (a missing file, a missing requirement, a refused code mod).</summary>
    CantLoad,
    /// <summary>Two or more mods set the same field of the same record to different values; the last one in the load order wins.</summary>
    RealConflict,
    /// <summary>Mods disagree about one entry of a list (one removes or edits what another adds or edits).</summary>
    ListConflict,
    /// <summary>One mod deletes a record another mod changes.</summary>
    DeletedAndEdited,
    /// <summary>A later mod states a record whole and so puts back values earlier mods had changed.</summary>
    ReplacedWhole,
    /// <summary>Several mods set the same value: harmless.</summary>
    SameValue,
    /// <summary>An overlap the later mod means to make: it names the overridden mods as its requirements (a patch for them).</summary>
    Expected,
    /// <summary>Something worth a look that is not certain to be a problem (a hint from a description, the game's own log).</summary>
    Notice,
    /// <summary>
    /// A code mod changes the same field of many records over another mod's values when the game starts: what that code mod is made to do (one
    /// finding per code mod, other mod and field, with the records listed).
    /// </summary>
    CodeChanges,
}

/// <summary>
/// How much a finding matters to the game, so the unimportant ones can be hidden.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<Importance>))]
public enum Importance
{
    /// <summary>The mod will not work, or a part of it will not.</summary>
    Critical,
    /// <summary>Changes how the game plays: rules, switches, lists, placed parts, records that exist or not.</summary>
    Gameplay,
    /// <summary>Changes numbers: costs, rates, sizes, damage, limits.</summary>
    Balance,
    /// <summary>Changes only looks or text: names, descriptions, icons, models, colours, sounds, sort order.</summary>
    Cosmetic,
}

/// <summary>
/// One mod's value in a finding, in load order.
/// </summary>
/// <param name="Mod">The mod's name (its <c>.mod</c> file without the extension).</param>
/// <param name="Order">Its place in the load order (1 = first mod).</param>
/// <param name="Value">What it sets, as text ("removed", "(not set)" and so on for the special cases).</param>
public sealed record ModValue(string Mod, int Order, string Value);

/// <summary>
/// One thing the scan found.
/// </summary>
public sealed class Finding
{
    /// <summary>A stable id within one scan (kind and subject), for links in the report.</summary>
    public string Id { get; set; } = "";
    /// <summary>What it is.</summary>
    public Category Category { get; set; }
    /// <summary>For <see cref="Category.Expected"/>: the category it would have had.</summary>
    public Category? WouldBe { get; set; }
    /// <summary>How much it matters.</summary>
    public Importance Importance { get; set; }
    /// <summary>The check or conflict kind, as a short code (<c>missing-mod</c>, <c>field</c>, <c>list-entry</c>...).</summary>
    public string Kind { get; set; } = "";
    /// <summary>A short title.</summary>
    public string Title { get; set; } = "";
    /// <summary>The plain explanation, one or two sentences.</summary>
    public string Text { get; set; } = "";
    /// <summary>What the player can do about it; empty when nothing is needed.</summary>
    public string Advice { get; set; } = "";
    /// <summary>The mods involved, in load order.</summary>
    public List<string> Mods { get; set; } = [];
    /// <summary>The record's string id, when about a record.</summary>
    public string? Record { get; set; }
    /// <summary>The record's name.</summary>
    public string? RecordName { get; set; }
    /// <summary>The record's type, in words.</summary>
    public string? RecordType { get; set; }
    /// <summary>The field, list entry or part, in words.</summary>
    public string? Field { get; set; }
    /// <summary>The original game's value, when there is one.</summary>
    public string? BaseValue { get; set; }
    /// <summary>Each mod's value, in load order.</summary>
    public List<ModValue> Values { get; set; } = [];
    /// <summary>The mod whose value the game uses (the last in the load order), when values differ.</summary>
    public string? Winner { get; set; }
    /// <summary>The mods whose values are not used.</summary>
    public List<string> Overridden { get; set; } = [];
    /// <summary>For a finding that groups several fields: how many.</summary>
    public int Count { get; set; } = 1;
    /// <summary>For an expected finding: why the overlap is meant.</summary>
    public string? Reason { get; set; }
    /// <summary>
    /// For a group (<see cref="Grouping"/>): how many findings it stands for (they are its <see cref="Items"/>); 0 for a single finding. The
    /// summary counts a group as this many.
    /// </summary>
    public int Grouped { get; set; }
    /// <summary>The records of a group, or the files of a missing-files finding: the list behind its count.</summary>
    public List<Item>? Items { get; set; }
    /// <summary>For a missing-files finding: how many files point at each other mod or folder, most first.</summary>
    public List<Tally>? Tally { get; set; }
    /// <summary>For an expected overlap: each field with every mod's value (the patch's or owner's, and what it overrides).</summary>
    public List<FieldValues>? Fields { get; set; }
    /// <summary>
    /// For a missing-files finding: true when its files are mostly stand-ins for mods that are not there (<see cref="Grouping.StandIns"/>), so
    /// no action is needed; null otherwise.
    /// </summary>
    public bool? StandIn { get; set; }
    /// <summary>
    /// For a field or list conflict: the installed mod(s) the load-order rules know as a patch for every mod of the card (<see cref="Grouping.MarkPatches"/>);
    /// null when none. Only said on the card: the finding is not hidden.
    /// </summary>
    public string? Patch { get; set; }
}

/// <summary>
/// One entry of a finding's list: a record of a group (its field and each mod's value), or a missing file.
/// </summary>
public sealed class Item
{
    /// <summary>The record's string id.</summary>
    public string? Record { get; set; }
    /// <summary>The record's name.</summary>
    public string? Name { get; set; }
    /// <summary>The record's type, in words.</summary>
    public string? Type { get; set; }
    /// <summary>The field, or fields with their values; for a missing file, the field that names it.</summary>
    public string? Field { get; set; }
    /// <summary>For a missing file: the file as the mod names it.</summary>
    public string? File { get; set; }
    /// <summary>Each mod's value, in load order.</summary>
    public List<ModValue>? Values { get; set; }
    /// <summary>The original game's value, when there is one.</summary>
    public string? BaseValue { get; set; }
    /// <summary>How much this entry matters (the group's importance is the highest of its entries').</summary>
    public Importance? Importance { get; set; }
    /// <summary>A note: why it is meant, that the record is an old copy, why the file is missing.</summary>
    public string? Note { get; set; }
    /// <summary>For an expected overlap on several fields: each field with every mod's value (see <see cref="Finding.Fields"/>).</summary>
    public List<FieldValues>? Fields { get; set; }
}

/// <summary>One field of a record with each mod's value in load order and the original game's value.</summary>
public sealed record FieldValues(string Field, List<ModValue> Values, string? Base);

/// <summary>
/// A count under a heading (files per other mod or folder).
/// </summary>
public sealed record Tally(string What, int Count);

/// <summary>
/// Where a mod was found.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter<ModOrigin>))]
public enum ModOrigin
{
    /// <summary>Not found on disk.</summary>
    Missing,
    /// <summary>A Steam Workshop item (<c>steamapps/workshop/content/233860/&lt;id&gt;</c>).</summary>
    Workshop,
    /// <summary>The Kenshi folder's <c>mods/&lt;name&gt;/</c>.</summary>
    Local,
}

/// <summary>
/// One enabled mod as the scan saw it.
/// </summary>
public sealed class ScannedMod
{
    /// <summary>Its place in the load order, from 1.</summary>
    public int Order { get; set; }
    /// <summary>Its name: the <c>.mod</c> file without the extension, as <c>mods.cfg</c> names it.</summary>
    public string Name { get; set; } = "";
    /// <summary>Its Workshop title, when the folder says (else empty).</summary>
    public string Title { get; set; } = "";
    /// <summary>Where it was found.</summary>
    public ModOrigin Origin { get; set; }
    /// <summary>The Workshop item id, when it is one.</summary>
    public string? WorkshopId { get; set; }
    /// <summary>The <c>.mod</c> file's full path (empty when missing).</summary>
    public string Path { get; set; } = "";
    /// <summary>The <c>.mod</c> file's size in bytes (-1 when missing).</summary>
    public long Size { get; set; } = -1;
    /// <summary>The <c>.mod</c> file's last write time (UTC ticks; 0 when missing).</summary>
    public long Modified { get; set; }
    /// <summary>Whether its folder has <c>meitou.json</c> (a MeitouClient code mod).</summary>
    public bool IsCode { get; set; }
    /// <summary>Whether it carries RE_Kenshi plugin DLLs.</summary>
    public bool IsPlugin { get; set; }
    /// <summary>Records in its <c>.mod</c> file.</summary>
    public int Records { get; set; }
    /// <summary>The <c>.mod</c> header's required mods.</summary>
    public List<string> Requires { get; set; } = [];
    /// <summary>The <c>.mod</c> header's optional (referenced) mods.</summary>
    public List<string> References { get; set; } = [];
    /// <summary>Whether it loads (false when a can't-load finding says it does not at all).</summary>
    public bool Loads { get; set; } = true;
    /// <summary>What its file holds: records it makes (its own ids), edits (only the changed fields), full copies of records made elsewhere, deletions.</summary>
    public int Made { get; set; }
    public int Edits { get; set; }
    public int Copies { get; set; }
    public int Deletes { get; set; }
    /// <summary>Its records by type, in words.</summary>
    public Dictionary<string, int>? Types { get; set; }
}

/// <summary>
/// The whole result of a scan, as written to the cache and the JSON report.
/// </summary>
public sealed class ScanResult
{
    /// <summary>The report format, raised when it changes.</summary>
    public int Format { get; set; } = 5;
    /// <summary>The scanner's version.</summary>
    public string Scanner { get; set; } = Scan.Version;
    /// <summary>When the scan finished (UTC, ISO 8601).</summary>
    public string Finished { get; set; } = "";
    /// <summary>How long it took, in seconds.</summary>
    public double Seconds { get; set; }
    /// <summary>The Kenshi folder.</summary>
    public string Game { get; set; } = "";
    /// <summary>The <c>mods.cfg</c> read.</summary>
    public string ModsCfg { get; set; } = "";
    /// <summary>The MeitouClient version code mods were checked against (empty when unknown).</summary>
    public string MeitouVersion { get; set; } = "";
    /// <summary>What the scan was made from: the load order with each <c>.mod</c> file's size and time (<see cref="LoadOrderStamp"/>).</summary>
    public string Stamp { get; set; } = "";
    /// <summary>Whether the scan was cut short by Cancel (then it holds what was found so far).</summary>
    public bool Cancelled { get; set; }
    /// <summary>The enabled mods, in load order.</summary>
    public List<ScannedMod> Mods { get; set; } = [];
    /// <summary>Everything found, most important first.</summary>
    public List<Finding> Findings { get; set; } = [];
    /// <summary>What this scan could not see (shown in the report and the game page).</summary>
    public List<string> Limits { get; set; } = [];
    /// <summary>Records read, changes compared and similar counts, for the curious.</summary>
    public Dictionary<string, long> Stats { get; set; } = [];
    /// <summary>The load-order suggestions (format 3 and later; null in older results and cancelled scans).</summary>
    public OrderAdvice? LoadOrder { get; set; }
    /// <summary>
    /// The plain-language summary (format 4 and later), worked out from the findings above when the report is written (<see cref="PlainSummary"/>);
    /// in the cache it is only informative: it is worked out again from the findings whenever it is shown.
    /// </summary>
    public PlainSummary? Summary { get; set; }
}
