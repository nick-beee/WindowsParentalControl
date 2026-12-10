using System.Text;
using System.Text.RegularExpressions;
using ParentalControl.Domain.Messages;
using ParentalControl.Domain.ParentMenu;

namespace ParentalControl.Domain.Tests.ParentMenu;

/// <summary>telegram-menu tasks 1.1 to 1.5: the codes, screens, command list, callback format and help texts.</summary>
public class ParentMenuTests
{
    private static IEnumerable<MenuButton> All(IReadOnlyList<IReadOnlyList<MenuButton>> rows) => rows.SelectMany(r => r);

    // ── 1.1 codes and texts ──

    [Fact]
    public void Each_code_is_short_and_plain()
    {
        foreach (var code in MenuCodes.Functions.Concat(MenuCodes.Actions).Append(MenuCodes.Home).Append(MenuCodes.AllDevices)
                     .Append(MenuCodes.Device(19)).Append(MenuCodes.Child(19)))
            Assert.Matches("^[a-z0-9]{1,4}$", code);
    }

    [Fact]
    public void Codes_are_unique()
    {
        var codes = MenuCodes.Functions.Concat(MenuCodes.Actions).Append(MenuCodes.Home).ToList();
        Assert.Equal(codes.Count, codes.Distinct().Count());
    }

    [Theory]
    [InlineData("d0", 0)]
    [InlineData("d19", 19)]
    [InlineData("d20", null)]
    [InlineData("d01", null)]
    [InlineData("d", null)]
    [InlineData("dx", null)]
    [InlineData("c3", null)]
    public void Choice_index_of_a_device_code(string code, int? expected) => Assert.Equal(expected, MenuCodes.ChoiceIndex(code, MenuCodes.DevicePrefix));

    [Fact]
    public void Function_of_each_action()
    {
        Assert.Equal(MenuCodes.Time, MenuCodes.FunctionOf(MenuCodes.Grant60));
        Assert.Equal(MenuCodes.Bedtime, MenuCodes.FunctionOf(MenuCodes.NoEndConfirm));
        Assert.Equal(MenuCodes.Breaks, MenuCodes.FunctionOf(MenuCodes.BreaksOn));
        Assert.Equal(MenuCodes.Lock, MenuCodes.FunctionOf(MenuCodes.LockConfirm));
        Assert.Equal(MenuCodes.Status, MenuCodes.FunctionOf(MenuCodes.Status));
        Assert.Null(MenuCodes.FunctionOf(MenuCodes.Home));
        Assert.True(MenuCodes.NeedsChild(MenuCodes.Lock));
        Assert.False(MenuCodes.NeedsChild(MenuCodes.Status));
        Assert.False(MenuCodes.NeedsChild(MenuCodes.EndBreak));
        Assert.Equal(30, MenuCodes.GrantMinutes(MenuCodes.Grant30));
        Assert.Null(MenuCodes.GrantMinutes(MenuCodes.Bedtime30));
    }

    [Fact]
    public void Texts_of_the_spec()
    {
        Assert.Equal("Das Menü war veraltet. Hier ist es neu.", MenuTexts.Stale);
        Assert.Equal("✅ +30 Min. für heute gegeben.", MenuTexts.Granted(30));
        Assert.Equal("✅ +30 Min. für heute gegeben. Heute bis 20:35 Uhr.", MenuTexts.Granted(30, new TimeOnly(20, 35)));
        Assert.Equal("🌙 <b>Schlafenszeit</b> für Kid\nHeute bis 20:30 Uhr (verlängert)",
            MenuTexts.BedtimeScreen(TelegramMarkup.Html, "Kid", new TimeOnly(20, 30), true));
        Assert.Contains("15 Sekunden", MenuTexts.LockQuestion(TelegramMarkup.Html, "Kid"));
        Assert.Contains("nicht angemeldet", MenuTexts.NotSignedIn(TelegramMarkup.Html, "Kid"));
    }

