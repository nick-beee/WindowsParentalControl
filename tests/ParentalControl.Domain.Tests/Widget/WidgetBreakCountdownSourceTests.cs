using System.Text.RegularExpressions;

namespace ParentalControl.Domain.Tests.Widget;

/// <summary>
/// A static scan of the Windows-only parts of the change <c>widget-break-countdown</c>, so that the Mac and CI check
/// them: the status answer carries the Break Countdown from a read of the service state, and the widget stays a
/// window without an activation that the child can still drag.
/// </summary>
public class WidgetBreakCountdownSourceTests
{
    private static string Source(string relative) => File.ReadAllText(Path.Combine(RepoRoot(), relative)).Replace("\r\n", "\n");

    [Fact]
    public void Only_the_restricted_path_of_the_status_answer_sets_the_countdown()
    {
        var code = Source("src/ParentalControl.Service/AgentRequests.cs");
        var start = code.IndexOf("public AgentStatus Status(", StringComparison.Ordinal);
        var end = code.IndexOf("public void RestoreCaptureRequest(", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var body = code[start..end];

        Assert.Single(Regex.Matches(body, @"\bbreakInSeconds:\s*breakInSeconds\b"));
        Assert.Contains("_breakEnforcer.SecondsUntilNextBreak(user.Id, elapsedSec)", body);
        // The path of a user that is not a Restricted User comes first and sets no countdown.
        var firstBuild = body.IndexOf("new AgentStatus(", StringComparison.Ordinal);
        var firstEnd = body.IndexOf("notices: notices);", firstBuild, StringComparison.Ordinal);
        Assert.True(firstEnd > firstBuild);
        Assert.DoesNotContain("breakInSeconds", body[firstBuild..firstEnd]);
    }

    [Fact]
    public void The_countdown_is_a_read_only()
    {
        var code = Source("src/ParentalControl.Service/BreakEnforcer.cs");
        var start = code.IndexOf("public int? SecondsUntilNextBreak(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = code.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        var body = code[start..end];
        Assert.DoesNotContain("Apply(", body);
        Assert.DoesNotContain("SaveState", body);
        Assert.Contains("BreakCountdown.SecondsUntilBreak(", body);
        Assert.Contains("Effective(", body); // Breaks Off Today
        Assert.Contains("ReadState(", body); // the unsaved state of storage-failure
    }

    [Fact]
    public void The_widget_never_takes_the_activation_and_is_not_click_through()
    {
        var code = Source("src/ParentalControl.Agent/WidgetWindow.xaml.cs");
        Assert.DoesNotMatch(new Regex(@"(?<![\w.])Activate\s*\(\s*\)|\.Activate\s*\(|(?<![\w.])Focus\s*\(\s*\)|\.Focus\s*\("), code);
        Assert.Contains("WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW", code);
        Assert.Contains("MA_NOACTIVATE", code);
        Assert.Contains("SWP_NOACTIVATE", code);
        // No click-through style: the child drags the widget and clicks its buttons.
        Assert.DoesNotMatch(new Regex(@"const\s+\w+\s+WS_EX_TRANSPARENT|\|\s*WS_EX_TRANSPARENT|0x0*20\b"), code);

        var xaml = Source("src/ParentalControl.Agent/WidgetWindow.xaml");
        Assert.Contains("ShowActivated=\"False\"", xaml);
        Assert.Contains("ShowInTaskbar=\"False\"", xaml);
        Assert.Contains("Topmost=\"True\"", xaml);
        Assert.Contains("SizeToContent=\"WidthAndHeight\"", xaml);
    }

    [Fact]
    public void A_drag_in_the_Fullscreen_Layout_keeps_the_user_layout()
    {
        var code = Source("src/ParentalControl.Agent/WidgetWindow.xaml.cs");
        var start = code.IndexOf("private void Window_MouseLeftButtonDown(", StringComparison.Ordinal);
        var end = code.IndexOf("\n    }\n", start, StringComparison.Ordinal);
        var body = code[start..end];
        var drag = body.IndexOf("DragMove();", StringComparison.Ordinal);
        var fullscreenReturn = body.IndexOf("if (_isFullscreenActive)", StringComparison.Ordinal);
        var save = body.IndexOf("_settings.Save();", StringComparison.Ordinal);
        Assert.True(drag >= 0 && fullscreenReturn > drag && save > fullscreenReturn);
        Assert.Contains("_isPreviewActive) return;", body);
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
