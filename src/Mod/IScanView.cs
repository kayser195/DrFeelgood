namespace DrFeelgood;

/// <summary>
/// What the page reads and presses: the scan runner in the game, a stand-in in the tests (so they can check every row the page shows).
/// </summary>
public interface IScanView
{
    /// <summary>The last result's view, or null.</summary>
    Snapshot? Shown { get; }

    /// <summary>Whether a scan runs now.</summary>
    bool Running { get; }

    /// <summary>What the scan does right now, or what happened last ("" when nothing).</summary>
    string Progress { get; }

    /// <summary>The current load order's stamp, null until worked out.</summary>
    string? CurrentStamp { get; }

    /// <summary>The report folder (fixed for the session).</summary>
    string Folder { get; }

    /// <summary>Works the current stamp out again, now and then.</summary>
    void RefreshStamp();

    /// <summary>Starts a scan.</summary>
    void Start();

    /// <summary>Cancels the scan.</summary>
    void Cancel();

    /// <summary>Opens the HTML report in the browser; false when it could not.</summary>
    bool Open();

    /// <summary>Tells the player something on the status rows (for example that the report could not be opened).</summary>
    void Say(string text);
}