    [Fact]
    public void Names_are_escaped_and_cut()
    {
        var name = "<b>" + new string('x', 100);
        var text = MenuTexts.TimeScreen(TelegramMarkup.Html, name);
        Assert.Contains("&lt;b&gt;", text);
        Assert.DoesNotContain(new string('x', 65), text);
        Assert.Contains("\\_", MenuTexts.LockQuestion(TelegramMarkup.Markdown, "a_b"));
    }

    // ── 1.2 screens ──

    [Fact]
    public void Home_has_the_five_buttons_and_end_break_only_while_a_break_runs()
    {
        var labels = All(MenuScreens.Home(false)).Select(b => b.Label).ToList();
        Assert.Equal(["📊 Status", "➕ Zeit geben", "🌙 Schlafenszeit", "⏸ Pausen heute aus", "🔒 PC sperren"], labels);
        Assert.Contains(All(MenuScreens.Home(true)), b => b.Label == "⏹ Pause beenden" && b.Code == MenuCodes.EndBreak);
        Assert.DoesNotContain(All(MenuScreens.Home(false)), b => b.Code == MenuCodes.Home);
    }

    [Fact]
    public void Each_sub_menu_ends_with_back()
    {
        var screens = new[]
        {
            MenuScreens.Time(), MenuScreens.Bedtime(), MenuScreens.NoEndConfirm(), MenuScreens.Breaks(false, true),
            MenuScreens.Breaks(true, true), MenuScreens.Breaks(false, false), MenuScreens.LockConfirm(), MenuScreens.BackOnly(),
            MenuScreens.Choice(["A", "B"], MenuCodes.ChildPrefix),
        };
        foreach (var screen in screens)
        {
            var last = screen[^1].Single();
            Assert.Equal(MenuCodes.Home, last.Code);
            Assert.Contains("Zurück", last.Label);
        }
    }

    [Fact]
    public void Breaks_screen_follows_the_state_and_the_feature()
    {
        Assert.Contains(All(MenuScreens.Breaks(false, true)), b => b.Code == MenuCodes.BreaksOff && b.Label == "Pausen heute aus");
        Assert.Contains(All(MenuScreens.Breaks(true, true)), b => b.Code == MenuCodes.BreaksOn && b.Label == "Pausen wieder an");
        Assert.Single(All(MenuScreens.Breaks(false, false)));
        Assert.Contains("aktualisiere", MenuTexts.BreaksScreen(TelegramMarkup.Html, "Kid", false, false));
    }

    [Fact]
    public void Bedtime_and_lock_ask_before_the_action()
    {
        Assert.Equal(["+30 Min.", "+60 Min.", "Kein Ende heute", "⬅️ Zurück"], All(MenuScreens.Bedtime()).Select(b => b.Label));
        Assert.Contains(All(MenuScreens.Bedtime()), b => b.Code == MenuCodes.NoEnd);
        Assert.DoesNotContain(All(MenuScreens.Bedtime()), b => b.Code == MenuCodes.NoEndConfirm);
        Assert.Contains(All(MenuScreens.NoEndConfirm()), b => b.Code == MenuCodes.NoEndConfirm);
        Assert.Contains(All(MenuScreens.LockConfirm()), b => b.Code == MenuCodes.LockConfirm);
    }

    [Fact]
    public void Choice_has_numbered_codes_all_and_back()
    {
        var rows = MenuScreens.Choice(["PC 1", "PC 2"], MenuCodes.DevicePrefix, withAll: true);
        Assert.Equal(["d0", "d1", "da", "h"], MenuScreens.Codes(rows));
        Assert.Equal(MenuCodes.MaxChoices + 1, MenuScreens.Choice(Enumerable.Range(0, 30).Select(i => "x" + i).ToList(), 'c').Count);
    }

    // ── 1.3 command list ──

    [Fact]
    public void Server_list_has_the_commands_of_the_spec_in_order()
    {
        Assert.Equal(["menu", "status", "zeit", "schlafenszeit", "pausen", "sperren", "break", "help"],
            BotCommandList.Server.Select(c => c.Command));
        Assert.Equal(BotCommandList.Server.Select(c => c.Command).Concat(["ask", "capture"]), BotCommandList.Local.Select(c => c.Command));
    }

