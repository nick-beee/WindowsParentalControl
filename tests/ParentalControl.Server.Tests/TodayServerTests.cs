using System.Net;
using System.Text.Json;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Domain.Schedule;
using ParentalControl.Server.Devices;
using ParentalControl.Server.Policy;
using ParentalControl.Server.Telegram;

namespace ParentalControl.Server.Tests;

/// <summary>
/// Change bedtime-extension, tasks 3.1 to 3.6: the today routes of a device, the field <c>breaksOffDate</c> in the revision
/// and the Pairing, the extra choice of a Grace Request card, <c>/heute</c>, and the Break Plan finding of design D11.
/// </summary>
public class TodayServerTests
{
    /// <summary>19:30 in the Control Time Zone of the fake PC (UTC+1 in December).</summary>
    private static readonly DateTimeOffset Evening = new(2026, 12, 1, 18, 30, 0, TimeSpan.Zero);

    private const string BothFeatures = PolicyFeatures.BreaksOffToday + "," + PolicyFeatures.CategoryBreaks;

    private static DateOnly Today(ServerFixture server) => DeviceClock.ZoneOf(FakePc.Zone).Today(server.Time.GetUtcNow());

    private static async Task<(ServerFixture Server, HttpClient Admin, FakePc Pc)> StartAsync(bool bot = false, DateTimeOffset? at = null,
        PolicyContent? policy = null)
    {
        var server = await ServerFixture.StartAsync();
        if (at is { } time)
            server.Time.SetUtcNow(time);
        var admin = await AdminSide.SignInAsync(server);
        if (bot)
            await TelegramSide.SetUpBotAsync(server, admin);
        var pc = await AdminSide.PairAsync(server, admin, policy: policy);
        return (server, admin, pc);
    }

    /// <summary>The Kid with only a base limit (no day schedule, no exception) and the given Break Rule.</summary>
    private static PolicyUserRow SetUp(ServerFixture server, FakePc pc, int dailyMinutes, string start = "08:00", string end = "20:00",
        bool breaksOn = false)
    {
        return server.Database.Write(db =>
        {
            var user = PolicyRepository.GetUserBySid(db, pc.DeviceId, FakePc.KidSid)!;
            db.Execute("DELETE FROM schedule_days WHERE user_id = $id", ("$id", user.Id));
            db.Execute("DELETE FROM schedule_exceptions WHERE user_id = $id", ("$id", user.Id));
            PolicyRepository.SetLimit(db, user.Id, new PolicyLimit(dailyMinutes, start, end));
            PolicyRepository.SetBreakRule(db, user.Id, new PolicyBreakRule(breaksOn, 45, 10), server.Time.GetUtcNow());
            return user;
        });
    }

    private static string TodayPath(FakePc pc, long userId, string action) => AdminSide.DevicePath(pc, $"/today/{userId}/{action}");

    private static async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(HttpClient admin, string path, object body)
    {
        var response = await admin.PostAsync(path, ServerFixture.Json(body));
        return (response.StatusCode, await ServerFixture.ReadJsonAsync(response));
    }

    private static PolicyScheduleException? ExceptionOfToday(ServerFixture server, FakePc pc) =>
        AdminSide.NewestDocument(server, pc).Policy.Users.Single(u => u.Sid == FakePc.KidSid).ScheduleExceptions
            .SingleOrDefault(e => e.Date == Today(server));

    private static PolicyUser KidOfNewestRevision(ServerFixture server, FakePc pc) =>
        AdminSide.NewestDocument(server, pc).Policy.Users.Single(u => u.Sid == FakePc.KidSid);

    // ── 3.2 The routes ──

    [Fact]
    public async Task Bedtime_plus_30_writes_the_exception_of_today_and_a_new_revision()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var user = SetUp(server, pc, 90);
        var before = AdminSide.NewestRevision(server, pc);

