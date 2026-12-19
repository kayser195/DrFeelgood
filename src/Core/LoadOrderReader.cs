using System.Security.Cryptography;
using System.Text;
using Meitou.Content;

namespace DrFeelgood.Core;

/// <summary>
/// One line of <c>mods.cfg</c> as the game reads it.
/// </summary>
/// <param name="Line">The line number, from 1.</param>
/// <param name="Text">The line as written.</param>
/// <param name="Name">The mod it names (without <c>.mod</c>), or null when the game skips the line.</param>
public sealed record CfgLine(int Line, string Text, string? Name);

/// <summary>
/// Every place a mod name was found on disk (the game takes one of them; the others are ignored copies).
/// </summary>
/// <param name="Name">The mod name.</param>
/// <param name="Path">The <c>.mod</c> file.</param>
/// <param name="Origin">Workshop or local.</param>
public sealed record ModCopy(string Name, string Path, ModOrigin Origin);

/// <summary>
/// The load order read from <c>mods.cfg</c> and the mods on disk, with MeitouClient's own rules (<see cref="ModList"/>): read-only.
/// </summary>
public sealed class LoadOrderReader
{
    /// <summary>The install.</summary>
    public GameInstall Install { get; }

    /// <summary>The <c>mods.cfg</c> path.</summary>
    public string ModsCfg { get; }

    /// <summary>Every line of <c>mods.cfg</c>.</summary>
    public List<CfgLine> Lines { get; } = [];

    /// <summary>The mods the game takes, by name (<see cref="ModList.Discover(GameInstall)"/>).</summary>
    public Dictionary<string, ModInfo> OnDisk { get; }

    /// <summary>Every copy of each mod name on disk, the one the game takes last (local beats Workshop, a later Workshop folder an earlier one).</summary>
    public Dictionary<string, List<ModCopy>> Copies { get; } = new(StringComparer.Ordinal);

    /// <summary>The enabled mod names in load order, each once (a repeated name is skipped, as the game does).</summary>
    public List<string> Enabled { get; } = [];

    /// <summary>
    /// Reads <paramref name="modsCfg"/> (default: the install's <c>data/mods.cfg</c>) and the mod folders of <paramref name="install"/>.
    /// </summary>
    public LoadOrderReader(GameInstall install, string? modsCfg = null, IReadOnlyList<string>? order = null)
    {
        Install = install;
        ModsCfg = modsCfg ?? Path.Combine(install.DataDirectory, "mods.cfg");
        OnDisk = ModList.Discover(install).ToDictionary(m => m.Name, StringComparer.Ordinal);
        FindCopies();

        if (order is not null)
        {
            // A load order to check (the suggested one): read from memory, mods.cfg is not read.
            for (int i = 0; i < order.Count; i++)
            {
                Lines.Add(new CfgLine(i + 1, order[i] + ".mod", order[i]));
                if (!Enabled.Contains(order[i], StringComparer.Ordinal)) Enabled.Add(order[i]);
            }
            return;
        }
        if (!File.Exists(ModsCfg)) return;

        var lines = ModList.ReadLines(ModsCfg);
        for (int i = 0; i < lines.Count; i++)
        {
            string? name = ModList.ParseModsCfg([lines[i]]).FirstOrDefault();
            Lines.Add(new CfgLine(i + 1, lines[i], name));
            if (name is not null && !Enabled.Contains(name, StringComparer.Ordinal)) Enabled.Add(name);
        }
    }

    /// <summary>
    /// Every <c>.mod</c> a mod folder offers, as <see cref="ModList.Discover(GameInstall)"/> walks them, keeping all copies of a name.
    /// </summary>
    void FindCopies()
    {
        if (Install.WorkshopDirectory is { } workshop)
        {
            foreach (var item in Directory.EnumerateDirectories(workshop).Order(StringComparer.Ordinal))
            {
                var file = Directory.EnumerateFiles(item).Where(f => Path.GetExtension(f) == ".mod").Order(StringComparer.Ordinal).FirstOrDefault();
                if (file is not null) Add(new ModCopy(Path.GetFileNameWithoutExtension(file), file, ModOrigin.Workshop));
            }
        }

        if (Directory.Exists(Install.ModsDirectory))
        {
            foreach (var folder in Directory.EnumerateDirectories(Install.ModsDirectory).Order(StringComparer.Ordinal))
            {
                var file = Path.Combine(folder, Path.GetFileName(folder) + ".mod");
                if (File.Exists(file)) Add(new ModCopy(Path.GetFileName(folder), file, ModOrigin.Local));
            }
        }
    }

    void Add(ModCopy copy)
    {
        if (!Copies.TryGetValue(copy.Name, out var list)) Copies[copy.Name] = list = [];
        list.Add(copy);
    }

    /// <summary>
    /// The Workshop item id of a mod folder, or null for a local mod.
    /// </summary>
    public static string? WorkshopId(ModInfo mod) =>
        mod.Source == ModSource.Workshop ? Path.GetFileName(mod.Folder) : null;

    /// <summary>
    /// What a scan is made from, as one hash: each enabled mod in order with its <c>.mod</c> file's path, size and time, and its
    /// <c>meitou.json</c>'s. A different stamp means the mod list, the load order or a mod file changed since.
    /// </summary>
    public string Stamp()
    {
        var text = new StringBuilder();
        foreach (var name in Enabled)
        {
            text.Append(name).Append('|');
            if (OnDisk.TryGetValue(name, out var mod))
            {
                text.Append(mod.Path).Append('|').Append(FileStamp(mod.Path)).Append('|').Append(FileStamp(mod.CodeManifestPath));
            }
            text.Append('\n');
        }
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text.ToString())))[..16];
    }

    /// <summary>
    /// A file's size and last write time, or <c>-</c> when there is none.
    /// </summary>
    static string FileStamp(string path)
    {
        var info = new FileInfo(path);
        return info.Exists ? $"{info.Length}:{info.LastWriteTimeUtc.Ticks}" : "-";
    }
}