    [Fact]
    public void Each_command_fits_the_rules_of_Telegram()
    {
        foreach (var item in BotCommandList.Local)
        {
            Assert.Matches("^[a-z0-9_]{1,32}$", item.Command);
            Assert.InRange(item.Description.Length, 1, 256);
        }
    }

    // ── 1.4 callback ──

    [Fact]
    public void Callback_round_trip_with_and_without_a_user()
    {
        var data = MenuCallback.Format(1_765_000_000, MenuCodes.LockConfirm, 42);
        Assert.True(MenuCallback.TryParse(data, out var stamp, out var code, out var user));
        Assert.Equal((1_765_000_000L, MenuCodes.LockConfirm, (int?)42), (stamp, code, user));

        Assert.True(MenuCallback.TryParse(MenuCallback.Format(5, MenuCodes.Home), out stamp, out code, out user));
        Assert.Equal((5L, MenuCodes.Home, (int?)null), (stamp, code, user));
        Assert.StartsWith("mn:", data);
    }

    [Fact]
    public void Callback_with_the_largest_values_fits_64_bytes()
    {
        var data = MenuCallback.Format(MenuCallback.ParseStamp("zzzzzzzz")!.Value, MenuCodes.NoEndConfirm, int.MaxValue);
        Assert.True(Encoding.UTF8.GetByteCount(data) <= 64, data);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("tday:1:b30")]
    [InlineData("mn:abc")]
    [InlineData("mn:abc:zz")]
    [InlineData("mn:ABC:h")]
    [InlineData("mn:abc:h:-1")]
    [InlineData("mn:abc:h:x")]
    [InlineData("mn:abc:h:1:2")]
    [InlineData("mn::h")]
    [InlineData("mn:123456789:h")]
    [InlineData("mn:abc:d0")]
    public void Callback_refuses_other_forms(string? data) => Assert.False(MenuCallback.TryParse(data, out _, out _, out _));

    [Fact]
    public void Menu_expires_after_one_hour()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_765_000_000);
        Assert.False(MenuCallback.IsExpired(now.ToUnixTimeSeconds() - 3600, now));
        Assert.True(MenuCallback.IsExpired(now.ToUnixTimeSeconds() - 3601, now));
        Assert.True(MenuCallback.IsExpired(now.ToUnixTimeSeconds() + 3600, now));
    }

    [Fact]
    public void Stamps_grow_and_only_the_last_render_is_current()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1_765_000_000);
        var stamps = new MenuStamps();
        var first = stamps.Next(now);
        var second = stamps.Next(now);
        Assert.True(second > first);

        // After a restart the map is empty: a young stamp is accepted.
        Assert.True(stamps.IsCurrent(7, first, now));
        stamps.Set(7, second, now);
        Assert.False(stamps.IsCurrent(7, first, now));
        Assert.True(stamps.IsCurrent(7, second, now));
        Assert.True(stamps.IsCurrent(8, first, now));
        Assert.False(stamps.IsCurrent(7, second, now.AddHours(2)));
    }

    // ── 1.5 help ──

    [Fact]
    public void Help_texts_name_the_menu_commands()
    {
        var local = ParentTelegramTexts.Help();
        foreach (var command in new[] { "/menu", "/zeit", "/schlafenszeit", "/pausen", "/sperren" })
            Assert.Contains("`" + command + "`", local);
        Assert.Contains("<code>/menu</code>", MenuTexts.HelpLines(TelegramMarkup.Html));
    }

    [Fact]
    public void No_menu_text_is_Indonesian()
    {
        var texts = typeof(MenuTexts).GetFields().Where(f => f.IsLiteral).Select(f => (string)f.GetRawConstantValue()!)
            .Concat(BotCommandList.Local.Select(c => c.Description));
        foreach (var text in texts)
            Assert.DoesNotMatch(new Regex(@"\b(waktu|kunci|istirahat|tambah|menit|hari ini)\b", RegexOptions.IgnoreCase), text);
    }
}
