using Meitou.Modding;

namespace DrFeelgood;

/// <summary>
/// Dr. Feelgood: Mod Conflict analyzer. Adds a page to Mod Settings with a "Scan my mods" button; a scan runs only when pressed, in the
/// background, and only reads (mods.cfg, the mod folders, the original game data and this session's merged data); it writes its report to its
/// own folder (<see cref="ScanRunner.Folder"/>). No data phase, no systems, no Harmony: the mod changes nothing in the game.
/// </summary>
public sealed class DrFeelgoodMod : IMod
{
    /// <summary>
    /// The page, the cached summary (read from the last report, no scan) and the notice when a scan ends.
    /// </summary>
    public void Initialize(ModContext context)
    {
        var runner = new ScanRunner(context.Data, context.Folder, context.Log);
        context.AddSettings(new Page(runner));
        runner.LoadCache();
        context.Log($"ready: press \"Scan my mods\" in Mod Settings; reports go to {runner.Folder}");

        long notedAt = 0;
        context.AddFrame(frame =>
        {
            if (runner.Notice is not { } notice) return;
            if (notedAt == 0) notedAt = Environment.TickCount64;
            if (!frame.TitleOpen)
            {
                frame.Notify(notice);
                runner.Notice = null;
                notedAt = 0;
            }
            else if (Environment.TickCount64 - notedAt > 60_000)
            {
                runner.Notice = null; // finished on the title screen: the page shows it; no notice minutes later in a world
                notedAt = 0;
            }
        });
    }
}
