using ParentalControl.Domain.Sessions;

namespace ParentalControl.Domain.Tests.Sessions;

public class LockMessageRetryTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private static SessionMessageResult Result(bool sent, int ms, int response = SessionMessageResult.IdOk, int error = 0) =>
        new(sent, response, error, TimeSpan.FromMilliseconds(ms));

    [Fact]
    public void Message_that_closes_at_once_after_an_unlock_did_not_show()
    {
        // VM 102, issue #115: 73 ms after the unlock, the call returned true with IDOK after 62 ms.
        var result = Result(sent: true, ms: 62);
        Assert.False(LockMessageRetry.WasShown(result));
        Assert.Equal(LockMessageRetry.RetryDelay, LockMessageRetry.NextDelay(result, attempts: 1, TimeSpan.FromMilliseconds(62), Timeout));
    }

    [Fact]
    public void Message_until_its_timeout_showed()
    {
        // VM 102: the same call 300 ms later lasted 5002 ms, and the screenshot showed the message.
        var result = Result(sent: true, ms: 5002);
        Assert.True(LockMessageRetry.WasShown(result));
        Assert.Null(LockMessageRetry.NextDelay(result, attempts: 2, TimeSpan.FromMilliseconds(5400), Timeout));
    }

    [Fact]
    public void Message_that_the_child_closes_after_one_second_showed()
    {
        Assert.True(LockMessageRetry.WasShown(Result(sent: true, ms: 1000)));
        Assert.False(LockMessageRetry.WasShown(Result(sent: true, ms: 999)));
    }

    [Fact]
    public void Failed_call_did_not_show_and_is_tried_again()
    {
        var result = Result(sent: false, ms: 3000, response: 0, error: 5);
        Assert.False(LockMessageRetry.WasShown(result));
        Assert.Equal(LockMessageRetry.RetryDelay, LockMessageRetry.NextDelay(result, attempts: 1, TimeSpan.FromMilliseconds(5), Timeout));
    }

    [Fact]
    public void No_try_after_the_last_try()
    {
        var result = Result(sent: true, ms: 50);
        Assert.NotNull(LockMessageRetry.NextDelay(result, LockMessageRetry.MaxAttempts - 1, TimeSpan.FromSeconds(1), Timeout));
        Assert.Null(LockMessageRetry.NextDelay(result, LockMessageRetry.MaxAttempts, TimeSpan.FromSeconds(1), Timeout));
    }

    [Fact]
    public void No_try_that_ends_after_the_budget()
    {
        var result = Result(sent: false, ms: 2000, response: 0, error: 1460);
        // 2.5 s + 0.5 s + 5 s = 8 s: the last try still ends inside the budget.
        Assert.NotNull(LockMessageRetry.NextDelay(result, attempts: 1, TimeSpan.FromMilliseconds(2500), Timeout));
        Assert.Null(LockMessageRetry.NextDelay(result, attempts: 1, TimeSpan.FromMilliseconds(2501), Timeout));
    }

    [Fact]
    public void Three_fast_tries_after_an_unlock_and_the_last_ends_inside_the_budget()
    {
        // Each try closes after 62 ms, as right after the unlock on VM 102.
        var fast = Result(sent: true, ms: 62);
        var spent = TimeSpan.Zero;
        var attempts = 0;
        while (true)
        {
            attempts++;
            spent += fast.Elapsed;
            var delay = LockMessageRetry.NextDelay(fast, attempts, spent, Timeout);
            if (delay is null)
                break;
            // The next try can wait its full timeout: it still ends inside the budget.
            Assert.True(spent + delay.Value + Timeout <= LockMessageRetry.Budget);
            spent += delay.Value;
        }
        Assert.Equal(LockMessageRetry.MaxAttempts, attempts);
    }

    [Fact]
    public void Budget_leaves_two_seconds_for_the_lock_within_10_seconds_after_an_unlock()
    {
        Assert.True(LockMessageRetry.Budget + TimeSpan.FromSeconds(2) <= TimeSpan.FromSeconds(10));
    }
}
