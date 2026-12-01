using ParentalControl.Core.Data;
using ParentalControl.Core.Models;

namespace ParentalControl.Core.Services;

/// <summary>What happened to an approved schedule change.</summary>
public enum ScheduleChangeOutcome
{
    /// <summary>Local Mode: the PC wrote the schedule tables and resolved the Grace Request.</summary>
    AppliedLocally,

    /// <summary>
    /// Server Mode: nothing changed on the PC. The bot of the PC does not run in Server Mode (server-telegram, design
    /// D1); the bot of the server writes the change into the policy and sends a Request Decision.
    /// </summary>
    ServerMode,
}

/// <summary>The result of <see cref="ScheduleChangeApproval.ApproveAsync"/>, with the values of the change for the texts.</summary>
public sealed record ScheduleChangeResult(ScheduleChangeOutcome Outcome, DateOnly TargetDate, DayOfWeek DayOfWeek, int Minutes,
    TimeOnly Start, TimeOnly End)
{
    /// <summary>True if the change is approved: the Grace Request is resolved and the child can get the notice.</summary>
    public bool IsApproved => Outcome is ScheduleChangeOutcome.AppliedLocally;
}

/// <summary>
/// The approval of a schedule change from the Telegram bot of the PC (buttons <c>app_exc</c> and <c>app_perm</c>). In
/// Local Mode it writes <c>schedule_exceptions</c> or <c>schedule_days</c> and resolves the Grace Request. In Server
/// Mode it changes nothing: server-telegram removed the Device Policy Edits, and the bot of the server makes the change
/// (spec server-mode, "Telegram schedule changes go through the server" is removed).
/// </summary>
public static class ScheduleChangeApproval
{
    /// <summary>The default values of a schedule change without a requested value (as before this change).</summary>
    private static readonly TimeOnly DefaultStart = new(8, 0);
    private static readonly TimeOnly DefaultEnd = new(21, 0);
    private const int DefaultMinutes = 120;

    /// <summary>Approves <paramref name="request"/> as a schedule exception (one day) or as a permanent day schedule.</summary>
    public static Task<ScheduleChangeResult> ApproveAsync(GraceRequest request, bool permanent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetDate = request.TargetDate ?? request.Date;
        var dayOfWeek = targetDate.ToDateTime(TimeOnly.MinValue).DayOfWeek;
        var start = request.RequestedStart ?? DefaultStart;
        var end = request.RequestedEnd ?? DefaultEnd;
        var minutes = request.RequestedMinutes > 0 ? request.RequestedMinutes : DefaultMinutes;
        ScheduleChangeResult Result(ScheduleChangeOutcome outcome) => new(outcome, targetDate, dayOfWeek, minutes, start, end);

        // Read the row now, not the copy of the last 30-second read: a PC that was paired a moment ago writes nothing.
        ServerLink? link;
        try { link = ServerMode.Refresh(); }
        catch (Exception) { link = ServerMode.Link; }
        if (link is not null)
            return Task.FromResult(Result(ScheduleChangeOutcome.ServerMode));

        if (permanent)
        {
            ScheduleRepository.SaveDaySchedule(new DaySchedule
            {
                UserId = request.UserId,
                DayOfWeek = dayOfWeek,
                DailyMinutes = minutes,
                ScheduleStart = start,
                ScheduleEnd = end,
            });
        }
        else
        {
            ScheduleExceptionRepository.Upsert(new ScheduleException
            {
                UserId = request.UserId,
                ExceptionDate = targetDate,
                DailyMinutes = minutes,
                ScheduleStart = start,
                ScheduleEnd = end,
                CreatedAt = DateTime.Now,
            });
        }
        GraceRequestRepository.Resolve(request.Id, "APPROVED");
        return Task.FromResult(Result(ScheduleChangeOutcome.AppliedLocally));
    }
}
