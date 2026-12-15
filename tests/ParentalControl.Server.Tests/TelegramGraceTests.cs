using System.Net;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Server.Telegram;

namespace ParentalControl.Server.Tests;

/// <summary>
/// server-telegram tasks 5.1 to 5.4; spec "Grace Request cards", "An approval of minutes becomes a Bonus Grant", "An
/// approval of a schedule change goes into the policy", "A decline sends the reason to the PC", "Request Decisions wait
/// for the device", "Telegram never changes a limit by itself".
/// </summary>
public class TelegramGraceTests
{
    private static async Task<(ServerFixture Server, HttpClient Admin, FakePc Pc)> StartAsync()
    {
        var server = await ServerFixture.StartAsync();
        var admin = await AdminSide.SignInAsync(server);
        await TelegramSide.SetUpBotAsync(server, admin);
        var pc = await AdminSide.PairAsync(server, admin);
        return (server, admin, pc);
    }

    /// <summary>Posts the request, sends its card and returns the card.</summary>
    private static async Task<BotCall> CardAsync(ServerFixture server, FakePc pc, DeviceGraceRequest request)
    {
        await TelegramSide.PostRequestAsync(pc, request);
        await TelegramSide.SendAsync(server);
        var card = server.BotApi.Sent.Last();
        server.BotApi.ClearCalls();
        return card;
    }

    private static List<RequestDecision> Decisions(FakePc pc, PollResponse poll, ServerFixture server) =>
        (poll.Decisions ?? []).Select(d => RequestDecisionCheck.Check(d.Document, d.Signature, pc.ServerKey, pc.DeviceId, server.Time.GetUtcNow()))
            .Select(r =>
            {
                Assert.True(r.IsValid, r.Detail);
                return r.Decision!;
            }).ToList();

    private static async Task<PollResponse> PollAsync(FakePc pc, long after) => await FakePc.ReadPollAsync(await pc.PollAsync(after));

    private static string State(ServerFixture server) => (string)server.Database.Read(db => db.Scalar("SELECT state FROM grace_requests"))!;

    // ── 5.1 ──

    [Fact]
    public async Task The_card_for_30_minutes_has_the_buttons_of_the_PC_bot()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;

        var card = await CardAsync(server, pc, TelegramSide.Extension(1, 30, "<b>Bitte</b> & /break"));

        Assert.Equal(["✅ +30 Min. erlauben", "✅ +15 Min. erlauben", "❌ Ablehnen"], card.Buttons.Select(b => b.Label));
        Assert.All(card.Buttons, b => Assert.Matches("^t:[0-9]+:[a-z0-9]+$", b.Data));
        Assert.StartsWith("🖥 <b>Kinder-PC</b>\n🎮 <b>Anfrage: mehr Bildschirmzeit</b>", card.Text);
        Assert.Contains("<i>&lt;b&gt;Bitte&lt;/b&gt; &amp; /break</i>", card.Text);
        // The reason of the child runs nothing: no command, no change.
        Assert.Equal(0L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM commands")));
    }

    [Fact]
    public async Task A_second_send_of_the_same_local_id_makes_no_second_card()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        await TelegramSide.PostRequestAsync(pc, TelegramSide.Extension(1));
        await TelegramSide.PostRequestAsync(pc, TelegramSide.Extension(1));
        await TelegramSide.SendAsync(server);
        await TelegramSide.SendAsync(server);

