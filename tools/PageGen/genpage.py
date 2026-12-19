#!/usr/bin/env python3
"""Writes src/Mod/Page.cs: the Mods page's rows. The page's value boxes draw one line and do not wrap, so every text is cut into short lines
(Lines.Max characters) shown on rows of their own; this script writes the many near-identical row properties. Run: python3 tools/PageGen/genpage.py"""
import os

STATUS, FOLDER, SUMMARY, DETAIL, LIMITS, ORDER = 12, 6, 40, 24, 8, 12
out = []
w = out.append

def rows(prefix, count, source, label_first, hint_first, subgroup, shown_first='', cap=None):
    """count rows showing source's lines: the first labelled, the rest unlabelled continuation rows."""
    sg = f', SubGroup = "{subgroup}"' if subgroup else ''
    for i in range(1, count + 1):
        label = label_first if i == 1 else ''
        hint = f', Hint = {hint_first}' if (i == 1 and hint_first) else ''
        vis = f'{prefix}{i}Shown'
        w(f'    [Setting("{label}"{hint}{sg}, VisibleWhen = nameof({vis}), MaxLength = 64)]')
        w(f'    public string {prefix}{i} {{ get => Line({source}, {i - 1}, {cap or count}); set {{ }} }}')
        cond = shown_first if (i == 1 and shown_first) else f'{source}.Count > {i - 1}'
        w(f'    public bool {vis} => {cond};')
        w('')

def browser(name, subgroup, noun, pages, none, hint, shown='HasResult'):
    w(f'    #region {subgroup}')
    w('')
    w(f'    int _{name.lower()};')
    w('')
    w(f'    IReadOnlyList<Shown> {name}Pages => {pages};')
    w(f'    Shown? {name}Page => At({name}Pages, _{name.lower()});')
    w(f'    IReadOnlyList<string> {name}Lines => {name}Page?.Lines ?? [];')
    w(f'    public bool {name}Many => HasResult && {name}Pages.Count > 1;')
    w('')
    w(f'    [Setting("Showing", Hint = "{hint}", SubGroup = "{subgroup}", VisibleWhen = nameof({shown}), MaxLength = 64)]')
    w(f'    public string {name}At {{ get => {name}Page?.Position ?? "{none}"; set {{ }} }}')
    w('')
    w(f'    [Setting("Previous {noun}", Button = "Previous", SubGroup = "{subgroup}", VisibleWhen = nameof({name}Many))]')
    w(f'    public Action {name}Previous => () => _{name.lower()} = Step({name}Pages, _{name.lower()}, -1);')
    w('')
    w(f'    [Setting("Next {noun}", Button = "Next", SubGroup = "{subgroup}", VisibleWhen = nameof({name}Many))]')
    w(f'    public Action {name}Next => () => _{name.lower()} = Step({name}Pages, _{name.lower()}, 1);')
    w('')
    rows(f'{name}Line', DETAIL, f'{name}Lines', '', None, subgroup)
    w('    #endregion')
    w('')

