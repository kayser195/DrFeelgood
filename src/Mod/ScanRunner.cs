using System.Diagnostics;
using System.Reflection;
using DrFeelgood.Core;
using Meitou.Content;
using Meitou.Data;
using Meitou.Modding;

namespace DrFeelgood;

/// <summary>
/// Runs a scan on a background thread when the player presses Scan (never otherwise), keeps the last result and writes the reports. Everything it
/// reads is files and the game data that no one writes after the start; it writes only its own report folder. The page reads its state every
/// frame on the interface thread: each field is replaced whole.
/// </summary>
public sealed class ScanRunner : IScanView
{
    readonly GameDatabase _live;
    readonly string _modFolder;
    readonly Action<string> _log;

    /// <summary>The folder the reports and the cache go to (outside the game's and the mods' folders, so the mod-parity hash never sees them).</summary>
    public string Folder { get; }

    /// <summary>The last result's view, or null before the first scan (and while the cache is read).</summary>
    public volatile Snapshot? Shown;

    Snapshot? IScanView.Shown => Shown;
    string IScanView.Progress => Progress;
    string? IScanView.CurrentStamp => CurrentStamp;

    /// <summary>Whether a scan runs now.</summary>
    public bool Running => _thread is { IsAlive: true };

    /// <summary>What the scan does right now, or what happened last ("" when nothing).</summary>
    public volatile string Progress = "";

    /// <summary>The stamp of the load order as it is now (<see cref="LoadOrderReader.Stamp"/>), null until worked out.</summary>
    public volatile string? CurrentStamp;

    /// <summary>A notice for the next world frame, null when none.</summary>
    public volatile string? Notice;

    Thread? _thread;
    CancellationTokenSource? _cancel;

    public ScanRunner(GameDatabase live, string modFolder, Action<string> log)
    {
        _live = live;
        _modFolder = modFolder;
        _log = log;
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        Folder = local.Length > 0 ? Path.Combine(local, "Dr Feelgood") : Path.Combine(modFolder, "reports");
    }

    /// <inheritdoc/>
    public void Say(string text) => Progress = text;

    /// <summary>The JSON report, which is also the cache the summary is shown from at the next start.</summary>
    public string Cache => Path.Combine(Folder, Report.JsonFile);

    /// <summary>The HTML report.</summary>
    public string Html => Path.Combine(Folder, Report.HtmlFile);

    /// <summary>
    /// Reads the last result from the cache and works out the current load order's stamp, on a background thread (files only, no scan).
    /// </summary>
    public void LoadCache()
    {
        var thread = new Thread(() =>
        {
            try
            {
                // A result from an older Dr Feelgood is shown in today's form (grouped); the file itself is left as it is until the next scan.
                if (Report.Read(Cache) is { } cached) Shown = new Snapshot(Report.Upgrade(cached));
                CurrentStamp = Stamp();
            }
            catch (Exception e)
            {
                _log("could not read the last scan: " + e.Message);
            }
        }) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Dr Feelgood cache" };
        thread.Start();
    }

    /// <summary>
    /// Starts a scan, unless one runs. Called from the Scan button on the interface thread; returns at once.
    /// </summary>
    public void Start()
    {
        if (Running) return;

        _cancel = new CancellationTokenSource();
        var cancel = _cancel.Token;
        Progress = "Starting...";
        _thread = new Thread(() => Work(cancel)) { IsBackground = true, Priority = ThreadPriority.BelowNormal, Name = "Dr Feelgood scan" };
        _thread.Start();
    }

    /// <summary>Asks the running scan to stop at its next step.</summary>
    public void Cancel()
    {
        if (!Running) return;
        Progress = "Cancelling...";
        _cancel?.Cancel();
    }

    /// <summary>Opens the HTML report in the system's browser; false when there is none or it could not be opened.</summary>
    public bool Open()
    {
        if (!File.Exists(Html)) return false;
        try
        {
            using var process = Process.Start(new ProcessStartInfo(Html) { UseShellExecute = true });
            return true;
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or PlatformNotSupportedException)
        {
            _log("could not open the report: " + e.Message);
            return false;
        }
    }

