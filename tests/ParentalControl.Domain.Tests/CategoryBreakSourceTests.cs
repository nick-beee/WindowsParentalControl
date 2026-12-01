using System.Text.RegularExpressions;

namespace ParentalControl.Domain.Tests;

/// <summary>
/// A static scan of the service for change category-breaks (tasks 4.2, 4.3): the only caller of <c>AddPlay</c> is the
/// probe host, next to its one call of <c>UsageLedger.AddCategory</c>; the tick runs the Category Break check after the
/// session Break and before the category check, and an error in it fails the tick; and the Category Break code never
/// closes or kills a process (the hard rule of CLAUDE.md).
/// </summary>
public class CategoryBreakSourceTests
{
    private static string Read(string path) => File.ReadAllText(Path.Combine(RepoRoot(), path));

    [Fact]
    public void Only_the_probe_host_calls_AddPlay_next_to_AddCategory()
    {
        var callers = Directory.EnumerateFiles(Path.Combine(RepoRoot(), "src"), "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            // A call of the enforcer (not of the pure planner inside the enforcer).
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"(?<!CategoryBreakPlanner)\.AddPlay\("))
            .Select(f => Path.GetFileName(f))
            .ToList();
        Assert.Equal(["SessionProbeHost.cs"], callers);

        var host = Read("src/ParentalControl.Service/SessionProbeHost.cs");
        Assert.Single(Regex.Matches(host, @"\.AddPlay\("));
        Assert.Single(Regex.Matches(host, @"_ledger\.AddCategory\("));
        var add = host.IndexOf("_ledger.AddCategory(", StringComparison.Ordinal);
        var play = host.IndexOf("CategoryBreaks.AddPlay(", StringComparison.Ordinal);
        Assert.True(play > add && host[add..play].Count(c => c == ';') == 1, "AddPlay should follow AddCategory with the same minutes");
        Assert.Contains("CategoryBreaks.AddPlay(userId, category, minutes)", host);
        Assert.Contains("_ledger.AddCategory(userId, today, category, minutes)", host);
    }

    [Fact]
    public void Tick_runs_the_Category_Break_check_between_the_session_Break_and_the_category_check()
    {
        var worker = Read("src/ParentalControl.Service/UsageMonitorWorker.cs");
        var limits = worker.IndexOf("if (!CheckLimits())", StringComparison.Ordinal);
        var sessionBreak = worker.IndexOf("_breakEnforcer.Tick(_sessionTracker);", StringComparison.Ordinal);
        var categoryBreak = worker.IndexOf("_categoryEnforcer.CategoryBreaks.Tick();", StringComparison.Ordinal);
        var category = worker.IndexOf("_categoryEnforcer.Tick();", StringComparison.Ordinal);
        Assert.True(limits > 0 && limits < sessionBreak && sessionBreak < categoryBreak && categoryBreak < category,
            "The order should be the limits, the session Break, the Category Breaks, the categories");

        // An error of the Category Break check fails the tick (fail closed into the Storage Lockdown count).
        var block = worker[categoryBreak..category];
        Assert.Contains("readFailed = true;", block);
        Assert.Contains("ReportFailure(CategoryBreakCheckOperation", block);
    }

    [Fact]
    public void Category_Break_code_never_closes_or_kills_a_process()
    {
        foreach (var file in new[] { "src/ParentalControl.Service/CategoryBreakEnforcer.cs", "src/ParentalControl.Domain/Breaks/CategoryBreakPlanner.cs" })
        {
            var text = Read(file);
            Assert.DoesNotMatch(@"\.Kill\(|TerminateProcess|CloseMainWindow|ForceLogoff|BlockEnforcer|LockSession", text);
        }
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "build.ps1")) && Directory.Exists(Path.Combine(dir.FullName, "src")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException($"Cannot find the repository above {AppContext.BaseDirectory}.");
    }
}
