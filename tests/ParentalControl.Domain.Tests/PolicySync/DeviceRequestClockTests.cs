using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>Design D5: the request time is the last server <c>Date</c> plus the elapsed monotonic time.</summary>
public class DeviceRequestClockTests
{
    private static readonly DateTimeOffset ServerDate = new(2026, 11, 30, 18, 0, 0, TimeSpan.Zero);

    private DateTimeOffset _system = new(2026, 11, 30, 17, 58, 0, TimeSpan.Zero);
    private long _ticks = 1_000_000;

    private DeviceRequestClock NewClock() => new(() => _system, () => _ticks);

    [Fact]
    public void Before_the_first_answer_the_request_time_is_the_system_clock()
    {
        var clock = NewClock();

        Assert.False(clock.HasServerTime);
        Assert.Null(clock.ServerNow);
        Assert.Equal(_system, clock.RequestTime);
    }

    [Fact]
    public void After_an_answer_the_request_time_is_server_time_plus_ticks()
    {
        var clock = NewClock();
        clock.RecordServerDate(ServerDate);

        _ticks += 90_500;
        _system = _system.AddDays(3);

        Assert.True(clock.HasServerTime);
        Assert.Equal(ServerDate.AddMilliseconds(90_500), clock.ServerNow);
        Assert.Equal(ServerDate.AddMilliseconds(90_500), clock.RequestTime);
    }

    [Fact]
    public void Clock_set_back_by_the_child_does_not_change_the_request_time()
    {
        var clock = NewClock();
        clock.RecordServerDate(ServerDate);

        _system = _system.AddHours(-1);
        _ticks += 60_000;

        Assert.Equal(ServerDate.AddMinutes(1), clock.RequestTime);
    }

    [Fact]
    public void A_newer_answer_moves_the_anchor()
    {
        var clock = NewClock();
        clock.RecordServerDate(ServerDate);
        _ticks += 10_000;

        clock.RecordServerDate(ServerDate.AddMinutes(5));
        _ticks += 1_000;

        Assert.Equal(ServerDate.AddMinutes(5).AddSeconds(1), clock.ServerNow);
    }

    [Fact]
    public void Server_date_with_an_offset_gives_UTC()
    {
        var clock = NewClock();
        clock.RecordServerDate(new DateTimeOffset(2026, 11, 30, 19, 0, 0, TimeSpan.FromHours(1)));

        Assert.Equal(TimeSpan.Zero, clock.ServerNow!.Value.Offset);
        Assert.Equal(ServerDate, clock.ServerNow);
    }
}