        var (status, body) = await PostAsync(admin, TodayPath(pc, user.Id, "bedtime"), new { addMinutes = 30 });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(["userId", "username", "date", "scheduleStart", "scheduleEnd", "normalEnd", "extended", "breaksOff", "breaksFeature"],
            body.EnumerateObject().Select(p => p.Name));
        Assert.Equal("20:30", body.GetProperty("scheduleEnd").GetString());
        Assert.Equal("20:00", body.GetProperty("normalEnd").GetString());
        Assert.True(body.GetProperty("extended").GetBoolean());
        Assert.Equal(before + 1, AdminSide.NewestRevision(server, pc));
        Assert.Equal(new PolicyScheduleException(Today(server), 90, "08:00", "20:30"), ExceptionOfToday(server, pc));
        Assert.Equal(new PolicyLimit(90, "08:00", "20:00"), KidOfNewestRevision(server, pc).Limit);
        Assert.Equal(1, AdminSide.AuditCount(server, "bedtime"));

        var list = await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/today"));
        Assert.Equal("20:30", Assert.Single(list.EnumerateArray()).GetProperty("scheduleEnd").GetString());
    }

    [Fact]
    public async Task Bedtime_keeps_the_minutes_and_the_start_of_an_existing_exception()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var user = SetUp(server, pc, 90);
        server.Database.Write(db => PolicyRepository.UpsertScheduleException(db, user.Id,
            new PolicyScheduleException(Today(server), 150, "10:00", "20:00"), server.Time.GetUtcNow()));

        var (status, _) = await PostAsync(admin, TodayPath(pc, user.Id, "bedtime"), new { addMinutes = 60 });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(new PolicyScheduleException(Today(server), 150, "10:00", "21:00"), ExceptionOfToday(server, pc));
    }

    [Fact]
    public async Task No_end_gives_23_59_and_a_second_command_is_refused_without_a_revision()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var user = SetUp(server, pc, 90);

        var (status, body) = await PostAsync(admin, TodayPath(pc, user.Id, "bedtime"), new { noEnd = true });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("23:59", body.GetProperty("scheduleEnd").GetString());
        var revision = AdminSide.NewestRevision(server, pc);

        (status, body) = await PostAsync(admin, TodayPath(pc, user.Id, "bedtime"), new { addMinutes = 30 });
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal(TodayTelegramTexts.AlreadyNoEnd, body.GetProperty("error").GetString());
        Assert.Equal(revision, AdminSide.NewestRevision(server, pc));
    }

    [Fact]
    public async Task Bedtime_refuses_a_user_without_a_schedule_a_bad_value_and_an_unknown_user()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var user = SetUp(server, pc, 90);

        var (status, body) = await PostAsync(admin, TodayPath(pc, user.Id, "bedtime"), new { addMinutes = 45 });
        Assert.Equal(HttpStatusCode.BadRequest, status);
        (status, body) = await PostAsync(admin, TodayPath(pc, 999999, "bedtime"), new { addMinutes = 30 });
        Assert.Equal(HttpStatusCode.NotFound, status);

        server.Database.Write(db => db.Execute("DELETE FROM limits WHERE user_id = $id", ("$id", user.Id)));
        (status, body) = await PostAsync(admin, TodayPath(pc, user.Id, "bedtime"), new { addMinutes = 30 });
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal(TodayTelegramTexts.NoSchedule, body.GetProperty("error").GetString());
        Assert.Null(server.Database.Read(db => PolicyRepository.ScheduleExceptions(db, user.Id, Today(server))).FirstOrDefault());
    }

    [Fact]
    public async Task Breaks_off_needs_the_feature_and_goes_into_the_revision_of_today_only()
    {
        // 19:30: the day changes in 4.5 hours, before the admin session ends.
        var (server, admin, pc) = await StartAsync(at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var user = SetUp(server, pc, 90, breaksOn: true);
        var revision = AdminSide.NewestRevision(server, pc);

        // A PC without the feature: refused, nothing changes.
        var (status, body) = await PostAsync(admin, TodayPath(pc, user.Id, "breaks"), new { off = true });
        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Equal(TodayTelegramTexts.FeatureMissing, body.GetProperty("error").GetString());
        Assert.Equal(revision, AdminSide.NewestRevision(server, pc));
        var today = Assert.Single((await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/today"))).EnumerateArray());
        Assert.False(today.GetProperty("breaksFeature").GetBoolean());

        // The PC names the feature in its poll.
        Assert.Equal(HttpStatusCode.OK, (await pc.PollAsync(0, BothFeatures)).StatusCode);
        (status, body) = await PostAsync(admin, TodayPath(pc, user.Id, "breaks"), new { off = true });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(body.GetProperty("breaksOff").GetBoolean());
        Assert.True(body.GetProperty("breaksFeature").GetBoolean());
        var kid = KidOfNewestRevision(server, pc);
        Assert.Equal(Today(server), kid.BreaksOffDate);
        Assert.Equal(new PolicyBreakRule(true, 45, 10), kid.BreakRule);
        var breaks = Assert.Single((await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/breaks"))).EnumerateArray());
        Assert.True(breaks.GetProperty("offToday").GetBoolean());
        Assert.True(breaks.GetProperty("enabled").GetBoolean());
        var categories = Assert.Single((await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/category-breaks"))).EnumerateArray());
        Assert.True(categories.GetProperty("offToday").GetBoolean());

        // The next day: the revision has no day, and the route shows the rules on.
        server.Time.Advance(TimeSpan.FromHours(5));
        await PostAsync(admin, TodayPath(pc, user.Id, "bedtime"), new { addMinutes = 30 });
        Assert.Null(KidOfNewestRevision(server, pc).BreaksOffDate);
        breaks = Assert.Single((await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/breaks"))).EnumerateArray());
        Assert.False(breaks.GetProperty("offToday").GetBoolean());
    }

    [Fact]
    public async Task Breaks_on_again_clears_the_day_also_without_the_feature()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var user = SetUp(server, pc, 90, breaksOn: true);
        server.Database.Write(db => PolicyRepository.SetBreaksOffDate(db, user.Id, Today(server)));

        var (status, body) = await PostAsync(admin, TodayPath(pc, user.Id, "breaks"), new { off = false });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(body.GetProperty("breaksOff").GetBoolean());
        Assert.Null(KidOfNewestRevision(server, pc).BreaksOffDate);
        (status, body) = await PostAsync(admin, TodayPath(pc, user.Id, "breaks"), new { });
        Assert.Equal(HttpStatusCode.BadRequest, status);
    }

    [Fact]
    public async Task The_Pairing_stores_the_day_of_the_PC()
    {
        var today = DeviceClock.ZoneOf(FakePc.Zone).Today(ServerFixture.Start);
        var sample = FakePc.SamplePolicy(new DateOnly(2026, 12, 3));
        var policy = sample with { Users = sample.Users.Select(u => u.Sid == FakePc.KidSid ? u with { BreaksOffDate = today } : u).ToList() };
        var (server, admin, pc) = await StartAsync(policy: policy);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;

        Assert.Equal(today, KidOfNewestRevision(server, pc).BreaksOffDate);
        Assert.Null(AdminSide.NewestDocument(server, pc).Policy.Users.Single(u => u.Sid == FakePc.ParentSid).BreaksOffDate);
    }

    // ── 3.3 The extra choice of a Grace Request card ──

    /// <summary>Posts the request, sends its card and returns the card.</summary>
    private static async Task<BotCall> CardAsync(ServerFixture server, FakePc pc, DeviceGraceRequest request)
    {
        await TelegramSide.PostRequestAsync(pc, request);
        await TelegramSide.SendAsync(server);
        var card = server.BotApi.Sent.Last();
        server.BotApi.ClearCalls();
        return card;
    }

    // ── bonus-moves-today-end: each approval moves today's end when its time does not fit ──

    [Fact]
    public async Task A_card_near_the_end_shows_the_end_on_each_button_that_moves_it()
    {
        var (server, admin, pc) = await StartAsync(bot: true, at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        // 30 minutes left at 19:30: +30 needs 20:30, +15 needs 20:15; the end is 20:00.
        SetUp(server, pc, 30);

        var card = await CardAsync(server, pc, TelegramSide.Extension(1, 30));

        Assert.Equal(["✅ +30 Min. (bis 20:30)", "✅ +15 Min. (bis 20:15)", "❌ Ablehnen"], card.Buttons.Select(b => b.Label));
        // Each button is its own row.
        Assert.Equal(3, card.Body["reply_markup"]!["inline_keyboard"]!.AsArray().Count);
        Assert.All(card.Buttons, b => Assert.Matches("^t:[0-9]+:[a-z0-9]+$", b.Data));
        Assert.DoesNotContain(card.Buttons, b => b.Label.Contains("und bis", StringComparison.Ordinal));
        Assert.Contains("⏰ Heute ist um 20:00 Uhr Schluss. Eine Zustimmung verschiebt das Ende, damit die Zeit reicht.", card.Text);
    }

    [Fact]
    public async Task A_card_with_time_that_fits_has_no_end_on_the_buttons()
    {
        var (server, admin, pc) = await StartAsync(bot: true, at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        SetUp(server, pc, 30, end: "22:00");

        var card = await CardAsync(server, pc, TelegramSide.Extension(1, 30));

        Assert.Equal(["✅ +30 Min. erlauben", "✅ +15 Min. erlauben", "❌ Ablehnen"], card.Buttons.Select(b => b.Label));
        Assert.DoesNotContain("Schluss", card.Text);
    }

    [Fact]
    public async Task A_plain_approval_that_does_not_fit_moves_the_end_in_one_revision()
    {
        var (server, admin, pc) = await StartAsync(bot: true, at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        SetUp(server, pc, 30);
        var card = await CardAsync(server, pc, TelegramSide.Extension(1, 30));
        var revision = AdminSide.NewestRevision(server, pc);

        await TelegramSide.TapAsync(server, card, "+30 Min.");

        Assert.Equal(revision + 1, AdminSide.NewestRevision(server, pc));
        var document = AdminSide.NewestDocument(server, pc);
        Assert.Equal(30, Assert.Single(document.Policy.BonusGrants).Minutes);
        // The grant counts once: 19:30 + 30 left + 30 = 20:30, not 21:00.
        Assert.Equal(new PolicyScheduleException(Today(server), 30, "08:00", "20:30"), ExceptionOfToday(server, pc));
        Assert.Equal("approved", (string)server.Database.Read(db => db.Scalar("SELECT state FROM grace_requests"))!);
        Assert.Equal(1L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM request_decisions")));
        Assert.Contains("+30 Min. und bis 20:30 Uhr erlaubt!", TelegramSide.Answers(server));
        var edit = Assert.Single(TelegramSide.Edits(server));
        Assert.Contains("⏰ Heute ist um 20:00 Uhr Schluss.", edit);
        Assert.Contains("✅ Erlaubt: +30 Min. und heute bis 20:30 Uhr", edit);
        Assert.Equal(1, AdminSide.AuditCount(server, "telegram." + RequestDecisionKinds.ApprovedMinutes));
    }

    [Fact]
    public async Task A_smaller_option_moves_the_end_to_its_own_fitting_end()
    {
        var (server, admin, pc) = await StartAsync(bot: true, at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        SetUp(server, pc, 30);
        var card = await CardAsync(server, pc, TelegramSide.Extension(1, 30));

        await TelegramSide.TapAsync(server, card, "+15 Min.");

        Assert.Equal(15, Assert.Single(AdminSide.NewestDocument(server, pc).Policy.BonusGrants).Minutes);
        Assert.Equal(new PolicyScheduleException(Today(server), 30, "08:00", "20:15"), ExceptionOfToday(server, pc));
    }

    [Fact]
    public async Task A_late_tap_uses_the_time_of_the_tap()
    {
        var (server, admin, pc) = await StartAsync(bot: true, at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        SetUp(server, pc, 30);
        var card = await CardAsync(server, pc, TelegramSide.Extension(1, 30));

        // The child did not use the PC in the 40 minutes (no new usage): the tap at 20:10 is after the end, so the grant
        // counts from the tap: 20:10 + 30 = 20:40, not the 20:30 of the label.
        server.Time.Advance(TimeSpan.FromMinutes(40));
        await TelegramSide.TapAsync(server, card, "+30 Min.");

        Assert.Equal(new PolicyScheduleException(Today(server), 30, "08:00", "20:40"), ExceptionOfToday(server, pc));
        Assert.Contains("+30 Min. und bis 20:40 Uhr erlaubt!", TelegramSide.Answers(server));
    }

    [Fact]
    public async Task A_tap_when_the_end_is_already_later_gives_only_the_bonus()
    {
        var (server, admin, pc) = await StartAsync(bot: true, at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var user = SetUp(server, pc, 30);
        var card = await CardAsync(server, pc, TelegramSide.Extension(1, 30));
        var (status, body) = await PostAsync(admin, TodayPath(pc, user.Id, "bedtime"), new { addMinutes = 60 });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("21:00", body.GetProperty("scheduleEnd").GetString());

        await TelegramSide.TapAsync(server, card, "+30 Min.");

        Assert.Equal(new PolicyScheduleException(Today(server), 30, "08:00", "21:00"), ExceptionOfToday(server, pc));
        Assert.Single(AdminSide.NewestDocument(server, pc).Policy.BonusGrants);
        Assert.Contains("✅ Erlaubt: +30 Min. (beantwortet", Assert.Single(TelegramSide.Edits(server)));
    }

    [Fact]
    public async Task The_approval_that_fits_keeps_the_end()
    {
        var (server, admin, pc) = await StartAsync(bot: true, at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        SetUp(server, pc, 30, end: "22:00");
        var card = await CardAsync(server, pc, TelegramSide.Extension(1, 30));
        var revision = AdminSide.NewestRevision(server, pc);

        await TelegramSide.TapAsync(server, card, "+30 Min. erlauben");

        Assert.Equal(revision + 1, AdminSide.NewestRevision(server, pc));
        Assert.Null(ExceptionOfToday(server, pc));
        Assert.Single(AdminSide.NewestDocument(server, pc).Policy.BonusGrants);
        Assert.Contains("+30 Min. erlaubt!", TelegramSide.Answers(server));
    }

    [Fact]
    public async Task No_end_today_changes_nothing()
    {
        var (server, admin, pc) = await StartAsync(bot: true, at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        SetUp(server, pc, 30, end: "23:59");
        var card = await CardAsync(server, pc, TelegramSide.Extension(1, 60));
        Assert.DoesNotContain(card.Buttons, b => b.Label.Contains("(bis", StringComparison.Ordinal));

        await TelegramSide.TapAsync(server, card, "+60 Min.");

        Assert.Null(ExceptionOfToday(server, pc));
        Assert.Equal(60, Assert.Single(AdminSide.NewestDocument(server, pc).Policy.BonusGrants).Minutes);
    }

    [Fact]
    public async Task The_extra_row_of_an_old_card_is_a_plain_approval()
    {
        var (server, admin, pc) = await StartAsync(bot: true, at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        SetUp(server, pc, 30);
        var card = await CardAsync(server, pc, TelegramSide.Extension(1, 30));
        // A card of change bedtime-extension: its ticket has the option x<HHmm> of the extra row and the marker e<HHmm>.
        var ticketId = long.Parse(card.Buttons[0].Data.Split(':')[1], System.Globalization.CultureInfo.InvariantCulture);
        server.Database.Write(db => db.Execute("UPDATE telegram_tickets SET options = $o WHERE ticket_id = $id",
            ("$o", JsonSerializer.Serialize(new[] { "m30", "m15", "x2030", "e2000", "dm" })), ("$id", ticketId)));

        server.BotApi.QueueCallback(TelegramSide.ParentChat, TelegramSide.MessageId(server, card), $"t:{ticketId}:x2030");
        await TelegramSide.PollAsync(server);

        Assert.Equal(30, Assert.Single(AdminSide.NewestDocument(server, pc).Policy.BonusGrants).Minutes);
        Assert.Equal(new PolicyScheduleException(Today(server), 30, "08:00", "20:30"), ExceptionOfToday(server, pc));

        // The marker is not a button.
        var before = AdminSide.NewestRevision(server, pc);
        server.BotApi.QueueCallback(TelegramSide.ParentChat, TelegramSide.MessageId(server, card), $"t:{ticketId}:e2000");
        await TelegramSide.PollAsync(server);
        Assert.Equal(before, AdminSide.NewestRevision(server, pc));
    }

    [Fact]
    public async Task A_grant_of_another_day_moves_no_end()
    {
        var (server, admin, pc) = await StartAsync(at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var user = SetUp(server, pc, 30);

        var (grantId, moved) = server.Database.Write(db => ServerToday.Grant(db, DeviceRepository.Get(db, pc.DeviceId)!, user,
            Today(server).AddDays(-1), 30, server.Time.GetUtcNow()));

        Assert.NotEmpty(grantId);
        Assert.Null(moved);
        Assert.Equal(new TimeOnly(20, 0), server.Database.Read(db => ServerToday.Current(db, user.Id, Today(server)))!.End);
        Assert.Empty(server.Database.Read(db => PolicyRepository.ScheduleExceptions(db, user.Id, Today(server).AddDays(-1))));
    }

    [Fact]
    public async Task The_web_admin_grant_moves_the_end_in_the_same_revision_and_names_it()
    {
        var (server, admin, pc) = await StartAsync(at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var user = SetUp(server, pc, 30);
        var revision = AdminSide.NewestRevision(server, pc);

        var (status, body) = await PostAsync(admin, AdminSide.DevicePath(pc, "/grant"), new { userId = user.Id, minutes = 30 });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("20:30", body.GetProperty("todayEnd").GetString());
        Assert.Equal(revision + 1, AdminSide.NewestRevision(server, pc));
        Assert.Equal(30, Assert.Single(AdminSide.NewestDocument(server, pc).Policy.BonusGrants).Minutes);
        Assert.Equal(new PolicyScheduleException(Today(server), 30, "08:00", "20:30"), ExceptionOfToday(server, pc));
    }

    [Fact]
    public async Task The_web_admin_grant_with_unused_time_moves_the_end_only_by_the_grant()
    {
        // grant-moves-end-by-grant: 120 minutes left at 19:30, end 20:00, +30. The time ends at 22:00; the end moves to 20:30.
        var (server, admin, pc) = await StartAsync(at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var user = SetUp(server, pc, 120);

        var (status, body) = await PostAsync(admin, AdminSide.DevicePath(pc, "/grant"), new { userId = user.Id, minutes = 30 });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("20:30", body.GetProperty("todayEnd").GetString());
        Assert.Equal(new PolicyScheduleException(Today(server), 120, "08:00", "20:30"), ExceptionOfToday(server, pc));
    }

    [Fact]
    public async Task The_card_with_unused_time_shows_the_end_of_the_grant()
    {
        // 120 minutes left at 19:30, end 20:00: +30 needs 20:30 and +15 needs 20:15, not 22:00 and 21:45.
        var (server, admin, pc) = await StartAsync(bot: true, at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        SetUp(server, pc, 120);

        var card = await CardAsync(server, pc, TelegramSide.Extension(1, 30));

        Assert.Equal(["✅ +30 Min. (bis 20:30)", "✅ +15 Min. (bis 20:15)", "❌ Ablehnen"], card.Buttons.Select(b => b.Label));
    }

    [Fact]
    public async Task A_grant_without_a_daily_allowance_moves_the_end_by_the_grant()
    {
        // grant-moves-end-by-grant D3: no daily allowance below 1440 minutes, end 20:00, +30 at 19:30: the end is 20:30.
        var (server, admin, pc) = await StartAsync(at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var user = SetUp(server, pc, 1440);

        var (status, body) = await PostAsync(admin, AdminSide.DevicePath(pc, "/grant"), new { userId = user.Id, minutes = 30 });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("20:30", body.GetProperty("todayEnd").GetString());
        Assert.Equal(new PolicyScheduleException(Today(server), 1440, "08:00", "20:30"), ExceptionOfToday(server, pc));
    }

    [Fact]
    public async Task The_web_admin_grant_that_fits_has_no_end()
    {
        var (server, admin, pc) = await StartAsync(at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var user = SetUp(server, pc, 30, end: "22:00");

        var (status, body) = await PostAsync(admin, AdminSide.DevicePath(pc, "/grant"), new { userId = user.Id, minutes = 30 });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False(body.TryGetProperty("todayEnd", out var ignored), ignored.ToString());
        Assert.Null(ExceptionOfToday(server, pc));
    }

    // ── 3.4 /heute ──

    [Fact]
    public async Task Heute_sends_the_buttons_and_a_tap_moves_the_end()
    {
        var (server, admin, pc) = await StartAsync(bot: true, at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        SetUp(server, pc, 90, breaksOn: true);
        // The last contact of the PC is older than 2 minutes: the message says that it is offline.
        server.Time.Advance(TimeSpan.FromMinutes(5));

        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/heute");
        await TelegramSide.PollAsync(server);
        var message = Assert.Single(server.BotApi.Sent);
        Assert.Equal([TodayTelegramTexts.Plus30Button, TodayTelegramTexts.Plus60Button, TodayTelegramTexts.NoEndButton, TodayTelegramTexts.BreaksOffButton],
            message.Buttons.Select(b => b.Label));
        Assert.Contains("Heute bis 20:00 Uhr", message.Text);
        Assert.Contains(ServerTelegramTexts.Offline, message.Text);
        server.BotApi.ClearCalls();

        await TelegramSide.TapAsync(server, message, TodayTelegramTexts.Plus30Button);
        Assert.Equal(new PolicyScheduleException(Today(server), 90, "08:00", "20:30"), ExceptionOfToday(server, pc));
        Assert.Contains("Heute bis 20:30 Uhr", Assert.Single(TelegramSide.Answers(server)));
        Assert.Contains("Heute bis 20:30 Uhr (verlängert)", Assert.Single(TelegramSide.Edits(server)));
        Assert.Equal(1, AdminSide.AuditCount(server, "telegram.today"));
        server.BotApi.ClearCalls();

        // Without the feature the day off is refused.
        var revision = AdminSide.NewestRevision(server, pc);
        await TelegramSide.TapAsync(server, message, TodayTelegramTexts.BreaksOffButton);
        Assert.Equal(TodayTelegramTexts.FeatureMissing, Assert.Single(TelegramSide.Answers(server)));
        Assert.Equal(revision, AdminSide.NewestRevision(server, pc));
    }

    [Fact]
    public async Task Heute_turns_the_breaks_off_and_on_for_a_PC_with_the_feature()
    {
        var (server, admin, pc) = await StartAsync(bot: true, at: Evening);
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        SetUp(server, pc, 90, breaksOn: true);
        Assert.Equal(HttpStatusCode.OK, (await pc.PollAsync(0, BothFeatures)).StatusCode);

        server.BotApi.QueueMessage(TelegramSide.ParentChat, "/heute");
        await TelegramSide.PollAsync(server);
        var message = Assert.Single(server.BotApi.Sent);
        server.BotApi.ClearCalls();

        await TelegramSide.TapAsync(server, message, TodayTelegramTexts.BreaksOffButton);
        Assert.Equal(Today(server), KidOfNewestRevision(server, pc).BreaksOffDate);
        Assert.Equal(TodayTelegramTexts.BreaksOffDone, Assert.Single(TelegramSide.Answers(server)));
        var edit = server.BotApi.CallsOf("editMessageText").Single();
        Assert.Contains("Pausen: heute aus", edit.Text);
        Assert.Contains(edit.Buttons, b => b.Label == TodayTelegramTexts.BreaksOnButton);
        server.BotApi.ClearCalls();

        await TelegramSide.TapAsync(server, edit, TodayTelegramTexts.BreaksOnButton);
        Assert.Null(KidOfNewestRevision(server, pc).BreaksOffDate);
        Assert.Equal(TodayTelegramTexts.BreaksOnDone, Assert.Single(TelegramSide.Answers(server)));
    }

    // ── 3.6 The Break Plan finding (design D11) ──

    [Fact]
    public async Task The_plan_of_today_counts_the_daily_minutes_and_the_bonus_once()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var user = SetUp(server, pc, 120, breaksOn: true);
        var grant = await admin.PostAsync(AdminSide.DevicePath(pc, "/grant"), ServerFixture.Json(new { userId = user.Id, minutes = 30 }));
        Assert.Equal(HttpStatusCode.OK, grant.StatusCode);

        JsonElement Plan(JsonElement list) => Assert.Single(list.EnumerateArray()).GetProperty("todayPlan");
        var plan = Plan(await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/breaks")));
        Assert.Equal(150, plan.GetProperty("playMinutes").GetInt32());
        // bonus-into-current-block, design D5: the 30 Bonus Minutes add no block.
        Assert.Equal(30, plan.GetProperty("bonusMinutes").GetInt32());
        Assert.Equal(3, plan.GetProperty("blocks").GetInt32());

        // The case of 2026-12-08: an exception of 150 minutes (120 + the bonus by hand) and the Bonus Grant of 30.
        server.Database.Write(db => PolicyRepository.UpsertScheduleException(db, user.Id,
            new PolicyScheduleException(Today(server), 150, "08:00", "20:00"), server.Time.GetUtcNow()));
        plan = Plan(await AdminSide.GetJsonAsync(admin, AdminSide.DevicePath(pc, "/breaks")));
        Assert.Equal(180, plan.GetProperty("playMinutes").GetInt32());
    }
}
