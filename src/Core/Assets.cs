namespace DrFeelgood.Core;

/// <summary>
/// Whether the files a mod's records name (models, textures, icons, collision and other <c>filename</c> fields) exist where the game looks:
/// the path as written from the Kenshi folder, <c>.\mods\&lt;name&gt;\...</c> in that mod's folder (Workshop or local), else the bare file name
/// anywhere in the game's data or an enabled mod's folder (MeitouClient's fallback, docs/formats/overview.md).
/// </summary>
public sealed class Assets
{
    readonly string _root;
    readonly Func<string, string?> _folderOf;
    readonly HashSet<string> _names = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Files indexed.</summary>
    public int Indexed => _names.Count;

    /// <param name="root">The Kenshi folder.</param>
    /// <param name="folders">The folders whose files the game can find by bare name: the install's <c>data</c> and each enabled mod's folder.</param>
    /// <param name="folderOf">The folder of an installed mod by name (null: not installed).</param>
    public Assets(string root, IEnumerable<string> folders, Func<string, string?> folderOf, CancellationToken cancel)
    {
        _root = root;
        _folderOf = folderOf;
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var folder in folders.Distinct())
        {
            if (!Directory.Exists(folder)) continue;
            foreach (var file in Directory.EnumerateFiles(folder, "*", options))
            {
                _names.Add(Path.GetFileName(file));
                if ((_names.Count & 4095) == 0) cancel.ThrowIfCancellationRequested();
            }
        }
    }

    /// <summary>
    /// Why the file <paramref name="value"/> names cannot be found; null when it is found (or is not a file path).
    /// </summary>
    /// <param name="enabled">Whether a mod of the given name is enabled.</param>
    public string? Missing(string value, Func<string, bool> enabled)
    {
        string path = value.Trim().Replace('\\', '/');
        if (path.Length == 0 || path.EndsWith('/')) return null;
        string name = Path.GetFileName(path);
        if (!Path.HasExtension(name)) return null;

        while (path.StartsWith("./", StringComparison.Ordinal)) path = path[2..];

        if (path.StartsWith("mods/", StringComparison.OrdinalIgnoreCase))
        {
            int slash = path.IndexOf('/', 5);
            if (slash > 5)
            {
                string mod = path[5..slash];
                string? folder = _folderOf(mod);
                if (folder is not null && File.Exists(Path.Combine(folder, path[(slash + 1)..]))) return null;
                if (_names.Contains(name)) return null;
                if (folder is null) return $"it is in the mod \"{mod}\", which is not installed";
                if (!enabled(mod)) return $"it is in the mod \"{mod}\", which is turned off";
                return "the file is not in that mod's folder";
            }
        }

        if (File.Exists(Path.Combine(_root, path)) || _names.Contains(name)) return null;
        return "no such file in the game or any enabled mod";
    }
}
