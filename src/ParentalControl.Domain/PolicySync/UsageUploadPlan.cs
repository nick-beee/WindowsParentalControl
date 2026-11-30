namespace ParentalControl.Domain.PolicySync;

/// <summary>
/// The days of a usage upload (central-policy-server, design D14). The PC sends today on each upload and each earlier
/// day from <c>server_link.usage_confirmed_through</c> until the server confirms it, also after a time offline.
/// <para>
/// The PC saves the confirmed day at most as yesterday (<see cref="ConfirmedToSave"/>). So today is never "confirmed":
/// the first upload after midnight sends the day before one more time, with all its minutes, and the server replaces
/// the summary of that day.
/// </para>
/// </summary>
public static class UsageUploadPlan
{
    /// <summary>The most days in one request. A longer range goes in more requests.</summary>
    public const int MaxDaysPerRequest = 10;

    /// <summary>
    /// The days to send, from the oldest to today.
    /// </summary>
    /// <param name="confirmedThrough">The saved <c>usage_confirmed_through</c>, or null before the first confirmation.</param>
    /// <param name="firstDayWithData">The first day with usage data of a Restricted User, or null if there is none.</param>
    /// <param name="today">Today in the Control Time Zone.</param>
    /// <param name="retentionDays">The PC deletes older usage rows, so the range never starts before today minus this.</param>
    public static IReadOnlyList<DateOnly> Days(DateOnly? confirmedThrough, DateOnly? firstDayWithData, DateOnly today, int retentionDays)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(retentionDays);
        var start = confirmedThrough is { } confirmed ? confirmed.AddDays(1) : firstDayWithData ?? today;
        var oldest = today.AddDays(-retentionDays);
        if (start < oldest)
            start = oldest;
        if (start > today)
            start = today; // today is in each upload
        var days = new List<DateOnly>();
        for (var day = start; day <= today; day = day.AddDays(1))
            days.Add(day);
        return days;
    }

    /// <summary>The value to save after the server confirmed <paramref name="serverConfirmed"/>: at most yesterday.</summary>
    public static DateOnly ConfirmedToSave(DateOnly serverConfirmed, DateOnly today) =>
        serverConfirmed < today ? serverConfirmed : today.AddDays(-1);
}
