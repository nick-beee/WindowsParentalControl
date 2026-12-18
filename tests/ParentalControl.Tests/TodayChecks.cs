using System.Diagnostics;
using Microsoft.Data.Sqlite;
using ParentalControl.Core;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Core.Services;
using ParentalControl.Domain.PolicySync;

/// <summary>
/// Self-checks of change bedtime-extension (task 2.7): the table <c>today_overrides</c>, the field <c>breaksOffDate</c>
/// of a Policy Revision, and the schedule exception of a Bedtime Extension; and of change bonus-moves-today-end (task
/// 2.5): a grant that moves today's end. Program.cs calls them; a failed Debug.Assert
/// stops the run. The checks use their own data folder.
/// </summary>
internal static class TodayChecks
{
    private const string EnvName = "PARENTAL_CONTROL_DATA_DIR";
    private const string KidSid = "S-1-5-21-999999999-999999999-999999999-9971";

    public static void Run()
    {
        var mainDir = Environment.GetEnvironmentVariable(EnvName);
        var dir = Path.Combine(Path.GetTempPath(), "ParentalControlToday_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            Environment.SetEnvironmentVariable(EnvName, dir);
            DatabaseManager.Initialize();
            CheckTable(dir);
            CheckBedtime();
            CheckGrant();
            CheckRevision();
        }
        finally
        {
            Environment.SetEnvironmentVariable(EnvName, mainDir);
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(dir, true); } catch { }
        }
        Console.WriteLine("✅ Today overrides (bedtime-extension) Passed.");
    }

    /// <summary>The start creates the table; the repository stores and clears the day.</summary>
    private static void CheckTable(string dir)
    {
        using (var c = new SqliteConnection($"Data Source={Path.Combine(dir, "data.db")};Pooling=False"))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'today_overrides';";
            Debug.Assert(Convert.ToInt32(cmd.ExecuteScalar()) == 1, "2.7: the start should create the table today_overrides");
        }
        SqliteConnection.ClearAllPools();

        var kid = UserRepository.Upsert(KidSid, "TodayKid", true);
        var today = ControlTime.Current.Today;
        Debug.Assert(TodayOverrideRepository.GetBreaksOffDate(kid.Id) is null, "2.7: a new user should have no Breaks Off Today");
        TodayOverrideRepository.SetBreaksOffDate(kid.Id, today);
        Debug.Assert(TodayOverrideRepository.GetBreaksOffDate(kid.Id) == today, "2.7: the day should round-trip");
        DatabaseManager.Initialize();
        Debug.Assert(TodayOverrideRepository.GetBreaksOffDate(kid.Id) == today, "2.7: a second start should keep the day");
        TodayOverrideRepository.SetBreaksOffDate(kid.Id, null);
        Debug.Assert(TodayOverrideRepository.GetBreaksOffDate(kid.Id) is null, "2.7: null should clear the day");
    }

    /// <summary>Design D3: a Bedtime Extension keeps the minutes and the start of an exception, else it copies the day schedule.</summary>
    private static void CheckBedtime()
    {
        var kid = UserRepository.Upsert(KidSid, "TodayKid", true);
        var moment = ControlTime.Current.Read();
        LimitRepository.Upsert(new LimitConfig { UserId = kid.Id, DailyMinutes = 120, ScheduleStart = new(8, 0), ScheduleEnd = new(18, 0) });
        ScheduleRepository.SaveDaySchedule(new DaySchedule
        {
            UserId = kid.Id, DayOfWeek = moment.DayOfWeek, DailyMinutes = 90, ScheduleStart = new(14, 0), ScheduleEnd = new(19, 30),
        });
        ScheduleExceptionRepository.DeleteForUserAndDate(kid.Id, moment.Today);

        // Without an exception: the new exception copies the day schedule and moves only the end.
        var (item, refusal) = TodayCommands.Bedtime(kid, 30);
        var exception = ScheduleExceptionRepository.GetForDate(kid.Id, moment.Today);
        Debug.Assert(refusal == TodayRefusal.None && item is { End: { } end, Extended: true } && end == new TimeOnly(20, 0),
            "2.7: +30 on the day schedule 19:30 should give 20:00, refusal " + refusal);
        Debug.Assert(exception is { DailyMinutes: 90 } && exception.ScheduleStart == new TimeOnly(14, 0) && exception.ScheduleEnd == new TimeOnly(20, 0),
            "2.7: the new exception should copy 90 minutes and the start 14:00");
        Debug.Assert(ScheduleRepository.GetRegularLimit(kid.Id, moment.DayOfWeek) is { DailyMinutes: 90 } regular && regular.ScheduleEnd == new TimeOnly(19, 30),
            "2.7: the day schedule should not change");

        // With an exception: only its end moves.
        ScheduleExceptionRepository.Upsert(new ScheduleException
        {
            UserId = kid.Id, ExceptionDate = moment.Today, DailyMinutes = 150, ScheduleStart = new(10, 0), ScheduleEnd = new(20, 0), CreatedAt = DateTime.Now,
        });
        (item, refusal) = TodayCommands.Bedtime(kid, 60);
        exception = ScheduleExceptionRepository.GetForDate(kid.Id, moment.Today);
        Debug.Assert(refusal == TodayRefusal.None && exception is { DailyMinutes: 150 } && exception.ScheduleStart == new TimeOnly(10, 0)
            && exception.ScheduleEnd == new TimeOnly(21, 0), "2.7: +60 on the exception 150 / 10:00 to 20:00 should give 21:00 and keep the rest");

        // No end today, then a refusal at 23:59.
        (item, refusal) = TodayCommands.Bedtime(kid, null);
        Debug.Assert(refusal == TodayRefusal.None && item?.End == new TimeOnly(23, 59), "2.7: Kein Ende heute should give 23:59");
        (item, refusal) = TodayCommands.Bedtime(kid, 30);
        Debug.Assert(refusal == TodayRefusal.AlreadyNoEnd && item is null, "2.7: +30 at 23:59 should be refused");

        // An approval end that is earlier than today's end changes nothing.
        Debug.Assert(!TodayCommands.ExtendTo(kid.Id, new TimeOnly(21, 0)), "2.7: an earlier approval end should not move the end");

        // Without a limit and a schedule: a refusal.
        var other = UserRepository.Upsert("S-1-5-21-999999999-999999999-999999999-9972", "TodayOther", true);
        (item, refusal) = TodayCommands.Bedtime(other, 30);
        Debug.Assert(refusal == TodayRefusal.NoSchedule && ScheduleExceptionRepository.GetForDate(other.Id, moment.Today) is null,
            "2.7: a user without a schedule should be refused");

        // Breaks Off Today through the command.
        var breaks = TodayCommands.SetBreaksOff(kid, true);
        Debug.Assert(breaks.BreaksOff && TodayCommands.Item(kid).BreaksOff, "2.7: SetBreaksOff(true) should set the day");
        breaks = TodayCommands.SetBreaksOff(kid, false);
        Debug.Assert(!breaks.BreaksOff && TodayOverrideRepository.GetBreaksOffDate(kid.Id) is null, "2.7: SetBreaksOff(false) should clear the day");
    }

    /// <summary>
    /// Change bonus-moves-today-end (task 2.5): a grant of today whose time does not fit moves today's end to the Fitting
    /// End of the grant, counted once; a grant that fits and a grant of another day move no end.
    /// </summary>
    private static void CheckGrant()
    {
        var moment = ControlTime.Current.Read();
        if (moment.TimeOfDay > new TimeOnly(22, 50))
        {
            Console.WriteLine("ℹ️ Grant checks skipped: too late in the day for a window end after now.");
            return;
        }
        var user = UserRepository.Upsert("S-1-5-21-999999999-999999999-999999999-9973", "TodayGrant", true);
        var start = new TimeOnly(0, 0);
        var end = moment.TimeOfDay.AddMinutes(1);
        LimitRepository.Upsert(new LimitConfig { UserId = user.Id, DailyMinutes = 20, ScheduleStart = start, ScheduleEnd = end });
        ScheduleExceptionRepository.DeleteForUserAndDate(user.Id, moment.Today);
        // No Breaks: the default rule 45/10 would add a Break to the 50 minutes.
        BreakRepository.SetRule(user.Id, new ParentalControl.Domain.Breaks.BreakRule(false, 45, 10));

        // 20 minutes left and +30: the time ends at now + 50, the end of the grant is the end + 30 = now + 31, rounded up
        // to 5 (grant-moves-end-by-grant). A double count would give now + 80.
        var expected = TodayCommands.FitEnd(user.Id, moment.Today, 30);
        Debug.Assert(expected is { } e && e > end, "2.5: the time of +30 should not fit before the end " + end);
        var moved = TodayCommands.GrantToday(user.Id, moment.Today, 30);
        var exception = ScheduleExceptionRepository.GetForDate(user.Id, moment.Today);
        Debug.Assert(moved == expected, $"2.5: the grant should move the end to {expected}, moved {moved}");
        Debug.Assert(exception is { DailyMinutes: 20 } && exception.ScheduleStart == start && exception.ScheduleEnd == expected,
            "2.5: the exception of today should keep 20 minutes and the start and have the Fitting End");
        Debug.Assert(UsageRepository.GetUsage(user.Id, moment.Today)?.BonusMinutes == 30, "2.5: the grant should add 30 Bonus Minutes once");
        Debug.Assert(expected!.Value <= moment.TimeOfDay.AddMinutes(55), "2.5: the Fitting End should count the grant once");
        Debug.Assert(expected.Value <= end.AddMinutes(35), "grant-moves-end-by-grant: the end should move only by the grant");

        // A grant that fits (20 + 30 + 5 minutes before 23:58): no new end.
        LimitRepository.Upsert(new LimitConfig { UserId = user.Id, DailyMinutes = 20, ScheduleStart = start, ScheduleEnd = new TimeOnly(23, 58) });
        ScheduleExceptionRepository.DeleteForUserAndDate(user.Id, moment.Today);
        moved = TodayCommands.GrantToday(user.Id, moment.Today, 5);
        Debug.Assert(moved is null && ScheduleExceptionRepository.GetForDate(user.Id, moment.Today) is null,
            "2.5: a grant that fits should move no end");

        // No daily allowance below 1440 minutes (grant-moves-end-by-grant D3): the end moves by the grant, to the end + 30
        // rounded up to 5.
        LimitRepository.Upsert(new LimitConfig { UserId = user.Id, DailyMinutes = 1440, ScheduleStart = start, ScheduleEnd = end });
        ScheduleExceptionRepository.DeleteForUserAndDate(user.Id, moment.Today);
        var noAllowance = TodayCommands.FitEnd(user.Id, moment.Today, 30);
        moved = TodayCommands.GrantToday(user.Id, moment.Today, 30);
        Debug.Assert(moved is { } m && m == noAllowance && m >= end.AddMinutes(30) && m <= end.AddMinutes(35),
            $"grant-moves-end-by-grant: a grant without a daily allowance should move the end by the grant, moved {moved}");
        Debug.Assert(ScheduleExceptionRepository.GetForDate(user.Id, moment.Today)?.ScheduleEnd == moved,
            "grant-moves-end-by-grant: the exception of today should have the moved end");
        ScheduleExceptionRepository.DeleteForUserAndDate(user.Id, moment.Today);

        // A grant of another day: only the bonus of that day.
        var yesterday = moment.Today.AddDays(-1);
        LimitRepository.Upsert(new LimitConfig { UserId = user.Id, DailyMinutes = 20, ScheduleStart = start, ScheduleEnd = end });
        moved = TodayCommands.GrantToday(user.Id, yesterday, 30);
        Debug.Assert(moved is null && ScheduleExceptionRepository.GetForDate(user.Id, moment.Today) is null
            && ScheduleExceptionRepository.GetForDate(user.Id, yesterday) is null, "2.5: a grant of yesterday should move no end");
        Debug.Assert(UsageRepository.GetUsage(user.Id, yesterday)?.BonusMinutes == 30, "2.5: the grant of yesterday should add its bonus");

        // Server Mode (design D7): the schedule belongs to the Policy Server, so a grant on the PC only adds the bonus.
        using var key = System.Security.Cryptography.ECDsa.Create(System.Security.Cryptography.ECCurve.NamedCurves.nistP256);
        ServerLinkRepository.Save(new ServerLink("https://policy.test:8443", "today-grant-device", key.ExportSubjectPublicKeyInfo(), null));
        try
        {
            var bonusBefore = UsageRepository.GetUsage(user.Id, moment.Today)?.BonusMinutes ?? 0;
            moved = TodayCommands.GrantToday(user.Id, moment.Today, 30);
            Debug.Assert(moved is null && ScheduleExceptionRepository.GetForDate(user.Id, moment.Today) is null,
                "2.5: a grant in Server Mode should move no end");
            Debug.Assert(UsageRepository.GetUsage(user.Id, moment.Today)?.BonusMinutes == bonusBefore + 30,
                "2.5: a grant in Server Mode should add the bonus");
        }
        finally
        {
            ServerLinkRepository.Delete();
        }
    }

    /// <summary>Design D4: a revision with <c>breaksOffDate</c> stores the day, a revision without it clears it.</summary>
    private static void CheckRevision()
    {
        var kid = UserRepository.Upsert(KidSid, "TodayKid", true);
        var today = ControlTime.Current.Today;
        ServerLinkRepository.Save(new ServerLink("https://today.test", "dev-today", new byte[] { 1 }, null));
        try
        {
            var content = PolicyContentReader.Read(today);
            var user = content.Users.Single(u => u.Sid == KidSid);
            Debug.Assert(user.BreaksOffDate is null, "2.7: the policy of the PC should have no breaksOffDate");

            var withDay = content with { Users = content.Users.Select(u => u.Sid == KidSid ? u with { BreaksOffDate = today } : u).ToList() };
            var applied = PolicyRevisionStore.Apply(new PolicyRevisionDocument("dev-today", 1, DateTimeOffset.UtcNow, withDay));
            Debug.Assert(applied.Revision == 1, "2.7: the revision with breaksOffDate should apply");
            Debug.Assert(TodayOverrideRepository.GetBreaksOffDate(kid.Id) == today, "2.7: the revision should store breaksOffDate");
            Debug.Assert(PolicyContentReader.Read(today).Users.Single(u => u.Sid == KidSid).BreaksOffDate == today,
                "2.7: the policy of the PC should report the day");
            Debug.Assert(PolicyContentReader.Read(today.AddDays(1)).Users.Single(u => u.Sid == KidSid).BreaksOffDate is null,
                "2.7: a day before today should not be in the policy");

            applied = PolicyRevisionStore.Apply(new PolicyRevisionDocument("dev-today", 2, DateTimeOffset.UtcNow, content));
            Debug.Assert(applied.Revision == 2 && TodayOverrideRepository.GetBreaksOffDate(kid.Id) is null,
                "2.7: a revision without breaksOffDate should clear the day");
        }
        finally
        {
            ServerLinkRepository.Delete();
        }
    }
}
