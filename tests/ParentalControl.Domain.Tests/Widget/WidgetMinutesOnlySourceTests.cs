using System.Text.RegularExpressions;

namespace ParentalControl.Domain.Tests.Widget;

/// <summary>
/// A static scan of the Windows-only parts of the change <c>widget-minutes-only</c>, so that the Mac and CI check them:
/// the widget shows the remaining time in whole minutes, the Break number as its own larger Run, and a big countdown
/// line that only gets smaller when it does not fit the card.
/// </summary>
public class WidgetMinutesOnlySourceTests
{
    private static string Source(string relative) => File.ReadAllText(Path.Combine(RepoRoot(), relative)).Replace("\r\n", "\n");

    [Fact]
    public void The_widget_shows_the_remaining_time_in_minutes()
    {
        var code = Source("src/ParentalControl.Agent/WidgetWindow.xaml.cs");
        Assert.Contains("AgentTexts.WidgetTime(_texts, _remainingSeconds)", code);
        Assert.Contains("AgentTexts.TodayLeft(_texts, _remainingSeconds)", code);
        // No format with seconds in the widget.
        Assert.DoesNotMatch(new Regex(@":D2\}|""mm:ss""|""h:mm:ss""|TotalSeconds\s*%\s*60"), code);
    }

    [Fact]
    public void The_Break_number_is_a_larger_Run_without_an_own_colour()
    {
        var code = Source("src/ParentalControl.Agent/WidgetWindow.xaml.cs");
        Assert.Contains("AgentTexts.BreakInSplit(_texts, seconds)", code);
        Assert.Contains("ShowBreakParts(MiniBreakText, parts);", code);
        Assert.Contains("ShowBreakParts(BreakText, parts);", code);
        Assert.DoesNotMatch(new Regex(@"\b(Mini)?BreakText\.Text\s*="), code);

        var start = code.IndexOf("private static void ShowBreakParts(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = code.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        var body = code[start..end];
        Assert.Contains("FontSize = BreakNumberFontSize, FontWeight = FontWeights.Bold", body);
        // The colour comes from the TextBlock, so the amber of the last 5 minutes applies to the number too.
        Assert.DoesNotContain("Foreground", body);
        Assert.Matches(new Regex(@"const double BreakNumberFontSize = (18|19|20);"), code);
    }

    [Fact]
    public void The_big_countdown_line_only_gets_smaller()
    {
        var xaml = Source("src/ParentalControl.Agent/WidgetWindow.xaml");
        var line = xaml.IndexOf("x:Name=\"CountdownText\"", StringComparison.Ordinal);
        Assert.True(line >= 0);
        var viewbox = xaml.LastIndexOf("<Viewbox", line, StringComparison.Ordinal);
        Assert.True(viewbox >= 0 && xaml.IndexOf("</Viewbox>", viewbox, StringComparison.Ordinal) > line);
        Assert.Contains("StretchDirection=\"DownOnly\"", xaml[viewbox..line]);
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "src/ParentalControl.Agent")))
                return dir.FullName;
        }
        throw new DirectoryNotFoundException($"Cannot find the repository above {AppContext.BaseDirectory}.");
    }
}
