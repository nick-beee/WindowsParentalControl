using System.Diagnostics;
using ParentalControl.Core.Data;
using ParentalControl.Core.Services;
using ParentalControl.Domain.Categories;
using ParentalControl.Service;

/// <summary>
/// Self-checks of #133 (category-breaks, task 8.15): the stored Foreground Window exes, their restore after a service
/// start, the delete of the older days and the user delete. Program.cs calls them; a failed Debug.Assert stops the run.
/// </summary>
internal static class ForegroundHistoryChecks
{
    private static readonly Serilog.ILogger Logger = new Serilog.LoggerConfiguration().CreateLogger();
    private const string Game = @"C:\Games\TestGame\TestGame.exe";

    public static void Run()
    {
        var sid = "S-1-5-21-999999999-999999999-999999999-9133";
        var kid = UserRepository.Upsert(sid, "HistoryKid", true);
        var today = new DateOnly(2031, 5, 20);
        var yesterday = today.AddDays(-1);

        ForegroundHistoryRepository.Add(kid.Id, today, Game);
        ForegroundHistoryRepository.Add(kid.Id, today, Game.ToUpperInvariant()); // same path: no second row
        ForegroundHistoryRepository.Add(kid.Id, yesterday, @"C:\Games\Old\Old.exe");
        ForegroundHistoryRepository.Add(kid.Id, today.AddDays(1), @"C:\Games\Next\Next.exe");
        var day = ForegroundHistoryRepository.GetDay(today);
        Debug.Assert(day.TryGetValue(kid.Id, out var paths) && paths.Count == 1 && paths[0] == Game,
            "#133: a path should be stored one time per user and day, letter case ignored");

        // The service start: a new history (empty, as after a restart) gets the stored paths of today.
        var history = new ForegroundHistory();
        var enforcer = new CategoryEnforcer(new SessionTracker(Logger), history, new TelegramBotService(Logger), Logger);
        try
        {
            Debug.Assert(!history.WasForeground(kid.Id, today, Game), "#133: a new history should be empty");
            enforcer.RestoreForegroundHistory(today);
            Debug.Assert(history.WasForeground(kid.Id, today, Game), "#133: the stored path should be a candidate after the restore");
            Debug.Assert(!history.WasForeground(kid.Id, yesterday, @"C:\Games\Old\Old.exe"), "#133: a path of another day should not be restored");
            Debug.Assert(ForegroundHistoryRepository.GetDay(yesterday).Count == 0, "#133: the restore should delete the rows of the older days");
            Debug.Assert(ForegroundHistoryRepository.GetDay(today.AddDays(1)).ContainsKey(kid.Id), "#133: the restore should keep the rows of a later day");
            Debug.Assert(history.Record(kid.Id, today, Game) == ForegroundRecord.Recorded, "#133: a restored path should not be new");
        }
        finally
        {
            enforcer.Dispose();
        }

        UserRepository.DeleteBySid(sid);
        Debug.Assert(ForegroundHistoryRepository.GetDay(today).GetValueOrDefault(kid.Id) is null,
            "#133: the user delete should delete the stored Foreground history");
        Console.WriteLine("✅ Foreground history survives a service restart (#133) Passed.");
    }
}