        Assert.Single(server.BotApi.Sent);
    }

    [Fact]
    public async Task A_reason_above_500_characters_is_refused_and_one_of_500_is_shown()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;

        var tooLong = await pc.PostAsync(TelegramRoutes.GraceRequests, TelegramSide.Extension(1, reason: new string('x', 501)));
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);

        var card = await CardAsync(server, pc, TelegramSide.Extension(2, reason: new string('y', 500)));
        Assert.Contains(new string('y', 500), card.Text);
    }

    [Fact]
    public async Task The_schedule_change_card_has_its_three_buttons()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;

        var card = await CardAsync(server, pc, TelegramSide.ScheduleChange(1, new DateOnly(2026, 12, 2)));

        Assert.Equal(["✅ Nur für diesen Tag erlauben", "🌟 Für jede Woche erlauben", "❌ Ablehnen"], card.Buttons.Select(b => b.Label));
        Assert.Contains("<code>02.12.2026</code> (Mittwoch)", card.Text);
    }

    // ── 5.2 ──

    [Fact]
    public async Task Approve_30_minutes_makes_a_Bonus_Grant_a_revision_and_a_decision()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var card = await CardAsync(server, pc, TelegramSide.Extension(7));

        await TelegramSide.TapAsync(server, card, "+30");

        Assert.Equal("+30 Min. erlaubt!", TelegramSide.Answers(server).Single());
        Assert.Contains("✅ Erlaubt: +30 Min.", TelegramSide.Edits(server).Single());
        Assert.Equal("approved", State(server));
        var poll = await PollAsync(pc, 1);
        var revision = pc.Open(poll.Revision!, 1);
        Assert.Equal(2, revision.Revision);
        var grant = Assert.Single(revision.Policy.BonusGrants);
        Assert.Equal((FakePc.KidSid, new DateOnly(2026, 12, 1), 30), (grant.Sid, grant.Date, grant.Minutes));
        var decision = Assert.Single(Decisions(pc, poll, server));
        Assert.Equal((RequestDecisionKinds.ApprovedMinutes, 7L, 30, 2L), (decision.Kind, decision.LocalRequestId, decision.Minutes!.Value, decision.MinRevision));
        Assert.Equal(["telegram", "category_breaks", "category_modes"], poll.Features);
        Assert.Equal(1, AdminSide.AuditCount(server, "telegram.approved_minutes"));
    }

    [Fact]
    public async Task A_second_tap_adds_no_Bonus_Grant()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var card = await CardAsync(server, pc, TelegramSide.Extension(7));

        await TelegramSide.TapAsync(server, card, "+30");
        await TelegramSide.TapAsync(server, card, "+15");

        Assert.Equal("Die Anfrage ist schon beantwortet.", TelegramSide.Answers(server)[^1]);
        Assert.Equal(2, AdminSide.NewestRevision(server, pc));
        Assert.Equal(1L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM bonus_grants")));
        Assert.Equal(1L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM request_decisions")));
    }

    [Fact]
    public async Task An_approval_for_an_offline_PC_says_so()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var card = await CardAsync(server, pc, TelegramSide.Extension(7));
        server.Time.Advance(TimeSpan.FromMinutes(3));

        await TelegramSide.TapAsync(server, card, "+30");

        Assert.Contains("Der PC ist gerade offline. Die Änderung gilt, sobald er sich meldet.", TelegramSide.Edits(server).Single());
    }

    [Fact]
    public async Task Only_this_day_writes_an_exception_for_tomorrow()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var card = await CardAsync(server, pc, TelegramSide.ScheduleChange(3, new DateOnly(2026, 12, 2)));

        await TelegramSide.TapAsync(server, card, "Nur für diesen Tag");

        var poll = await PollAsync(pc, 1);
        var kid = pc.Open(poll.Revision!, 1).Policy.Users.Single(u => u.Sid == FakePc.KidSid);
        Assert.Contains(new PolicyScheduleException(new DateOnly(2026, 12, 2), 150, "09:00", "21:00"), kid.ScheduleExceptions);
        var decision = Assert.Single(Decisions(pc, poll, server));
        Assert.Equal(RequestDecisionKinds.ApprovedException, decision.Kind);
        Assert.Equal(new DateOnly(2026, 12, 2), decision.Date);
        Assert.Equal(new TimeOnly(9, 0), decision.Start);
        Assert.Contains("Erlaubt nur für den 02.12.2026", TelegramSide.Edits(server).Single());
    }

    [Fact]
    public async Task Each_week_writes_a_day_schedule()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var card = await CardAsync(server, pc, TelegramSide.ScheduleChange(3, new DateOnly(2026, 12, 2)));

        await TelegramSide.TapAsync(server, card, "jede Woche");

        var poll = await PollAsync(pc, 1);
        var kid = pc.Open(poll.Revision!, 1).Policy.Users.Single(u => u.Sid == FakePc.KidSid);
        Assert.Contains(new PolicyScheduleDay(3, 150, "09:00", "21:00"), kid.ScheduleDays);
        Assert.Equal(DayOfWeek.Wednesday, Assert.Single(Decisions(pc, poll, server)).DayOfWeek);
    }

    [Fact]
    public async Task A_past_day_changes_nothing_and_the_request_stays_open()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var card = await CardAsync(server, pc, TelegramSide.ScheduleChange(3, new DateOnly(2026, 11, 30)));

        await TelegramSide.TapAsync(server, card, "Nur für diesen Tag");

        Assert.Equal("Der Tag dieser Anfrage ist schon vorbei. Die Änderung gilt nicht.", TelegramSide.Answers(server).Single());
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));
        Assert.Equal("pending", State(server));
        Assert.Empty(TelegramSide.Edits(server));
    }

    [Fact]
    public async Task A_removed_user_changes_nothing()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var card = await CardAsync(server, pc, TelegramSide.Extension(7));
        server.Database.Write(db => db.Execute("UPDATE policy_users SET removed = 1 WHERE sid = $sid", ("$sid", FakePc.KidSid)));

        await TelegramSide.TapAsync(server, card, "+30");

        Assert.Contains("gibt es in der Richtlinie des PCs nicht mehr", TelegramSide.Answers(server).Single());
        Assert.Equal("pending", State(server));
        Assert.Equal(0L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM bonus_grants")));
    }

    // ── 5.3 ──

    [Fact]
    public async Task Decline_with_a_preset_sends_its_number_and_changes_no_policy()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var card = await CardAsync(server, pc, TelegramSide.Extension(7));

        await TelegramSide.TapAsync(server, card, "Ablehnen");
        var menu = server.BotApi.CallsOf("editMessageText").Single();
        Assert.Equal(["📚 Erst Hausaufgaben", "🌙 Schlafenszeit", "🍽️ Essenszeit", "⚠️ Regel nicht eingehalten", "✍️ Eigenen Grund schreiben",
            "❌ Ohne Grund ablehnen"], menu.Buttons.Select(b => b.Label));
        await TelegramSide.TapAsync(server, menu, "Erst Hausaufgaben");

        Assert.Equal("declined", State(server));
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));
        var decision = Assert.Single(Decisions(pc, await PollAsync(pc, 1), server));
        Assert.Equal((RequestDecisionKinds.Declined, 1, 0L), (decision.Kind, decision.PresetReason!.Value, decision.MinRevision));
        Assert.Contains("❌ Abgelehnt: 📚 Erst Hausaufgaben", TelegramSide.Edits(server)[^1]);
    }

    [Fact]
    public async Task Decline_without_a_reason()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var card = await CardAsync(server, pc, TelegramSide.Extension(7));
        await TelegramSide.TapAsync(server, card, "Ablehnen");
        await TelegramSide.TapAsync(server, server.BotApi.CallsOf("editMessageText").Single(), "Ohne Grund");

        var decision = Assert.Single(Decisions(pc, await PollAsync(pc, 1), server));
        Assert.Null(decision.PresetReason);
        Assert.Null(decision.CustomReason);
    }

    [Fact]
    public async Task A_custom_reason_is_kept_across_a_restart_and_cut_at_200_characters()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var card = await CardAsync(server, pc, TelegramSide.Extension(7));
        await TelegramSide.TapAsync(server, card, "Ablehnen");
        await TelegramSide.TapAsync(server, server.BotApi.CallsOf("editMessageText").Single(), "Eigenen Grund");
        Assert.Equal("Grund schreiben …", TelegramSide.Answers(server)[^1]);

        await server.RestartAsync();
        var reason = "<i>Erst</i> das Zimmer " + new string('z', 300);
        server.BotApi.QueueMessage(TelegramSide.ParentChat, reason);
        await TelegramSide.PollAsync(server);

        // The client of the PC belongs to the stopped server: read the signed decision from the database.
        var stored = server.Database.Read(db => db.Query("SELECT document, signature FROM request_decisions",
            r => new SignedDocument((byte[])r[0], (byte[])r[1])));
        var decision = Assert.Single(Decisions(pc, new PollResponse(null, [], stored), server));
        Assert.Equal(reason[..200], decision.CustomReason);
        Assert.Contains("„&lt;i&gt;Erst&lt;/i&gt; das Zimmer", TelegramSide.Edits(server)[^1]);
    }

    [Fact]
    public async Task A_text_after_3_minutes_is_no_reason()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var card = await CardAsync(server, pc, TelegramSide.Extension(7));
        await TelegramSide.TapAsync(server, card, "Ablehnen");
        await TelegramSide.TapAsync(server, server.BotApi.CallsOf("editMessageText").Single(), "Eigenen Grund");
        server.Time.Advance(TimeSpan.FromMinutes(3) + TimeSpan.FromSeconds(1));

        server.BotApi.QueueMessage(TelegramSide.ParentChat, "zu spät");
        await TelegramSide.PollAsync(server);

        Assert.Equal("pending", State(server));
        Assert.Equal(0L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM request_decisions")));
    }

    // ── 5.4 ──

    [Fact]
    public async Task A_decision_is_delivered_until_its_ack_and_only_to_its_device()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        using var other = await AdminSide.PairAsync(server, admin, "Zweiter-PC");
        var card = await CardAsync(server, pc, TelegramSide.Extension(7));
        await TelegramSide.TapAsync(server, card, "+30");

        var first = await PollAsync(pc, 1);
        var decision = Assert.Single(Decisions(pc, first, server));

        // Delivered again with the next answer (the end of the hold), as long as there is no ack.
        var again = pc.PollAsync(2);
        await FakePc.WaitForHoldAsync(server);
        server.Time.Advance(DeviceRoutes.PollHold);
        var second = await FakePc.ReadPollAsync(await again);
        Assert.Equal(decision.DecisionId, Assert.Single(Decisions(pc, second, server)).DecisionId);

        // Another device cannot confirm it and never gets it.
        Assert.Equal(HttpStatusCode.NotFound, (await other.SendAsync(HttpMethod.Post, TelegramRoutes.DecisionAck(decision.DecisionId))).StatusCode);
        var otherPoll = other.PollAsync(1);
        await FakePc.WaitForHoldAsync(server);
        server.Time.Advance(DeviceRoutes.PollHold);
        Assert.Equal(HttpStatusCode.NoContent, (await otherPoll).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await pc.SendAsync(HttpMethod.Post, TelegramRoutes.DecisionAck(decision.DecisionId))).StatusCode);
        var afterAck = pc.PollAsync(2);
        await FakePc.WaitForHoldAsync(server);
        server.Time.Advance(DeviceRoutes.PollHold);
        var response = await afterAck;
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("telegram,category_breaks,category_modes", response.Headers.GetValues(TelegramRoutes.FeaturesHeader).Single());
    }

    [Fact]
    public async Task A_decision_waits_7_days_at_most()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        var card = await CardAsync(server, pc, TelegramSide.Extension(7));
        await TelegramSide.TapAsync(server, card, "Ablehnen");
        await TelegramSide.TapAsync(server, server.BotApi.CallsOf("editMessageText").Single(), "Schlafenszeit");

        server.Time.Advance(TimeSpan.FromDays(7) + TimeSpan.FromMinutes(1));
        var poll = pc.PollAsync(1);
        await FakePc.WaitForHoldAsync(server);
        server.Time.Advance(DeviceRoutes.PollHold);

        Assert.Equal(HttpStatusCode.NoContent, (await poll).StatusCode);
    }

    [Fact]
    public async Task Telegram_down_for_an_hour_keeps_the_request_open()
    {
        var (server, admin, pc) = await StartAsync();
        await using var _ = server;
        using var __ = admin;
        using var ___ = pc;
        server.BotApi.NetworkDown = true;
        await TelegramSide.PostRequestAsync(pc, TelegramSide.Extension(7));
        for (var i = 0; i < 12; i++)
        {
            await TelegramSide.SendAsync(server);
            await TelegramSide.PollAsync(server);
            server.Time.Advance(TimeSpan.FromMinutes(5));
        }

        Assert.Equal("pending", State(server));
        Assert.Equal(1, AdminSide.NewestRevision(server, pc));
        Assert.Equal(0L, server.Database.Read(db => db.ScalarLong("SELECT COUNT(*) FROM request_decisions")));
    }
}
