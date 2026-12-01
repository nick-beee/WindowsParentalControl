using ParentalControl.Domain.Sessions;

namespace ParentalControl.Domain.Tests.Sessions;

public class LockMessageSlotsTests
{
    private const int Session = 1;
    private const int OtherSession = 2;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);
    private static readonly DateTime T0 = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void First_lock_sends_the_message()
    {
        var slots = new LockMessageSlots(Interval);
        Assert.Equal(LockMessageStart.Message, slots.TryStart(Session, T0));
    }

    [Fact]
    public void Second_lock_during_the_message_does_nothing()
    {
        // Issue #115: a second tick must not lock while the child reads the message of the first tick.
        var slots = new LockMessageSlots(Interval);
        Assert.Equal(LockMessageStart.Message, slots.TryStart(Session, T0));
        Assert.Equal(LockMessageStart.Busy, slots.TryStart(Session, T0.AddSeconds(2)));
        Assert.Equal(LockMessageStart.Message, slots.TryStart(OtherSession, T0.AddSeconds(2)));
    }

    [Fact]
    public void Shown_message_takes_the_slot_for_10_seconds()
    {
        var slots = new LockMessageSlots(Interval);
        slots.TryStart(Session, T0);
        slots.Finish(Session, T0);
        Assert.Equal(LockMessageStart.NoMessage, slots.TryStart(Session, T0.AddSeconds(10)));
        slots.Finish(Session, null);
        Assert.Equal(LockMessageStart.Message, slots.TryStart(Session, T0.AddSeconds(10.001)));
    }

    [Fact]
    public void Message_that_did_not_show_leaves_the_slot_free()
    {
        // Issue #115: before the fix, a message that closed at once took the slot, and the next unlock got no message.
        var slots = new LockMessageSlots(Interval);
        slots.TryStart(Session, T0);
        slots.Finish(Session, null);
        Assert.Equal(LockMessageStart.Message, slots.TryStart(Session, T0.AddSeconds(1)));
    }

    [Fact]
    public void Lock_without_a_message_keeps_the_last_shown_message()
    {
        var slots = new LockMessageSlots(Interval);
        slots.TryStart(Session, T0);
        slots.Finish(Session, T0);
        Assert.Equal(LockMessageStart.NoMessage, slots.TryStart(Session, T0.AddSeconds(4)));
        slots.Finish(Session, null);
        Assert.Equal(LockMessageStart.Message, slots.TryStart(Session, T0.AddSeconds(11)));
    }
}
