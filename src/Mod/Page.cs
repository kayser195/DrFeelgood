// Written by tools/PageGen/genpage.py: change that script and run it again rather than editing this file.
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
    public const int StatusRows = 12, FolderRows = 6, LimitRows = 8;

    /// <summary>Rows for the summary and for one page of a "one at a time" view.</summary>
    public const int SummaryRows = 40, DetailRows = 24;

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

    [Setting("Status", Hint = "What the scan is doing, or when the last scan was made and whether your mods changed since (read-only).", VisibleWhen = nameof(Status1Shown), MaxLength = 64)]
    public string Status1 { get => Line(StatusLines, 0, 12); set { } }
    public bool Status1Shown => true;

    [Setting("", VisibleWhen = nameof(Status2Shown), MaxLength = 64)]
    public string Status2 { get => Line(StatusLines, 1, 12); set { } }
    public bool Status2Shown => StatusLines.Count > 1;

    [Setting("", VisibleWhen = nameof(Status3Shown), MaxLength = 64)]
    public string Status3 { get => Line(StatusLines, 2, 12); set { } }
    public bool Status3Shown => StatusLines.Count > 2;

    [Setting("", VisibleWhen = nameof(Status4Shown), MaxLength = 64)]
    public string Status4 { get => Line(StatusLines, 3, 12); set { } }
    public bool Status4Shown => StatusLines.Count > 3;

    [Setting("", VisibleWhen = nameof(Status5Shown), MaxLength = 64)]
    public string Status5 { get => Line(StatusLines, 4, 12); set { } }
    public bool Status5Shown => StatusLines.Count > 4;

    [Setting("", VisibleWhen = nameof(Status6Shown), MaxLength = 64)]
    public string Status6 { get => Line(StatusLines, 5, 12); set { } }
    public bool Status6Shown => StatusLines.Count > 5;

    [Setting("", VisibleWhen = nameof(Status7Shown), MaxLength = 64)]
    public string Status7 { get => Line(StatusLines, 6, 12); set { } }
    public bool Status7Shown => StatusLines.Count > 6;

    [Setting("", VisibleWhen = nameof(Status8Shown), MaxLength = 64)]
    public string Status8 { get => Line(StatusLines, 7, 12); set { } }
    public bool Status8Shown => StatusLines.Count > 7;

    [Setting("", VisibleWhen = nameof(Status9Shown), MaxLength = 64)]
    public string Status9 { get => Line(StatusLines, 8, 12); set { } }
    public bool Status9Shown => StatusLines.Count > 8;

    [Setting("", VisibleWhen = nameof(Status10Shown), MaxLength = 64)]
    public string Status10 { get => Line(StatusLines, 9, 12); set { } }
    public bool Status10Shown => StatusLines.Count > 9;

    [Setting("", VisibleWhen = nameof(Status11Shown), MaxLength = 64)]
    public string Status11 { get => Line(StatusLines, 10, 12); set { } }
    public bool Status11Shown => StatusLines.Count > 10;

    [Setting("", VisibleWhen = nameof(Status12Shown), MaxLength = 64)]
    public string Status12 { get => Line(StatusLines, 11, 12); set { } }
    public bool Status12Shown => StatusLines.Count > 11;

    [Setting("Report folder", Hint = "Where the full report is written: Dr Feelgood report.html (open it in a web browser) and Dr Feelgood report.json (read-only).", VisibleWhen = nameof(Folder1Shown), MaxLength = 64)]
    public string Folder1 { get => Line(_folder, 0, 6); set { } }
    public bool Folder1Shown => true;

    [Setting("", VisibleWhen = nameof(Folder2Shown), MaxLength = 64)]
    public string Folder2 { get => Line(_folder, 1, 6); set { } }
    public bool Folder2Shown => _folder.Count > 1;

    [Setting("", VisibleWhen = nameof(Folder3Shown), MaxLength = 64)]
    public string Folder3 { get => Line(_folder, 2, 6); set { } }
    public bool Folder3Shown => _folder.Count > 2;

    [Setting("", VisibleWhen = nameof(Folder4Shown), MaxLength = 64)]
    public string Folder4 { get => Line(_folder, 3, 6); set { } }
    public bool Folder4Shown => _folder.Count > 3;

    [Setting("", VisibleWhen = nameof(Folder5Shown), MaxLength = 64)]
    public string Folder5 { get => Line(_folder, 4, 6); set { } }
    public bool Folder5Shown => _folder.Count > 4;

    [Setting("", VisibleWhen = nameof(Folder6Shown), MaxLength = 64)]
    public string Folder6 { get => Line(_folder, 5, 6); set { } }
    public bool Folder6Shown => _folder.Count > 5;

    [Setting("Open the full report", Button = "Open in browser", Hint = "Opens Dr Feelgood report.html in your web browser: every finding, with search, filters and a view per mod.", VisibleWhen = nameof(HasResult))]
    public Action Open => () =>
    {
        if (!_view.Open()) _view.Say("Could not open the report. Open Dr Feelgood report.html yourself from the report folder.");
    };

    [Setting("Show cosmetic findings", Hint = "Also show conflicts that only change names, descriptions, icons, models, colours or sort order.")]
    public bool ShowCosmetic { get; set; }

    #endregion


    #region Summary

    int _plain;

    IReadOnlyList<Shown> PlainPages => _view.Shown?.PlainPages ?? [];
    Shown? PlainPage => At(PlainPages, _plain);
    IReadOnlyList<string> PlainLines => PlainPage?.Lines ?? [];
    public bool PlainMany => HasResult && PlainPages.Count > 1;

    [Setting("Showing", Hint = "In plain words: whether your mods look fine, what to fix, what is worth a look, your load order and what you can ignore. Previous and Next go through the pages; the full report has every detail.", SubGroup = "Summary", VisibleWhen = nameof(HasResult), MaxLength = 64)]
    public string PlainAt { get => PlainPage?.Position ?? "No scan yet."; set { } }

    [Setting("Previous page", Button = "Previous", SubGroup = "Summary", VisibleWhen = nameof(PlainMany))]
    public Action PlainPrevious => () => _plain = Step(PlainPages, _plain, -1);

    [Setting("Next page", Button = "Next", SubGroup = "Summary", VisibleWhen = nameof(PlainMany))]
    public Action PlainNext => () => _plain = Step(PlainPages, _plain, 1);

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine1Shown), MaxLength = 64)]
    public string PlainLine1 { get => Line(PlainLines, 0, 24); set { } }
    public bool PlainLine1Shown => PlainLines.Count > 0;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine2Shown), MaxLength = 64)]
    public string PlainLine2 { get => Line(PlainLines, 1, 24); set { } }
    public bool PlainLine2Shown => PlainLines.Count > 1;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine3Shown), MaxLength = 64)]
    public string PlainLine3 { get => Line(PlainLines, 2, 24); set { } }
    public bool PlainLine3Shown => PlainLines.Count > 2;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine4Shown), MaxLength = 64)]
    public string PlainLine4 { get => Line(PlainLines, 3, 24); set { } }
    public bool PlainLine4Shown => PlainLines.Count > 3;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine5Shown), MaxLength = 64)]
    public string PlainLine5 { get => Line(PlainLines, 4, 24); set { } }
    public bool PlainLine5Shown => PlainLines.Count > 4;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine6Shown), MaxLength = 64)]
    public string PlainLine6 { get => Line(PlainLines, 5, 24); set { } }
    public bool PlainLine6Shown => PlainLines.Count > 5;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine7Shown), MaxLength = 64)]
    public string PlainLine7 { get => Line(PlainLines, 6, 24); set { } }
    public bool PlainLine7Shown => PlainLines.Count > 6;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine8Shown), MaxLength = 64)]
    public string PlainLine8 { get => Line(PlainLines, 7, 24); set { } }
    public bool PlainLine8Shown => PlainLines.Count > 7;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine9Shown), MaxLength = 64)]
    public string PlainLine9 { get => Line(PlainLines, 8, 24); set { } }
    public bool PlainLine9Shown => PlainLines.Count > 8;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine10Shown), MaxLength = 64)]
    public string PlainLine10 { get => Line(PlainLines, 9, 24); set { } }
    public bool PlainLine10Shown => PlainLines.Count > 9;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine11Shown), MaxLength = 64)]
    public string PlainLine11 { get => Line(PlainLines, 10, 24); set { } }
    public bool PlainLine11Shown => PlainLines.Count > 10;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine12Shown), MaxLength = 64)]
    public string PlainLine12 { get => Line(PlainLines, 11, 24); set { } }
    public bool PlainLine12Shown => PlainLines.Count > 11;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine13Shown), MaxLength = 64)]
    public string PlainLine13 { get => Line(PlainLines, 12, 24); set { } }
    public bool PlainLine13Shown => PlainLines.Count > 12;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine14Shown), MaxLength = 64)]
    public string PlainLine14 { get => Line(PlainLines, 13, 24); set { } }
    public bool PlainLine14Shown => PlainLines.Count > 13;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine15Shown), MaxLength = 64)]
    public string PlainLine15 { get => Line(PlainLines, 14, 24); set { } }
    public bool PlainLine15Shown => PlainLines.Count > 14;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine16Shown), MaxLength = 64)]
    public string PlainLine16 { get => Line(PlainLines, 15, 24); set { } }
    public bool PlainLine16Shown => PlainLines.Count > 15;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine17Shown), MaxLength = 64)]
    public string PlainLine17 { get => Line(PlainLines, 16, 24); set { } }
    public bool PlainLine17Shown => PlainLines.Count > 16;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine18Shown), MaxLength = 64)]
    public string PlainLine18 { get => Line(PlainLines, 17, 24); set { } }
    public bool PlainLine18Shown => PlainLines.Count > 17;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine19Shown), MaxLength = 64)]
    public string PlainLine19 { get => Line(PlainLines, 18, 24); set { } }
    public bool PlainLine19Shown => PlainLines.Count > 18;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine20Shown), MaxLength = 64)]
    public string PlainLine20 { get => Line(PlainLines, 19, 24); set { } }
    public bool PlainLine20Shown => PlainLines.Count > 19;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine21Shown), MaxLength = 64)]
    public string PlainLine21 { get => Line(PlainLines, 20, 24); set { } }
    public bool PlainLine21Shown => PlainLines.Count > 20;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine22Shown), MaxLength = 64)]
    public string PlainLine22 { get => Line(PlainLines, 21, 24); set { } }
    public bool PlainLine22Shown => PlainLines.Count > 21;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine23Shown), MaxLength = 64)]
    public string PlainLine23 { get => Line(PlainLines, 22, 24); set { } }
    public bool PlainLine23Shown => PlainLines.Count > 22;

    [Setting("", SubGroup = "Summary", VisibleWhen = nameof(PlainLine24Shown), MaxLength = 64)]
    public string PlainLine24 { get => Line(PlainLines, 23, 24); set { } }
    public bool PlainLine24Shown => PlainLines.Count > 23;

    #endregion

    #region Counts

    IReadOnlyList<string> SummaryLines => _view.Shown?.Summary ?? [];

    [Setting("Counts", Hint = "Mods scanned, time taken, and how many findings of each kind, split by importance (read-only).", SubGroup = "Counts", VisibleWhen = nameof(Summary1Shown), MaxLength = 64)]
    public string Summary1 { get => Line(SummaryLines, 0, 40); set { } }
    public bool Summary1Shown => SummaryLines.Count > 0;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary2Shown), MaxLength = 64)]
    public string Summary2 { get => Line(SummaryLines, 1, 40); set { } }
    public bool Summary2Shown => SummaryLines.Count > 1;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary3Shown), MaxLength = 64)]
    public string Summary3 { get => Line(SummaryLines, 2, 40); set { } }
    public bool Summary3Shown => SummaryLines.Count > 2;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary4Shown), MaxLength = 64)]
    public string Summary4 { get => Line(SummaryLines, 3, 40); set { } }
    public bool Summary4Shown => SummaryLines.Count > 3;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary5Shown), MaxLength = 64)]
    public string Summary5 { get => Line(SummaryLines, 4, 40); set { } }
    public bool Summary5Shown => SummaryLines.Count > 4;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary6Shown), MaxLength = 64)]
    public string Summary6 { get => Line(SummaryLines, 5, 40); set { } }
    public bool Summary6Shown => SummaryLines.Count > 5;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary7Shown), MaxLength = 64)]
    public string Summary7 { get => Line(SummaryLines, 6, 40); set { } }
    public bool Summary7Shown => SummaryLines.Count > 6;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary8Shown), MaxLength = 64)]
    public string Summary8 { get => Line(SummaryLines, 7, 40); set { } }
    public bool Summary8Shown => SummaryLines.Count > 7;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary9Shown), MaxLength = 64)]
    public string Summary9 { get => Line(SummaryLines, 8, 40); set { } }
    public bool Summary9Shown => SummaryLines.Count > 8;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary10Shown), MaxLength = 64)]
    public string Summary10 { get => Line(SummaryLines, 9, 40); set { } }
    public bool Summary10Shown => SummaryLines.Count > 9;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary11Shown), MaxLength = 64)]
    public string Summary11 { get => Line(SummaryLines, 10, 40); set { } }
    public bool Summary11Shown => SummaryLines.Count > 10;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary12Shown), MaxLength = 64)]
    public string Summary12 { get => Line(SummaryLines, 11, 40); set { } }
    public bool Summary12Shown => SummaryLines.Count > 11;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary13Shown), MaxLength = 64)]
    public string Summary13 { get => Line(SummaryLines, 12, 40); set { } }
    public bool Summary13Shown => SummaryLines.Count > 12;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary14Shown), MaxLength = 64)]
    public string Summary14 { get => Line(SummaryLines, 13, 40); set { } }
    public bool Summary14Shown => SummaryLines.Count > 13;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary15Shown), MaxLength = 64)]
    public string Summary15 { get => Line(SummaryLines, 14, 40); set { } }
    public bool Summary15Shown => SummaryLines.Count > 14;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary16Shown), MaxLength = 64)]
    public string Summary16 { get => Line(SummaryLines, 15, 40); set { } }
    public bool Summary16Shown => SummaryLines.Count > 15;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary17Shown), MaxLength = 64)]
    public string Summary17 { get => Line(SummaryLines, 16, 40); set { } }
    public bool Summary17Shown => SummaryLines.Count > 16;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary18Shown), MaxLength = 64)]
    public string Summary18 { get => Line(SummaryLines, 17, 40); set { } }
    public bool Summary18Shown => SummaryLines.Count > 17;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary19Shown), MaxLength = 64)]
    public string Summary19 { get => Line(SummaryLines, 18, 40); set { } }
    public bool Summary19Shown => SummaryLines.Count > 18;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary20Shown), MaxLength = 64)]
    public string Summary20 { get => Line(SummaryLines, 19, 40); set { } }
    public bool Summary20Shown => SummaryLines.Count > 19;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary21Shown), MaxLength = 64)]
    public string Summary21 { get => Line(SummaryLines, 20, 40); set { } }
    public bool Summary21Shown => SummaryLines.Count > 20;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary22Shown), MaxLength = 64)]
    public string Summary22 { get => Line(SummaryLines, 21, 40); set { } }
    public bool Summary22Shown => SummaryLines.Count > 21;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary23Shown), MaxLength = 64)]
    public string Summary23 { get => Line(SummaryLines, 22, 40); set { } }
    public bool Summary23Shown => SummaryLines.Count > 22;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary24Shown), MaxLength = 64)]
    public string Summary24 { get => Line(SummaryLines, 23, 40); set { } }
    public bool Summary24Shown => SummaryLines.Count > 23;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary25Shown), MaxLength = 64)]
    public string Summary25 { get => Line(SummaryLines, 24, 40); set { } }
    public bool Summary25Shown => SummaryLines.Count > 24;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary26Shown), MaxLength = 64)]
    public string Summary26 { get => Line(SummaryLines, 25, 40); set { } }
    public bool Summary26Shown => SummaryLines.Count > 25;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary27Shown), MaxLength = 64)]
    public string Summary27 { get => Line(SummaryLines, 26, 40); set { } }
    public bool Summary27Shown => SummaryLines.Count > 26;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary28Shown), MaxLength = 64)]
    public string Summary28 { get => Line(SummaryLines, 27, 40); set { } }
    public bool Summary28Shown => SummaryLines.Count > 27;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary29Shown), MaxLength = 64)]
    public string Summary29 { get => Line(SummaryLines, 28, 40); set { } }
    public bool Summary29Shown => SummaryLines.Count > 28;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary30Shown), MaxLength = 64)]
    public string Summary30 { get => Line(SummaryLines, 29, 40); set { } }
    public bool Summary30Shown => SummaryLines.Count > 29;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary31Shown), MaxLength = 64)]
    public string Summary31 { get => Line(SummaryLines, 30, 40); set { } }
    public bool Summary31Shown => SummaryLines.Count > 30;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary32Shown), MaxLength = 64)]
    public string Summary32 { get => Line(SummaryLines, 31, 40); set { } }
    public bool Summary32Shown => SummaryLines.Count > 31;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary33Shown), MaxLength = 64)]
    public string Summary33 { get => Line(SummaryLines, 32, 40); set { } }
    public bool Summary33Shown => SummaryLines.Count > 32;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary34Shown), MaxLength = 64)]
    public string Summary34 { get => Line(SummaryLines, 33, 40); set { } }
    public bool Summary34Shown => SummaryLines.Count > 33;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary35Shown), MaxLength = 64)]
    public string Summary35 { get => Line(SummaryLines, 34, 40); set { } }
    public bool Summary35Shown => SummaryLines.Count > 34;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary36Shown), MaxLength = 64)]
    public string Summary36 { get => Line(SummaryLines, 35, 40); set { } }
    public bool Summary36Shown => SummaryLines.Count > 35;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary37Shown), MaxLength = 64)]
    public string Summary37 { get => Line(SummaryLines, 36, 40); set { } }
    public bool Summary37Shown => SummaryLines.Count > 36;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary38Shown), MaxLength = 64)]
    public string Summary38 { get => Line(SummaryLines, 37, 40); set { } }
    public bool Summary38Shown => SummaryLines.Count > 37;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary39Shown), MaxLength = 64)]
    public string Summary39 { get => Line(SummaryLines, 38, 40); set { } }
    public bool Summary39Shown => SummaryLines.Count > 38;

    [Setting("", SubGroup = "Counts", VisibleWhen = nameof(Summary40Shown), MaxLength = 64)]
    public string Summary40 { get => Line(SummaryLines, 39, 40); set { } }
    public bool Summary40Shown => SummaryLines.Count > 39;

    #endregion

    #region Mods that can't load

    int _cantload;

    IReadOnlyList<Shown> CantLoadPages => _view.Shown?.CantLoad ?? [];
    Shown? CantLoadPage => At(CantLoadPages, _cantload);
    IReadOnlyList<string> CantLoadLines => CantLoadPage?.Lines ?? [];
    public bool CantLoadMany => HasResult && CantLoadPages.Count > 1;

    [Setting("Showing", Hint = "Each problem: a headline, what is wrong and what to do. Previous and Next go through them.", SubGroup = "Mods that can't load", VisibleWhen = nameof(HasResult), MaxLength = 64)]
    public string CantLoadAt { get => CantLoadPage?.Position ?? "None found."; set { } }

    [Setting("Previous problem", Button = "Previous", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadMany))]
    public Action CantLoadPrevious => () => _cantload = Step(CantLoadPages, _cantload, -1);

    [Setting("Next problem", Button = "Next", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadMany))]
    public Action CantLoadNext => () => _cantload = Step(CantLoadPages, _cantload, 1);

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine1Shown), MaxLength = 64)]
    public string CantLoadLine1 { get => Line(CantLoadLines, 0, 24); set { } }
    public bool CantLoadLine1Shown => CantLoadLines.Count > 0;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine2Shown), MaxLength = 64)]
    public string CantLoadLine2 { get => Line(CantLoadLines, 1, 24); set { } }
    public bool CantLoadLine2Shown => CantLoadLines.Count > 1;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine3Shown), MaxLength = 64)]
    public string CantLoadLine3 { get => Line(CantLoadLines, 2, 24); set { } }
    public bool CantLoadLine3Shown => CantLoadLines.Count > 2;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine4Shown), MaxLength = 64)]
    public string CantLoadLine4 { get => Line(CantLoadLines, 3, 24); set { } }
    public bool CantLoadLine4Shown => CantLoadLines.Count > 3;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine5Shown), MaxLength = 64)]
    public string CantLoadLine5 { get => Line(CantLoadLines, 4, 24); set { } }
    public bool CantLoadLine5Shown => CantLoadLines.Count > 4;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine6Shown), MaxLength = 64)]
    public string CantLoadLine6 { get => Line(CantLoadLines, 5, 24); set { } }
    public bool CantLoadLine6Shown => CantLoadLines.Count > 5;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine7Shown), MaxLength = 64)]
    public string CantLoadLine7 { get => Line(CantLoadLines, 6, 24); set { } }
    public bool CantLoadLine7Shown => CantLoadLines.Count > 6;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine8Shown), MaxLength = 64)]
    public string CantLoadLine8 { get => Line(CantLoadLines, 7, 24); set { } }
    public bool CantLoadLine8Shown => CantLoadLines.Count > 7;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine9Shown), MaxLength = 64)]
    public string CantLoadLine9 { get => Line(CantLoadLines, 8, 24); set { } }
    public bool CantLoadLine9Shown => CantLoadLines.Count > 8;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine10Shown), MaxLength = 64)]
    public string CantLoadLine10 { get => Line(CantLoadLines, 9, 24); set { } }
    public bool CantLoadLine10Shown => CantLoadLines.Count > 9;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine11Shown), MaxLength = 64)]
    public string CantLoadLine11 { get => Line(CantLoadLines, 10, 24); set { } }
    public bool CantLoadLine11Shown => CantLoadLines.Count > 10;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine12Shown), MaxLength = 64)]
    public string CantLoadLine12 { get => Line(CantLoadLines, 11, 24); set { } }
    public bool CantLoadLine12Shown => CantLoadLines.Count > 11;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine13Shown), MaxLength = 64)]
    public string CantLoadLine13 { get => Line(CantLoadLines, 12, 24); set { } }
    public bool CantLoadLine13Shown => CantLoadLines.Count > 12;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine14Shown), MaxLength = 64)]
    public string CantLoadLine14 { get => Line(CantLoadLines, 13, 24); set { } }
    public bool CantLoadLine14Shown => CantLoadLines.Count > 13;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine15Shown), MaxLength = 64)]
    public string CantLoadLine15 { get => Line(CantLoadLines, 14, 24); set { } }
    public bool CantLoadLine15Shown => CantLoadLines.Count > 14;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine16Shown), MaxLength = 64)]
    public string CantLoadLine16 { get => Line(CantLoadLines, 15, 24); set { } }
    public bool CantLoadLine16Shown => CantLoadLines.Count > 15;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine17Shown), MaxLength = 64)]
    public string CantLoadLine17 { get => Line(CantLoadLines, 16, 24); set { } }
    public bool CantLoadLine17Shown => CantLoadLines.Count > 16;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine18Shown), MaxLength = 64)]
    public string CantLoadLine18 { get => Line(CantLoadLines, 17, 24); set { } }
    public bool CantLoadLine18Shown => CantLoadLines.Count > 17;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine19Shown), MaxLength = 64)]
    public string CantLoadLine19 { get => Line(CantLoadLines, 18, 24); set { } }
    public bool CantLoadLine19Shown => CantLoadLines.Count > 18;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine20Shown), MaxLength = 64)]
    public string CantLoadLine20 { get => Line(CantLoadLines, 19, 24); set { } }
    public bool CantLoadLine20Shown => CantLoadLines.Count > 19;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine21Shown), MaxLength = 64)]
    public string CantLoadLine21 { get => Line(CantLoadLines, 20, 24); set { } }
    public bool CantLoadLine21Shown => CantLoadLines.Count > 20;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine22Shown), MaxLength = 64)]
    public string CantLoadLine22 { get => Line(CantLoadLines, 21, 24); set { } }
    public bool CantLoadLine22Shown => CantLoadLines.Count > 21;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine23Shown), MaxLength = 64)]
    public string CantLoadLine23 { get => Line(CantLoadLines, 22, 24); set { } }
    public bool CantLoadLine23Shown => CantLoadLines.Count > 22;

    [Setting("", SubGroup = "Mods that can't load", VisibleWhen = nameof(CantLoadLine24Shown), MaxLength = 64)]
    public string CantLoadLine24 { get => Line(CantLoadLines, 23, 24); set { } }
    public bool CantLoadLine24Shown => CantLoadLines.Count > 23;

    #endregion

    #region Top conflicts

    int _conflict;

    IReadOnlyList<Shown> ConflictPages => _view.Shown is { } s ? (ShowCosmetic ? s.ConflictsWithCosmetic : s.Conflicts) : [];
    Shown? ConflictPage => At(ConflictPages, _conflict);
    IReadOnlyList<string> ConflictLines => ConflictPage?.Lines ?? [];
    public bool ConflictMany => HasResult && ConflictPages.Count > 1;

    [Setting("Showing", Hint = "The most important conflicts: who changes what, and whose value the game uses. Previous and Next go through them; the full report has every one.", SubGroup = "Top conflicts", VisibleWhen = nameof(HasResult), MaxLength = 64)]
    public string ConflictAt { get => ConflictPage?.Position ?? "None found."; set { } }

    [Setting("Previous conflict", Button = "Previous", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictMany))]
    public Action ConflictPrevious => () => _conflict = Step(ConflictPages, _conflict, -1);

    [Setting("Next conflict", Button = "Next", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictMany))]
    public Action ConflictNext => () => _conflict = Step(ConflictPages, _conflict, 1);

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine1Shown), MaxLength = 64)]
    public string ConflictLine1 { get => Line(ConflictLines, 0, 24); set { } }
    public bool ConflictLine1Shown => ConflictLines.Count > 0;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine2Shown), MaxLength = 64)]
    public string ConflictLine2 { get => Line(ConflictLines, 1, 24); set { } }
    public bool ConflictLine2Shown => ConflictLines.Count > 1;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine3Shown), MaxLength = 64)]
    public string ConflictLine3 { get => Line(ConflictLines, 2, 24); set { } }
    public bool ConflictLine3Shown => ConflictLines.Count > 2;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine4Shown), MaxLength = 64)]
    public string ConflictLine4 { get => Line(ConflictLines, 3, 24); set { } }
    public bool ConflictLine4Shown => ConflictLines.Count > 3;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine5Shown), MaxLength = 64)]
    public string ConflictLine5 { get => Line(ConflictLines, 4, 24); set { } }
    public bool ConflictLine5Shown => ConflictLines.Count > 4;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine6Shown), MaxLength = 64)]
    public string ConflictLine6 { get => Line(ConflictLines, 5, 24); set { } }
    public bool ConflictLine6Shown => ConflictLines.Count > 5;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine7Shown), MaxLength = 64)]
    public string ConflictLine7 { get => Line(ConflictLines, 6, 24); set { } }
    public bool ConflictLine7Shown => ConflictLines.Count > 6;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine8Shown), MaxLength = 64)]
    public string ConflictLine8 { get => Line(ConflictLines, 7, 24); set { } }
    public bool ConflictLine8Shown => ConflictLines.Count > 7;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine9Shown), MaxLength = 64)]
    public string ConflictLine9 { get => Line(ConflictLines, 8, 24); set { } }
    public bool ConflictLine9Shown => ConflictLines.Count > 8;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine10Shown), MaxLength = 64)]
    public string ConflictLine10 { get => Line(ConflictLines, 9, 24); set { } }
    public bool ConflictLine10Shown => ConflictLines.Count > 9;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine11Shown), MaxLength = 64)]
    public string ConflictLine11 { get => Line(ConflictLines, 10, 24); set { } }
    public bool ConflictLine11Shown => ConflictLines.Count > 10;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine12Shown), MaxLength = 64)]
    public string ConflictLine12 { get => Line(ConflictLines, 11, 24); set { } }
    public bool ConflictLine12Shown => ConflictLines.Count > 11;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine13Shown), MaxLength = 64)]
    public string ConflictLine13 { get => Line(ConflictLines, 12, 24); set { } }
    public bool ConflictLine13Shown => ConflictLines.Count > 12;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine14Shown), MaxLength = 64)]
    public string ConflictLine14 { get => Line(ConflictLines, 13, 24); set { } }
    public bool ConflictLine14Shown => ConflictLines.Count > 13;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine15Shown), MaxLength = 64)]
    public string ConflictLine15 { get => Line(ConflictLines, 14, 24); set { } }
    public bool ConflictLine15Shown => ConflictLines.Count > 14;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine16Shown), MaxLength = 64)]
    public string ConflictLine16 { get => Line(ConflictLines, 15, 24); set { } }
    public bool ConflictLine16Shown => ConflictLines.Count > 15;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine17Shown), MaxLength = 64)]
    public string ConflictLine17 { get => Line(ConflictLines, 16, 24); set { } }
    public bool ConflictLine17Shown => ConflictLines.Count > 16;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine18Shown), MaxLength = 64)]
    public string ConflictLine18 { get => Line(ConflictLines, 17, 24); set { } }
    public bool ConflictLine18Shown => ConflictLines.Count > 17;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine19Shown), MaxLength = 64)]
    public string ConflictLine19 { get => Line(ConflictLines, 18, 24); set { } }
    public bool ConflictLine19Shown => ConflictLines.Count > 18;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine20Shown), MaxLength = 64)]
    public string ConflictLine20 { get => Line(ConflictLines, 19, 24); set { } }
    public bool ConflictLine20Shown => ConflictLines.Count > 19;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine21Shown), MaxLength = 64)]
    public string ConflictLine21 { get => Line(ConflictLines, 20, 24); set { } }
    public bool ConflictLine21Shown => ConflictLines.Count > 20;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine22Shown), MaxLength = 64)]
    public string ConflictLine22 { get => Line(ConflictLines, 21, 24); set { } }
    public bool ConflictLine22Shown => ConflictLines.Count > 21;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine23Shown), MaxLength = 64)]
    public string ConflictLine23 { get => Line(ConflictLines, 22, 24); set { } }
    public bool ConflictLine23Shown => ConflictLines.Count > 22;

    [Setting("", SubGroup = "Top conflicts", VisibleWhen = nameof(ConflictLine24Shown), MaxLength = 64)]
    public string ConflictLine24 { get => Line(ConflictLines, 23, 24); set { } }
    public bool ConflictLine24Shown => ConflictLines.Count > 23;

    #endregion

    #region One mod at a time

    int _mod;

    IReadOnlyList<Shown> ModPages => _view.Shown is { } s ? (ShowCosmetic ? s.ModsWithCosmetic : s.Mods) : [];
    Shown? ModPage => At(ModPages, _mod);
    IReadOnlyList<string> ModLines => ModPage?.Lines ?? [];
    public bool ModMany => HasResult && ModPages.Count > 1;

    [Setting("Showing", Hint = "Each mod with findings, in load order, with its first findings in full. Previous and Next go through the mods.", SubGroup = "One mod at a time", VisibleWhen = nameof(HasResult), MaxLength = 64)]
    public string ModAt { get => ModPage?.Position ?? "No mod has findings."; set { } }

    [Setting("Previous mod", Button = "Previous", SubGroup = "One mod at a time", VisibleWhen = nameof(ModMany))]
    public Action ModPrevious => () => _mod = Step(ModPages, _mod, -1);

    [Setting("Next mod", Button = "Next", SubGroup = "One mod at a time", VisibleWhen = nameof(ModMany))]
    public Action ModNext => () => _mod = Step(ModPages, _mod, 1);

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine1Shown), MaxLength = 64)]
    public string ModLine1 { get => Line(ModLines, 0, 24); set { } }
    public bool ModLine1Shown => ModLines.Count > 0;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine2Shown), MaxLength = 64)]
    public string ModLine2 { get => Line(ModLines, 1, 24); set { } }
    public bool ModLine2Shown => ModLines.Count > 1;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine3Shown), MaxLength = 64)]
    public string ModLine3 { get => Line(ModLines, 2, 24); set { } }
    public bool ModLine3Shown => ModLines.Count > 2;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine4Shown), MaxLength = 64)]
    public string ModLine4 { get => Line(ModLines, 3, 24); set { } }
    public bool ModLine4Shown => ModLines.Count > 3;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine5Shown), MaxLength = 64)]
    public string ModLine5 { get => Line(ModLines, 4, 24); set { } }
    public bool ModLine5Shown => ModLines.Count > 4;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine6Shown), MaxLength = 64)]
    public string ModLine6 { get => Line(ModLines, 5, 24); set { } }
    public bool ModLine6Shown => ModLines.Count > 5;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine7Shown), MaxLength = 64)]
    public string ModLine7 { get => Line(ModLines, 6, 24); set { } }
    public bool ModLine7Shown => ModLines.Count > 6;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine8Shown), MaxLength = 64)]
    public string ModLine8 { get => Line(ModLines, 7, 24); set { } }
    public bool ModLine8Shown => ModLines.Count > 7;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine9Shown), MaxLength = 64)]
    public string ModLine9 { get => Line(ModLines, 8, 24); set { } }
    public bool ModLine9Shown => ModLines.Count > 8;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine10Shown), MaxLength = 64)]
    public string ModLine10 { get => Line(ModLines, 9, 24); set { } }
    public bool ModLine10Shown => ModLines.Count > 9;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine11Shown), MaxLength = 64)]
    public string ModLine11 { get => Line(ModLines, 10, 24); set { } }
    public bool ModLine11Shown => ModLines.Count > 10;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine12Shown), MaxLength = 64)]
    public string ModLine12 { get => Line(ModLines, 11, 24); set { } }
    public bool ModLine12Shown => ModLines.Count > 11;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine13Shown), MaxLength = 64)]
    public string ModLine13 { get => Line(ModLines, 12, 24); set { } }
    public bool ModLine13Shown => ModLines.Count > 12;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine14Shown), MaxLength = 64)]
    public string ModLine14 { get => Line(ModLines, 13, 24); set { } }
    public bool ModLine14Shown => ModLines.Count > 13;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine15Shown), MaxLength = 64)]
    public string ModLine15 { get => Line(ModLines, 14, 24); set { } }
    public bool ModLine15Shown => ModLines.Count > 14;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine16Shown), MaxLength = 64)]
    public string ModLine16 { get => Line(ModLines, 15, 24); set { } }
    public bool ModLine16Shown => ModLines.Count > 15;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine17Shown), MaxLength = 64)]
    public string ModLine17 { get => Line(ModLines, 16, 24); set { } }
    public bool ModLine17Shown => ModLines.Count > 16;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine18Shown), MaxLength = 64)]
    public string ModLine18 { get => Line(ModLines, 17, 24); set { } }
    public bool ModLine18Shown => ModLines.Count > 17;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine19Shown), MaxLength = 64)]
    public string ModLine19 { get => Line(ModLines, 18, 24); set { } }
    public bool ModLine19Shown => ModLines.Count > 18;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine20Shown), MaxLength = 64)]
    public string ModLine20 { get => Line(ModLines, 19, 24); set { } }
    public bool ModLine20Shown => ModLines.Count > 19;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine21Shown), MaxLength = 64)]
    public string ModLine21 { get => Line(ModLines, 20, 24); set { } }
    public bool ModLine21Shown => ModLines.Count > 20;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine22Shown), MaxLength = 64)]
    public string ModLine22 { get => Line(ModLines, 21, 24); set { } }
    public bool ModLine22Shown => ModLines.Count > 21;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine23Shown), MaxLength = 64)]
    public string ModLine23 { get => Line(ModLines, 22, 24); set { } }
    public bool ModLine23Shown => ModLines.Count > 22;

    [Setting("", SubGroup = "One mod at a time", VisibleWhen = nameof(ModLine24Shown), MaxLength = 64)]
    public string ModLine24 { get => Line(ModLines, 23, 24); set { } }
    public bool ModLine24Shown => ModLines.Count > 23;

    #endregion

    #region Load order

    const string OrderHint = "Dr Feelgood only suggests: it never changes your mod list. To apply a move, open the Meitou launcher's Mods page, "
        + "sort by Load order, select the mod and drag it by its handle (or use Alt+Up / Alt+Down or the move buttons) to just below the mod named. "
        + "Do the moves in the order shown. The launcher saves the list at once.";

    IReadOnlyList<string> OrderLines => _view.Shown?.Order ?? [];

    /// <summary>Whether the suggestions come from an older load order than the one now.</summary>
    public bool OrderStale => HasResult && OutOfDate;

    [Setting("Out of date", Hint = "Your mods or their order changed since this scan, so these suggestions may be wrong. Scan again.", SubGroup = "Load order", VisibleWhen = nameof(OrderStale), MaxLength = 64)]
    public string OrderStaleText { get => "Scan again: mods changed."; set { } }


    [Setting("Suggestions", Hint = OrderHint, SubGroup = "Load order", VisibleWhen = nameof(Order1Shown), MaxLength = 64)]
    public string Order1 { get => Line(OrderLines, 0, 12); set { } }
    public bool Order1Shown => OrderLines.Count > 0;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(Order2Shown), MaxLength = 64)]
    public string Order2 { get => Line(OrderLines, 1, 12); set { } }
    public bool Order2Shown => OrderLines.Count > 1;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(Order3Shown), MaxLength = 64)]
    public string Order3 { get => Line(OrderLines, 2, 12); set { } }
    public bool Order3Shown => OrderLines.Count > 2;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(Order4Shown), MaxLength = 64)]
    public string Order4 { get => Line(OrderLines, 3, 12); set { } }
    public bool Order4Shown => OrderLines.Count > 3;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(Order5Shown), MaxLength = 64)]
    public string Order5 { get => Line(OrderLines, 4, 12); set { } }
    public bool Order5Shown => OrderLines.Count > 4;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(Order6Shown), MaxLength = 64)]
    public string Order6 { get => Line(OrderLines, 5, 12); set { } }
    public bool Order6Shown => OrderLines.Count > 5;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(Order7Shown), MaxLength = 64)]
    public string Order7 { get => Line(OrderLines, 6, 12); set { } }
    public bool Order7Shown => OrderLines.Count > 6;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(Order8Shown), MaxLength = 64)]
    public string Order8 { get => Line(OrderLines, 7, 12); set { } }
    public bool Order8Shown => OrderLines.Count > 7;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(Order9Shown), MaxLength = 64)]
    public string Order9 { get => Line(OrderLines, 8, 12); set { } }
    public bool Order9Shown => OrderLines.Count > 8;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(Order10Shown), MaxLength = 64)]
    public string Order10 { get => Line(OrderLines, 9, 12); set { } }
    public bool Order10Shown => OrderLines.Count > 9;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(Order11Shown), MaxLength = 64)]
    public string Order11 { get => Line(OrderLines, 10, 12); set { } }
    public bool Order11Shown => OrderLines.Count > 10;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(Order12Shown), MaxLength = 64)]
    public string Order12 { get => Line(OrderLines, 11, 12); set { } }
    public bool Order12Shown => OrderLines.Count > 11;

    public bool HasMoves => HasResult && MovePages.Count > 0;


    #region Load order

    int _move;

    IReadOnlyList<Shown> MovePages => _view.Shown?.Moves ?? [];
    Shown? MovePage => At(MovePages, _move);
    IReadOnlyList<string> MoveLines => MovePage?.Lines ?? [];
    public bool MoveMany => HasResult && MovePages.Count > 1;

    [Setting("Showing", Hint = "Each suggested move: which mod, where to, why, and how sure. Previous and Next go through them; the full report has the evidence.", SubGroup = "Load order", VisibleWhen = nameof(HasMoves), MaxLength = 64)]
    public string MoveAt { get => MovePage?.Position ?? "No moves."; set { } }

    [Setting("Previous move", Button = "Previous", SubGroup = "Load order", VisibleWhen = nameof(MoveMany))]
    public Action MovePrevious => () => _move = Step(MovePages, _move, -1);

    [Setting("Next move", Button = "Next", SubGroup = "Load order", VisibleWhen = nameof(MoveMany))]
    public Action MoveNext => () => _move = Step(MovePages, _move, 1);

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine1Shown), MaxLength = 64)]
    public string MoveLine1 { get => Line(MoveLines, 0, 24); set { } }
    public bool MoveLine1Shown => MoveLines.Count > 0;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine2Shown), MaxLength = 64)]
    public string MoveLine2 { get => Line(MoveLines, 1, 24); set { } }
    public bool MoveLine2Shown => MoveLines.Count > 1;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine3Shown), MaxLength = 64)]
    public string MoveLine3 { get => Line(MoveLines, 2, 24); set { } }
    public bool MoveLine3Shown => MoveLines.Count > 2;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine4Shown), MaxLength = 64)]
    public string MoveLine4 { get => Line(MoveLines, 3, 24); set { } }
    public bool MoveLine4Shown => MoveLines.Count > 3;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine5Shown), MaxLength = 64)]
    public string MoveLine5 { get => Line(MoveLines, 4, 24); set { } }
    public bool MoveLine5Shown => MoveLines.Count > 4;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine6Shown), MaxLength = 64)]
    public string MoveLine6 { get => Line(MoveLines, 5, 24); set { } }
    public bool MoveLine6Shown => MoveLines.Count > 5;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine7Shown), MaxLength = 64)]
    public string MoveLine7 { get => Line(MoveLines, 6, 24); set { } }
    public bool MoveLine7Shown => MoveLines.Count > 6;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine8Shown), MaxLength = 64)]
    public string MoveLine8 { get => Line(MoveLines, 7, 24); set { } }
    public bool MoveLine8Shown => MoveLines.Count > 7;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine9Shown), MaxLength = 64)]
    public string MoveLine9 { get => Line(MoveLines, 8, 24); set { } }
    public bool MoveLine9Shown => MoveLines.Count > 8;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine10Shown), MaxLength = 64)]
    public string MoveLine10 { get => Line(MoveLines, 9, 24); set { } }
    public bool MoveLine10Shown => MoveLines.Count > 9;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine11Shown), MaxLength = 64)]
    public string MoveLine11 { get => Line(MoveLines, 10, 24); set { } }
    public bool MoveLine11Shown => MoveLines.Count > 10;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine12Shown), MaxLength = 64)]
    public string MoveLine12 { get => Line(MoveLines, 11, 24); set { } }
    public bool MoveLine12Shown => MoveLines.Count > 11;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine13Shown), MaxLength = 64)]
    public string MoveLine13 { get => Line(MoveLines, 12, 24); set { } }
    public bool MoveLine13Shown => MoveLines.Count > 12;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine14Shown), MaxLength = 64)]
    public string MoveLine14 { get => Line(MoveLines, 13, 24); set { } }
    public bool MoveLine14Shown => MoveLines.Count > 13;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine15Shown), MaxLength = 64)]
    public string MoveLine15 { get => Line(MoveLines, 14, 24); set { } }
    public bool MoveLine15Shown => MoveLines.Count > 14;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine16Shown), MaxLength = 64)]
    public string MoveLine16 { get => Line(MoveLines, 15, 24); set { } }
    public bool MoveLine16Shown => MoveLines.Count > 15;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine17Shown), MaxLength = 64)]
    public string MoveLine17 { get => Line(MoveLines, 16, 24); set { } }
    public bool MoveLine17Shown => MoveLines.Count > 16;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine18Shown), MaxLength = 64)]
    public string MoveLine18 { get => Line(MoveLines, 17, 24); set { } }
    public bool MoveLine18Shown => MoveLines.Count > 17;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine19Shown), MaxLength = 64)]
    public string MoveLine19 { get => Line(MoveLines, 18, 24); set { } }
    public bool MoveLine19Shown => MoveLines.Count > 18;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine20Shown), MaxLength = 64)]
    public string MoveLine20 { get => Line(MoveLines, 19, 24); set { } }
    public bool MoveLine20Shown => MoveLines.Count > 19;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine21Shown), MaxLength = 64)]
    public string MoveLine21 { get => Line(MoveLines, 20, 24); set { } }
    public bool MoveLine21Shown => MoveLines.Count > 20;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine22Shown), MaxLength = 64)]
    public string MoveLine22 { get => Line(MoveLines, 21, 24); set { } }
    public bool MoveLine22Shown => MoveLines.Count > 21;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine23Shown), MaxLength = 64)]
    public string MoveLine23 { get => Line(MoveLines, 22, 24); set { } }
    public bool MoveLine23Shown => MoveLines.Count > 22;

    [Setting("", SubGroup = "Load order", VisibleWhen = nameof(MoveLine24Shown), MaxLength = 64)]
    public string MoveLine24 { get => Line(MoveLines, 23, 24); set { } }
    public bool MoveLine24Shown => MoveLines.Count > 23;

    #endregion

    [Setting("Full load order advice", Button = "Open in browser", Hint = "Opens the report's Load order tab: every move with its evidence, the suggested order to copy, a What if tool and your preferences.", SubGroup = "Load order", VisibleWhen = nameof(HasResult))]
    public Action OpenOrder => () =>
    {
        if (!_view.Open()) _view.Say("Could not open the report. Open Dr Feelgood report.html yourself from the report folder.");
    };

    #endregion


    #region What the scan cannot see

    [Setting("Always", Hint = Core.Scan.LimitsInGame, SubGroup = "What the scan cannot see", MaxLength = 64)]
    public string LimitsAlways { get => "Read the text on the left."; set { } }

    IReadOnlyList<string> LimitLines => _view.Shown?.Limits ?? [];

    [Setting("This scan", Hint = "Limits of the last scan in particular (read-only).", SubGroup = "What the scan cannot see", VisibleWhen = nameof(Limit1Shown), MaxLength = 64)]
    public string Limit1 { get => Line(LimitLines, 0, 8); set { } }
    public bool Limit1Shown => LimitLines.Count > 0;

    [Setting("", SubGroup = "What the scan cannot see", VisibleWhen = nameof(Limit2Shown), MaxLength = 64)]
    public string Limit2 { get => Line(LimitLines, 1, 8); set { } }
    public bool Limit2Shown => LimitLines.Count > 1;

    [Setting("", SubGroup = "What the scan cannot see", VisibleWhen = nameof(Limit3Shown), MaxLength = 64)]
    public string Limit3 { get => Line(LimitLines, 2, 8); set { } }
    public bool Limit3Shown => LimitLines.Count > 2;

    [Setting("", SubGroup = "What the scan cannot see", VisibleWhen = nameof(Limit4Shown), MaxLength = 64)]
    public string Limit4 { get => Line(LimitLines, 3, 8); set { } }
    public bool Limit4Shown => LimitLines.Count > 3;

    [Setting("", SubGroup = "What the scan cannot see", VisibleWhen = nameof(Limit5Shown), MaxLength = 64)]
    public string Limit5 { get => Line(LimitLines, 4, 8); set { } }
    public bool Limit5Shown => LimitLines.Count > 4;

    [Setting("", SubGroup = "What the scan cannot see", VisibleWhen = nameof(Limit6Shown), MaxLength = 64)]
    public string Limit6 { get => Line(LimitLines, 5, 8); set { } }
    public bool Limit6Shown => LimitLines.Count > 5;

    [Setting("", SubGroup = "What the scan cannot see", VisibleWhen = nameof(Limit7Shown), MaxLength = 64)]
    public string Limit7 { get => Line(LimitLines, 6, 8); set { } }
    public bool Limit7Shown => LimitLines.Count > 6;

    [Setting("", SubGroup = "What the scan cannot see", VisibleWhen = nameof(Limit8Shown), MaxLength = 64)]
    public string Limit8 { get => Line(LimitLines, 7, 8); set { } }
    public bool Limit8Shown => LimitLines.Count > 7;

    #endregion
}
