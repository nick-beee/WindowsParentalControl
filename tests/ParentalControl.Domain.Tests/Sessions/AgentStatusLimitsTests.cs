using System.Text.Json;
using ParentalControl.Domain.Sessions;
using Xunit;

namespace ParentalControl.Domain.Tests.Sessions;

// Review of task groups 5 and 6, item 1: the status answer must fit in one JSON frame of the Agent Channel, also with
// 1000 Suspended Apps and 1000 Pending Suspensions.
public class AgentStatusLimitsTests
{
    private static readonly DateTime Start = new DateTime(2026, 11, 28, 1, 23, 45, DateTimeKind.Utc).AddTicks(1234567);

    private static IEnumerable<(int, DateTime)> Processes(int count) =>
        Enumerable.Range(0, count).Select(i => (int.MaxValue - i, Start));

    // A character that the default JSON writer escapes as \u0001 (6 bytes).
    private static string Worst(int length) => new('\u0001', length + 50);

    [Fact]
    public void Lists_keep_at_most_200_entries_and_the_total()
    {
        var (apps, total) = AgentStatusLimits.Apps(Processes(1000));
        Assert.Equal(AgentStatusLimits.MaxApps, apps.Count);
        Assert.Equal(1000, total);
        Assert.Equal(int.MaxValue, apps[0].pid);
        Assert.Equal(DateTimeKind.Utc, apps[0].startTimeUtc.Kind);
    }

    [Fact]
    public void Short_list_keeps_each_entry()
    {
        var (apps, total) = AgentStatusLimits.Apps(Processes(3));
        Assert.Equal(3, apps.Count);
        Assert.Equal(3, total);
    }

    [Fact]
    public void Largest_status_answer_fits_in_one_frame()
    {
        var suspended = AgentStatusLimits.Apps(Processes(1000));
        var pending = AgentStatusLimits.Apps(Processes(1000));
        var prompt = AgentStatusLimits.Prompt(int.MaxValue, Worst(AgentStatusLimits.MaxPromptChars), Worst(AgentStatusLimits.MaxShortChars),
            int.MinValue, 120, Enumerable.Range(0, 50).Select(_ => Worst(AgentStatusLimits.MaxOptionChars)));
        var status = new AgentStatus(
            username: AgentStatusLimits.Text(Worst(AgentStatusLimits.MaxShortChars), AgentStatusLimits.MaxShortChars),
            isRestricted: true,
            remainingSeconds: int.MinValue,
            curfew: AgentStatusLimits.Text(Worst(AgentStatusLimits.MaxShortChars), AgentStatusLimits.MaxShortChars),
            isLocked: true,
            isCurfewClamped: true,
            lastDeclinedId: int.MinValue,
            lastDeclinedReason: AgentStatusLimits.Text(Worst(AgentStatusLimits.MaxReasonChars), AgentStatusLimits.MaxReasonChars),
            lastDeclinedTime: DateTime.MaxValue,
            captureRequested: true,
            watchIntervalSeconds: int.MinValue,
            language: AgentStatusLimits.Text(Worst(AgentStatusLimits.MaxShortChars), AgentStatusLimits.MaxShortChars),
            activePrompt: prompt,
            suspendedApps: suspended.Apps,
            suspendedAppsTotal: suspended.Total,
            pendingApps: pending.Apps,
            pendingAppsTotal: pending.Total,
            lockReason: "allowance",
            categoryBreaks: AgentStatusLimits.CategoryBreaks(
                Enum.GetValues<ParentalControl.Domain.Categories.AppCategory>().Concat(Enum.GetValues<ParentalControl.Domain.Categories.AppCategory>())
                    .Select(c => (c, DateTime.MaxValue, Worst(AgentStatusLimits.MaxShortChars)))),
            notices: AgentStatusLimits.Notices(Enumerable.Range(0, 10).Select(i => new ParentalControl.Domain.Notices.ChildNotice(
                long.MaxValue - i, int.MaxValue, ParentalControl.Domain.Notices.NoticeKind.Warning,
                Worst(AgentStatusLimits.MaxNoticeTitleChars), Worst(AgentStatusLimits.MaxNoticeTextChars), int.MinValue,
                DateTime.MaxValue))),
            breakInSeconds: int.MinValue);

        // The same envelope and serializer as AgentChannelHost.StatusAnswer.
        var json = JsonSerializer.SerializeToUtf8Bytes(new { id = long.MaxValue, type = "status", ok = true, status });
        Assert.True(json.Length <= AgentChannelCodec.MaxJsonFrameBytes, $"{json.Length} bytes");
        Assert.Equal(AgentChannelCodec.HeaderBytes + json.Length, AgentChannelCodec.Frame(json).Length);
        Assert.Contains("\"suspendedAppsTotal\":1000", System.Text.Encoding.UTF8.GetString(json));
        Assert.Equal(AgentStatusLimits.MaxOptions, prompt.options.Count);
        Assert.Equal(AgentStatusLimits.MaxCategoryBreaks, status.categoryBreaks!.Count);
        Assert.Equal(AgentStatusLimits.MaxNotices, status.notices!.Count);
        Assert.Equal(AgentStatusLimits.MaxNoticeTextChars, status.notices[0].text.Length);
    }

