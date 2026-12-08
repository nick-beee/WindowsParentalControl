namespace ParentalControl.Domain.Schedule;

/// <summary>
/// The child message of a later end of today (change <c>bedtime-extension</c>, design D7). It keeps the last seen end
/// of today for each user. <see cref="Observe"/> and <see cref="Take"/> both give a later end of the same day only once,
/// so the tick and an approval path never show the same end twice. The first end of a day (also after a restart) and an
/// earlier end give nothing. Not thread safe: the caller holds a lock.
/// </summary>
public sealed class TodayEndNotice
{
    private readonly Dictionary<int, (DateOnly Day, TimeOnly End)> _seen = new();

    /// <summary>The new end if it is later than the seen end of the same day; else null. Stores the end in each case.</summary>
    public TimeOnly? Observe(int userId, DateOnly day, TimeOnly end)
    {
        var later = _seen.TryGetValue(userId, out var seen) && seen.Day == day && end > seen.End ? end : (TimeOnly?)null;
        _seen[userId] = (day, end);
        return later;
    }

    /// <summary>
    /// The same rule as <see cref="Observe"/>, for a path that shows the end in its own message. A user without a seen
    /// end gives the end too, because the path knows that the end just changed.
    /// </summary>
    public TimeOnly? Take(int userId, DateOnly day, TimeOnly end, TimeOnly? endBefore = null)
    {
        TimeOnly? later;
        if (_seen.TryGetValue(userId, out var seen) && seen.Day == day)
            later = end > seen.End ? end : null;
        else
            later = endBefore is { } before && end > before ? end : null;
        _seen[userId] = (day, end);
        return later;
    }
}