w('''// Written by tools/PageGen/genpage.py: change that script and run it again rather than editing this file.
using DrFeelgood.Core;
using Meitou.Modding;

namespace DrFeelgood;

/// <summary>
/// The Mods page group. MeitouClient draws a text row's value in a one-line box that does not wrap (about 50 characters wide, about 32 in the
/// narrow layout), while a row's label and hint wrap but are fixed when the mod is built. So: fixed explanations are hints, and every text that
/// changes (status, summary, findings) is cut by <see cref="Lines"/> into lines of at most <see cref="Lines.Max"/> characters, one row each, rows
/// past the end hidden. Findings are shown one at a time with Previous and Next (a long one in parts), so every word can be read.
/// Every row but "Show cosmetic findings" is read-only (its setter does nothing) or a button.
/// </summary>
public sealed class Page(IScanView view)
{
    /// <summary>Rows for the status, the report folder and this scan's own limits.</summary>
    public const int StatusRows = ''' + str(STATUS) + ''', FolderRows = ''' + str(FOLDER) + ''', LimitRows = ''' + str(LIMITS) + ''';

    /// <summary>Rows for the summary and for one page of a "one at a time" view.</summary>
    public const int SummaryRows = ''' + str(SUMMARY) + ''', DetailRows = ''' + str(DETAIL) + ''';

    readonly IScanView _view = view;

    /// <summary>The report folder's lines (the folder is fixed for the session).</summary>
    readonly IReadOnlyList<string> _folder = Lines.Wrap(view.Folder);

    /// <summary>The status text last cut into lines, and its lines (worked out again only when the text changes).</summary>
    string _statusText = "";
    IReadOnlyList<string> _status = [];

    /// <summary>
    /// Line <paramref name="i"/> of <paramref name="lines"/> on a list of <paramref name="rows"/> rows; "" past the end. A text longer than the rows
    /// (only an error's own message can be) says on its last row where the rest is.
    /// </summary>
    static string Line(IReadOnlyList<string> lines, int i, int rows) =>
        i >= lines.Count ? "" : i == rows - 1 && lines.Count > rows ? "(the rest is in log.txt)" : lines[i];

    /// <summary>The page at <paramref name="i"/>, counted round; null when there are none.</summary>
    static Shown? At(IReadOnlyList<Shown> pages, int i) => pages.Count == 0 ? null : pages[((i % pages.Count) + pages.Count) % pages.Count];

    /// <summary>The index after a step of <paramref name="by"/>, counted round.</summary>
    static int Step(IReadOnlyList<Shown> pages, int i, int by) => pages.Count == 0 ? 0 : (((i + by) % pages.Count) + pages.Count) % pages.Count;

    public bool HasResult => _view.Shown is not null;

    /// <summary>Whether the last result was made from another mod list, load order or other mod files.</summary>
    public bool OutOfDate => _view.Shown is { } shown && _view.CurrentStamp is { } now && shown.Result.Stamp != now;

    #region Scan

    const string HelpHint = "Dr Feelgood checks your enabled mods for conflicts and for mods that can't load. Press Scan my mods: it reads every "
        + "enabled mod (a few seconds to a minute) while the game keeps running, and changes nothing. Then read the Summary below: it says in "
        + "plain words whether your mods look fine and what to do. Problems and conflicts are shown one at a time, use Previous and Next. The full "
        + "report opens in your web browser.";

    [Setting("How to use", Hint = HelpHint, MaxLength = 64)]
    public string Help { get => "Press Scan my mods below."; set { } }

    [Setting("Scan my mods", Button = "Scan my mods", Hint = "Reads your enabled mods and the original game data and looks for conflicts and mods that can't load. Runs in the background; nothing is changed.", VisibleWhen = nameof(Idle))]
    public Action Scan => _view.Start;

    [Setting("Cancel the scan", Button = "Cancel", Hint = "Stops the scan; the last complete result stays.", VisibleWhen = nameof(Scanning))]
    public Action Cancel => _view.Cancel;

    public bool Scanning => _view.Running;

    public bool Idle => !_view.Running;

    /// <summary>What the scan does, or when the last one was made, and whether it is out of date, as lines.</summary>
    IReadOnlyList<string> StatusLines
    {
        get
        {
            _view.RefreshStamp();
            string text;
            if (_view.Running) text = "Scanning: " + _view.Progress;
            else
            {
                var shown = _view.Shown;
                text = shown is null ? "No scan yet." : $"Last scan: {shown.When}.";
                if (_view.Progress.Length > 0) text += " " + _view.Progress;
                if (OutOfDate) text += " OUT OF DATE: your mods or their order changed since this scan. Scan again.";
            }

            if (text != _statusText)
            {
                _status = Lines.Wrap(text);
                _statusText = text;
            }
            return _status;
        }
    }
''')
rows('Status', STATUS, 'StatusLines', 'Status', '"What the scan is doing, or when the last scan was made and whether your mods changed since (read-only)."', '',
     shown_first='true')
rows('Folder', FOLDER, '_folder', 'Report folder', '"Where the full report is written: Dr Feelgood report.html (open it in a web browser) and Dr Feelgood report.json (read-only)."', '',
     shown_first='true')