    [Fact]
    public void Notices_keep_the_oldest_three_and_cut_the_texts()
    {
        var created = new DateTime(2026, 12, 8, 15, 0, 0, DateTimeKind.Unspecified);
        var notices = AgentStatusLimits.Notices(Enumerable.Range(1, 5).Select(i => new ParentalControl.Domain.Notices.ChildNotice(
            i, 2, ParentalControl.Domain.Notices.NoticeKind.Final, new string('T', 500), "Text", 60, created)));

        Assert.Equal([1L, 2, 3], notices.Select(n => n.id));
        Assert.Equal("final", notices[0].kind);
        Assert.Equal(AgentStatusLimits.MaxNoticeTitleChars, notices[0].title.Length);
        Assert.Equal("Text", notices[0].text);
        Assert.Equal(60, notices[0].holdSeconds);
        Assert.Equal(DateTimeKind.Utc, notices[0].createdUtc.Kind);
    }

    [Fact]
    public void Category_breaks_leave_out_System_and_keep_the_order()
    {
        var end = new DateTime(2026, 12, 1, 14, 15, 0, DateTimeKind.Utc);
        var list = AgentStatusLimits.CategoryBreaks([
            (ParentalControl.Domain.Categories.AppCategory.Video, end, "15:15"),
            (ParentalControl.Domain.Categories.AppCategory.System, end, "15:15"),
            (ParentalControl.Domain.Categories.AppCategory.Games, end, "15:15:99"),
        ]);
        Assert.Equal(["Games", "Video"], list.Select(b => b.category));
        Assert.Equal("15:15", list[0].endsLocal);
        Assert.Equal(DateTimeKind.Utc, list[0].endsUtc.Kind);
    }

    [Fact]
    public void Status_without_category_breaks_has_a_null_list()
    {
        // An answer of the service before category-breaks has no field; the record default keeps it optional.
        var status = new AgentStatus("Kid", true, 60, null, false, false, null, null, null, false, 0, "de", null, [], 0, [], 0);
        Assert.Null(status.categoryBreaks);
    }

    [Fact]
    public void Text_cut_keeps_surrogate_pairs_whole()
    {
        var text = new string('a', 9) + "\U0001F600";
        Assert.Equal(new string('a', 9), AgentStatusLimits.Text(text, 10));
        Assert.Equal("abc", AgentStatusLimits.Text("abc", 10));
        Assert.Null(AgentStatusLimits.Text(null, 10));
    }

    [Fact]
    public void Agent_reads_the_capped_answer()
    {
        // The agent reads the answer with its own records and ignores the total fields.
        var status = new AgentStatus("Kid", true, 60, "08:00 – 20:00", false, false, null, null, null, false, 0, "de", null,
            AgentStatusLimits.Apps(Processes(2)).Apps, 2, [], 0);
        var json = JsonSerializer.Serialize(new { id = 1L, type = "status", ok = true, status });
        using var doc = JsonDocument.Parse(json);
        var apps = doc.RootElement.GetProperty("status").GetProperty("suspendedApps");
        Assert.Equal(2, apps.GetArrayLength());
        Assert.Equal(int.MaxValue, apps[0].GetProperty("pid").GetInt32());
        Assert.Equal("08:00 – 20:00", doc.RootElement.GetProperty("status").GetProperty("curfew").GetString());
    }
}
