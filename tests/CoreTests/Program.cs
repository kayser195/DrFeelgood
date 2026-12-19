using CoreTests;

// Runs every test (or those whose name contains the first argument); the exit code is the number of failed checks.
// "--page <report.json>" instead prints every row the game page would show for that report, and its longest line.
if (args is ["--page", var report]) return PageTests.Print(report);
var checks = new Checks();
foreach (var (name, test) in ConflictTests.All.Concat(LoadTests.All).Concat(ScanTests.All).Concat(PageTests.All).Concat(GroupTests.All).Concat(OrderTests.All).Concat(SummaryTests.All))
{
    if (args.Length > 0 && !name.Contains(args[0], StringComparison.OrdinalIgnoreCase)) continue;
    Console.WriteLine($"== {name}");
    try
    {
        test(checks);
    }
    catch (Exception e)
    {
        checks.That(false, $"{name} threw", e.ToString());
    }
}
Console.WriteLine();
Console.WriteLine($"{checks.Passed} passed, {checks.Failed} failed");
return checks.Failed;

namespace CoreTests
{
    /// <summary>
    /// Counts checks and prints failures.
    /// </summary>
    sealed class Checks
    {
        public int Passed { get; private set; }
        public int Failed { get; private set; }

        public void That(bool ok, string what, string? detail = null)
        {
            if (ok)
            {
                Passed++;
                return;
            }
            Failed++;
            Console.WriteLine($"  FAIL {what}" + (detail is null ? "" : $"\n       {detail}"));
        }
    }
}