w('''    [Setting("Open the full report", Button = "Open in browser", Hint = "Opens Dr Feelgood report.html in your web browser: every finding, with search, filters and a view per mod.", VisibleWhen = nameof(HasResult))]
    public Action Open => () =>
    {
        if (!_view.Open()) _view.Say("Could not open the report. Open Dr Feelgood report.html yourself from the report folder.");
    };

    [Setting("Show cosmetic findings", Hint = "Also show conflicts that only change names, descriptions, icons, models, colours or sort order.")]
    public bool ShowCosmetic { get; set; }

    #endregion

''')
browser('Plain', 'Summary', 'page', '_view.Shown?.PlainPages ?? []', 'No scan yet.',
        "In plain words: whether your mods look fine, what to fix, what is worth a look, your load order and what you can ignore. "
        "Previous and Next go through the pages; the full report has every detail.")
w('''    #region Counts

    IReadOnlyList<string> SummaryLines => _view.Shown?.Summary ?? [];
''')
rows('Summary', SUMMARY, 'SummaryLines', 'Counts', '"Mods scanned, time taken, and how many findings of each kind, split by importance (read-only)."', 'Counts')
w('    #endregion')
w('')
browser('CantLoad', "Mods that can't load", 'problem', '_view.Shown?.CantLoad ?? []', 'None found.',
        "Each problem: a headline, what is wrong and what to do. Previous and Next go through them.")
browser('Conflict', 'Top conflicts', 'conflict', '_view.Shown is { } s ? (ShowCosmetic ? s.ConflictsWithCosmetic : s.Conflicts) : []', 'None found.',
        "The most important conflicts: who changes what, and whose value the game uses. Previous and Next go through them; the full report has every one.")
browser('Mod', 'One mod at a time', 'mod', '_view.Shown is { } s ? (ShowCosmetic ? s.ModsWithCosmetic : s.Mods) : []', 'No mod has findings.',
        "Each mod with findings, in load order, with its first findings in full. Previous and Next go through the mods.")
w('''    #region Load order

    const string OrderHint = "Dr Feelgood only suggests: it never changes your mod list. To apply a move, open the Meitou launcher\'s Mods page, "
        + "sort by Load order, select the mod and drag it by its handle (or use Alt+Up / Alt+Down or the move buttons) to just below the mod named. "
        + "Do the moves in the order shown. The launcher saves the list at once.";

    IReadOnlyList<string> OrderLines => _view.Shown?.Order ?? [];

    /// <summary>Whether the suggestions come from an older load order than the one now.</summary>
    public bool OrderStale => HasResult && OutOfDate;

    [Setting("Out of date", Hint = "Your mods or their order changed since this scan, so these suggestions may be wrong. Scan again.", SubGroup = "Load order", VisibleWhen = nameof(OrderStale), MaxLength = 64)]
    public string OrderStaleText { get => "Scan again: mods changed."; set { } }

''')
rows('Order', ORDER, 'OrderLines', 'Suggestions', 'OrderHint', 'Load order')
w('''    public bool HasMoves => HasResult && MovePages.Count > 0;

''')
browser('Move', 'Load order', 'move', '_view.Shown?.Moves ?? []', 'No moves.',
        "Each suggested move: which mod, where to, why, and how sure. Previous and Next go through them; the full report has the evidence.", shown='HasMoves')
w('''    [Setting("Full load order advice", Button = "Open in browser", Hint = "Opens the report\'s Load order tab: every move with its evidence, the suggested order to copy, a What if tool and your preferences.", SubGroup = "Load order", VisibleWhen = nameof(HasResult))]
    public Action OpenOrder => () =>
    {
        if (!_view.Open()) _view.Say("Could not open the report. Open Dr Feelgood report.html yourself from the report folder.");
    };

    #endregion

''')
w('''    #region What the scan cannot see

    [Setting("Always", Hint = Core.Scan.LimitsInGame, SubGroup = "What the scan cannot see", MaxLength = 64)]
    public string LimitsAlways { get => "Read the text on the left."; set { } }

    IReadOnlyList<string> LimitLines => _view.Shown?.Limits ?? [];
''')
rows('Limit', LIMITS, 'LimitLines', 'This scan', '"Limits of the last scan in particular (read-only)."', 'What the scan cannot see')
w('    #endregion')
w('}')

path = os.path.join(os.path.dirname(__file__), '..', '..', 'src', 'Mod', 'Page.cs')
with open(path, 'w') as f:
    f.write('\n'.join(out) + '\n')
print('wrote', os.path.normpath(path))
