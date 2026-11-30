using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Domain.Tests.PolicySync;

/// <summary>Design D14: the days of a usage upload and the saved confirmation.</summary>
public class UsageUploadPlanTests
{
    private static readonly DateOnly Today = new(2031, 3, 10);

    [Fact]
    public void Two_offline_days_and_today_after_the_last_confirmation()
    {
        var days = UsageUploadPlan.Days(Today.AddDays(-3), Today.AddDays(-20), Today, 30);

        Assert.Equal([Today.AddDays(-2), Today.AddDays(-1), Today], days);
    }

    [Fact]
    public void Today_is_in_each_upload_also_after_a_confirmation_of_today()
    {
        Assert.Equal([Today], UsageUploadPlan.Days(Today.AddDays(-1), null, Today, 30));
        Assert.Equal([Today], UsageUploadPlan.Days(Today, null, Today, 30));
        Assert.Equal([Today], UsageUploadPlan.Days(Today.AddDays(5), null, Today, 30));
    }

    [Fact]
    public void First_upload_starts_at_the_first_day_with_data()
    {
        var days = UsageUploadPlan.Days(null, Today.AddDays(-2), Today, 30);

        Assert.Equal([Today.AddDays(-2), Today.AddDays(-1), Today], days);
    }

    [Fact]
    public void First_upload_without_data_sends_today()
    {
        Assert.Equal([Today], UsageUploadPlan.Days(null, null, Today, 30));
    }

    [Fact]
    public void Range_never_starts_before_the_retention()
    {
        var days = UsageUploadPlan.Days(Today.AddDays(-400), null, Today, 30);

        Assert.Equal(31, days.Count);
        Assert.Equal(Today.AddDays(-30), days[0]);
        Assert.Equal(Today, days[^1]);
    }

    [Fact]
    public void Saved_confirmation_is_at_most_yesterday()
    {
        Assert.Equal(Today.AddDays(-1), UsageUploadPlan.ConfirmedToSave(Today, Today));
        Assert.Equal(Today.AddDays(-1), UsageUploadPlan.ConfirmedToSave(Today.AddDays(1), Today));
        Assert.Equal(Today.AddDays(-4), UsageUploadPlan.ConfirmedToSave(Today.AddDays(-4), Today));
    }

    [Fact]
    public void The_day_before_goes_one_more_time_after_midnight()
    {
        // During the day the server confirms today; the PC saves yesterday, so the next upload sends only today.
        var saved = UsageUploadPlan.ConfirmedToSave(Today, Today);
        Assert.Equal([Today], UsageUploadPlan.Days(saved, null, Today, 30));

        // After midnight the day before goes one more time with all its minutes.
        var tomorrow = Today.AddDays(1);
        Assert.Equal([Today, tomorrow], UsageUploadPlan.Days(saved, null, tomorrow, 30));
    }
}