    /// <summary>The scan itself, on its thread.</summary>
    void Work(CancellationToken cancel)
    {
        try
        {
            string root = GameRoot() ?? throw new DirectoryNotFoundException("the Kenshi folder was not found");
            var clock = Stopwatch.StartNew();
            string rules = RulesFile();
            var result = Scan.Run(new ScanOptions
            {
                RulesFile = rules,
                GameRoot = root,
                ModsCfg = ModList.ModsCfgOverride,
                MeitouVersion = GameVersion(),
                LogFile = GameLog(),
                Live = _live,
                Progress = text => Progress = text + $" ({clock.Elapsed.TotalSeconds:0} s)",
                Cancel = cancel,
            });

            if (result.Cancelled)
            {
                Progress = "Cancelled. The last complete result (if any) is still shown.";
                return;
            }

            Progress = "Writing the report...";
            string html = Report.Write(result, Folder);
            var shown = new Snapshot(result);
            Shown = shown;
            CurrentStamp = result.Stamp;
            Progress = $"Done in {result.Seconds:0.0} s.";
            _log("scan finished: " + Report.Summary(result).ReplaceLineEndings(" "));
            _log("report written to " + html);
            Notice = $"{shown.Notice} Report folder: {Folder}";
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            Progress = "The scan failed: " + e.Message;
            _log("scan failed: " + e);
        }
    }

    /// <summary>
    /// The player's load-order rules, <c>rules.json</c> in the report folder. When there is none, an empty one is made (it holds no rule) with
    /// <c>rules.example.json</c> beside it to copy from; both are this mod's own files. Read at every scan.
    /// </summary>
    string RulesFile()
    {
        string path = Path.Combine(Folder, "rules.json");
        try
        {
            if (!File.Exists(path))
            {
                Directory.CreateDirectory(Folder);
                File.WriteAllText(path, Ordering.EmptyRules);
                File.WriteAllText(Path.Combine(Folder, "rules.example.json"), Ordering.ExampleRules);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            _log("could not make rules.json: " + e.Message);
        }
        return path;
    }

    /// <summary>
    /// The Kenshi folder: found as the game finds it, else from this mod's own folder when it sits in <c>&lt;Kenshi&gt;/mods/</c>.
    /// </summary>
    string? GameRoot()
    {
        if (GameInstall.Locate() is { } install) return install.Root;
        var parent = Directory.GetParent(_modFolder);
        return parent is { Name: "mods" } && parent.Parent is { } root && GameInstall.IsValid(root.FullName) ? root.FullName : null;
    }

    /// <summary>The running MeitouClient's release (its build's Git tag), or null for an untagged build.</summary>
    static string? GameVersion()
    {
        string? tag = typeof(ModContext).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "GitTag")?.Value;
        return tag is { Length: > 1 } && tag[0] == 'v' ? tag[1..] : null;
    }

    /// <summary>The running game's log (code mods' own messages are read from it), or null.</summary>
    static string? GameLog()
    {
        string log = Path.Combine(AppContext.BaseDirectory, "log.txt");
        return File.Exists(log) ? log : null;
    }

    long _stampedAt;

    /// <summary>
    /// Works the current stamp out again on a background thread, at most every 10 s (the page asks while it is shown), so a mod list or a mod
    /// file that changed since the scan marks the result out of date.
    /// </summary>
    public void RefreshStamp()
    {
        long now = Environment.TickCount64;
        if (Running || now - Interlocked.Read(ref _stampedAt) < 10_000) return;
        Interlocked.Exchange(ref _stampedAt, now);
        ThreadPool.QueueUserWorkItem(_ =>
        {
            try
            {
                CurrentStamp = Stamp();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        });
    }

    /// <summary>The current load order's stamp, or null when the Kenshi folder is not found.</summary>
    string? Stamp() => GameRoot() is { } root ? new LoadOrderReader(GameInstall.Open(root), ModList.ModsCfgOverride).Stamp() : null;
}
