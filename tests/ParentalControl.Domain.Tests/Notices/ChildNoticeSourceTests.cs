using System.Text.RegularExpressions;

namespace ParentalControl.Domain.Tests.Notices;

/// <summary>
/// A static scan of the Windows-only parts of the change <c>child-overlay-notices</c>, so that the Mac and CI check
/// them: the overlay and the prompt dialog never take the activation when they show, the status answer carries the
/// Child Notices in both paths, and only the messages without a wait become Child Notices.
/// </summary>
public class ChildNoticeSourceTests
{
    private static string Source(string relative) => File.ReadAllText(Path.Combine(RepoRoot(), relative));

    [Fact]
    public void The_overlay_never_takes_the_activation()
    {
        var code = Source("src/ParentalControl.Agent/NoticeOverlayWindow.xaml.cs");
        Assert.DoesNotMatch(new Regex(@"\.Activate\s*\(|\bActivate\s*\(\s*\)|\.Focus\s*\(|\bFocus\s*\(\s*\)"), code);
        Assert.Contains("WS_EX_NOACTIVATE", code);
        Assert.Contains("WS_EX_TRANSPARENT", code);
        Assert.Contains("WS_EX_TOOLWINDOW", code);
        Assert.Contains("MA_NOACTIVATE", code);
        Assert.Contains("SWP_NOACTIVATE", code);

        var xaml = Source("src/ParentalControl.Agent/NoticeOverlayWindow.xaml");
        Assert.Contains("ShowActivated=\"False\"", xaml);
        Assert.Contains("ShowInTaskbar=\"False\"", xaml);
        Assert.Contains("Topmost=\"True\"", xaml);
        // No button: the overlay lets each click through.
        Assert.DoesNotMatch(new Regex(@"<\s*Button\b"), xaml);
    }

    [Fact]
    public void The_prompt_dialog_does_not_activate_itself_when_it_shows()
    {
        var code = Source("src/ParentalControl.Agent/PromptDialogWindow.xaml.cs");
        Assert.DoesNotMatch(new Regex(@"(?<![\w.])Activate\s*\(\s*\)|(?<![\w.])Focus\s*\(\s*\)"), code);
        Assert.Contains("ShowActivated=\"False\"", Source("src/ParentalControl.Agent/PromptDialogWindow.xaml"));
    }

    [Fact]
    public void Both_paths_of_the_status_answer_carry_the_notices()
    {
        var code = Source("src/ParentalControl.Service/AgentRequests.cs");
        var start = code.IndexOf("public AgentStatus Status(", StringComparison.Ordinal);
        var end = code.IndexOf("public void RestoreCaptureRequest(", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        var body = code[start..end];

        var builds = Regex.Matches(body, @"new AgentStatus\(").Count;
        Assert.Equal(2, builds);
        Assert.Equal(builds, Regex.Matches(body, @"\bnotices:\s*notices\b").Count);
    }

    [Fact]
    public void Only_a_message_without_a_wait_becomes_a_notice()
    {
        var code = Source("src/ParentalControl.Core/Platform/NotificationManager.cs");
        Assert.Matches(new Regex(@"if \(!wait && ChildNotices\.TryPost\("), code);
        Assert.Single(Regex.Matches(code, @"ChildNotices\.TryPost\("));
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
