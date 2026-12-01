using System.Text;
using ParentalControl.Domain.Breaks;
using ParentalControl.Domain.Categories;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Tests.Breaks;

/// <summary>Change category-breaks, tasks 3.5 and 4.6: the button of the bot of the PC and the Parent Alert of Server Mode.</summary>
public class CategoryBreakTelegramTests
{
    private const string Chat = "424242";
    private static readonly DateTime Start = new(2026, 12, 1, 14, 0, 0, DateTimeKind.Utc);

    /// <summary>The service side: a running Games and Video Category Break of user 3, through the planner.</summary>
    private sealed class FakeService
    {
        public readonly Dictionary<AppCategory, CategoryBreakState> States = new()
        {
            [AppCategory.Games] = Running(Start.AddMinutes(30)),
            [AppCategory.Video] = Running(Start.AddMinutes(32)),
        };

        public static CategoryBreakState Running(DateTime start) =>
            CategoryBreakState.Empty with { LastPlayUtc = start, BreakStartedUtc = start, BreakEndsUtc = start.AddMinutes(15), Warned5 = true, Warned1 = true };

        public (ParentEndOutcome, string) End(int userId, AppCategory category, long start)
        {
            if (userId != 3 || !States.TryGetValue(category, out var state)) return (ParentEndOutcome.NoBreak, "");
            var (result, outcome) = CategoryBreakPlanner.EndByParent(new CategoryBreakRule(true, 60, 15), state, Start.AddMinutes(35), start);
            States[category] = result.State;
            return (outcome, "Kid");
        }
    }

    private static string Button(AppCategory category, DateTime start) => CategoryBreakCallback.Format(3, category, start);

    [Fact]
    public void Button_ends_its_Category_Break()
    {
        var service = new FakeService();
        var (result, username, category) = CategoryBreakButton.Handle(Button(AppCategory.Games, Start.AddMinutes(30)), Chat, Chat, service.End);
        Assert.Equal((CategoryBreakButtonResult.Ended, "Kid", AppCategory.Games), (result, username, category));
        Assert.False(service.States[AppCategory.Games].HasBreak);
    }

    [Fact]
    public void Old_button_does_not_end_a_later_Category_Break()
    {
        // Spec scenario "Old button".
        var service = new FakeService();
        var (result, _, _) = CategoryBreakButton.Handle(Button(AppCategory.Games, Start), Chat, Chat, service.End);
        Assert.Equal(CategoryBreakButtonResult.AlreadyEnded, result);
        Assert.True(service.States[AppCategory.Games].HasBreak);
    }

    [Fact]
    public void Button_of_another_category_ends_only_that_category()
    {
        // Spec scenario "Button of another category".
        var service = new FakeService();
        var (result, _, category) = CategoryBreakButton.Handle(Button(AppCategory.Video, Start.AddMinutes(32)), Chat, Chat, service.End);
        Assert.Equal((CategoryBreakButtonResult.Ended, AppCategory.Video), (result, category));
        Assert.True(service.States[AppCategory.Games].HasBreak);
        Assert.False(service.States[AppCategory.Video].HasBreak);
    }

    [Theory]
    [InlineData("999")]
    [InlineData("")]
    public void Tap_from_another_chat_changes_nothing(string chat)
    {
        var service = new FakeService();
        Assert.Equal(CategoryBreakButtonResult.NotAllowed,
            CategoryBreakButton.Handle(Button(AppCategory.Games, Start.AddMinutes(30)), chat, Chat, service.End).Result);
        Assert.Equal(CategoryBreakButtonResult.NotAllowed,
            CategoryBreakButton.Handle(Button(AppCategory.Games, Start.AddMinutes(30)), Chat, "", service.End).Result);
        Assert.True(service.States[AppCategory.Games].HasBreak);
    }

    [Fact]
    public void Bad_data_and_a_service_that_is_not_ready()
    {
        Assert.Equal(CategoryBreakButtonResult.Invalid, CategoryBreakButton.Handle("cbk_end:3:5:1", Chat, Chat, new FakeService().End).Result);
        Assert.Equal(CategoryBreakButtonResult.NotReady, CategoryBreakButton.Handle(Button(AppCategory.Games, Start), Chat, Chat, null).Result);
    }

    // --- The Parent Alert category_break_started (task 3.5) ---

    private static ParentAlert Alert(ParentAlertPayload payload) =>
        new(ParentAlertCheck.NewAlertId(), ParentAlertKinds.CategoryBreakStarted, new DateTimeOffset(Start), payload);

    private static ParentAlertPayload Valid(string username = "Kid") =>
        new(Username: username, Sid: "S-1-5-21-1-2-3-1001", BreakStartedUtc: new DateTimeOffset(Start), BreakEndsUtc: new DateTimeOffset(Start.AddMinutes(15)),
            Category: "Games");

    [Fact]
    public void Valid_alert_passes_the_check()
    {
        Assert.Null(ParentAlertCheck.Error(Alert(Valid())));
        Assert.Contains(ParentAlertKinds.CategoryBreakStarted, ParentAlertKinds.All);
    }

    [Theory]
    [InlineData("sid")]
    [InlineData("start")]
    [InlineData("end")]
    [InlineData("order")]
    [InlineData("system")]
    [InlineData("unknown")]
    [InlineData("nocategory")]
    [InlineData("long")]
    public void Each_field_is_checked(string bad)
    {
        var p = Valid();
        p = bad switch
        {
            "sid" => p with { Sid = " " },
            "start" => p with { BreakStartedUtc = null },
            "end" => p with { BreakEndsUtc = null },
            "order" => p with { BreakEndsUtc = p.BreakStartedUtc },
            "system" => p with { Category = "System" },
            "unknown" => p with { Category = "School" },
            "nocategory" => p with { Category = null },
            _ => p with { Category = new string('x', ParentAlertCheck.MaxValueLength + 1) },
        };
        Assert.NotNull(ParentAlertCheck.Error(Alert(p)));
    }

    [Fact]
    public void Older_alert_without_the_category_field_parses()
    {
        var json = """{"username":"Kid","sid":"S-1","breakStartedUtc":"2026-12-01T14:00:00+00:00","breakEndsUtc":"2026-12-01T14:15:00+00:00"}""";
        var payload = PolicyJson.Deserialize<ParentAlertPayload>(Encoding.UTF8.GetBytes(json));
        Assert.Null(payload.Category);
        Assert.DoesNotContain("category", Encoding.UTF8.GetString(PolicyJson.Serialize(payload)));
    }

    [Fact]
    public void Alert_text_names_the_device_the_category_and_the_end_and_escapes_the_user()
    {
        var text = ParentAlertTexts.Render(Alert(Valid("<b>Kid</b>")), "Kinder-PC", TimeZoneInfo.Utc, new DateTimeOffset(Start.AddSeconds(5)), TelegramMarkup.Html);
        Assert.Contains("Kinder-PC", text);
        Assert.Contains("Pause für Spiele von &lt;b&gt;Kid&lt;/b&gt; bis 14:15 Uhr.", text);
        Assert.DoesNotContain("<b>Kid</b>", text);
    }
}
