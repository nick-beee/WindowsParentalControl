using System.Globalization;
using ParentalControl.Core.Data;
using ParentalControl.Core.Models;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Core.Services;

/// <summary>What happened to an approved schedule change (design D13).</summary>
public enum ScheduleChangeOutcome
{
    /// <summary>Local Mode: the PC wrote the schedule tables and resolved the Grace Request.</summary>
    AppliedLocally,

    /// <summary>Server Mode: the server accepted the Device Policy Edit; the PC resolved the Grace Request.</summary>
    AcceptedByServer,

    /// <summary>Server Mode: no answer of the server. Nothing changed on the PC.</summary>
    ServerUnreachable,

    /// <summary>Server Mode: the server refused the edit. Nothing changed on the PC.</summary>
    RefusedByServer,

    /// <summary>The Grace Request names no user of the PC. Nothing changed.</summary>
    UnknownUser,
}

/// <summary>The result of <see cref="ScheduleChangeApproval.ApproveAsync"/>, with the values of the change for the texts.</summary>
public sealed record ScheduleChangeResult(ScheduleChangeOutcome Outcome, DateOnly TargetDate, DayOfWeek DayOfWeek, int Minutes,
    TimeOnly Start, TimeOnly End, long? Revision = null)
{
    /// <summary>True if the change is approved: the Grace Request is resolved and the child can get the notice.</summary>
    public bool IsApproved => Outcome is ScheduleChangeOutcome.AppliedLocally or ScheduleChangeOutcome.AcceptedByServer;
}

/// <summary>
/// The approval of a schedule change from Telegram (buttons <c>app_exc</c> and <c>app_perm</c>; central-policy-server,
/// design D13). In Local Mode it writes <c>schedule_exceptions</c> or <c>schedule_days</c> as before. In Server Mode it
/// sends a Device Policy Edit to the Policy Server and writes no schedule table: the PC applies the change only from
/// the next Policy Revision. It resolves the Grace Request only after a local write or an accepted edit, so after a
/// failure the parent can approve again.
/// </summary>
public static class ScheduleChangeApproval
{
    /// <summary>
    /// Sends a Device Policy Edit to the server and gives its answer, or null if the server did not answer. The service
    /// sets it to the client of its sync worker (<c>ServerSyncWorker.CurrentClient</c>). Null (no service, no connection)
    /// counts as "not reachable".
    /// </summary>
    public static Func<DevicePolicyEdit, CancellationToken, Task<DevicePolicyEditResult?>>? SendPolicyEdit { get; set; }

    /// <summary>The wait for the answer of the server. A Telegram callback must get its answer soon.</summary>
    public static readonly TimeSpan ServerTimeout = TimeSpan.FromSeconds(10);

    /// <summary>The default values of a schedule change without a requested value (as before this change).</summary>
    private static readonly TimeOnly DefaultStart = new(8, 0);
    private static readonly TimeOnly DefaultEnd = new(21, 0);
    private const int DefaultMinutes = 120;

    /// <summary>Approves <paramref name="request"/> as a schedule exception (one day) or as a permanent day schedule.</summary>
    public static async Task<ScheduleChangeResult> ApproveAsync(GraceRequest request, bool permanent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var targetDate = request.TargetDate ?? request.Date;
        var dayOfWeek = targetDate.ToDateTime(TimeOnly.MinValue).DayOfWeek;
        var start = request.RequestedStart ?? DefaultStart;
        var end = request.RequestedEnd ?? DefaultEnd;
        var minutes = request.RequestedMinutes > 0 ? request.RequestedMinutes : DefaultMinutes;
        ScheduleChangeResult Result(ScheduleChangeOutcome outcome, long? revision = null) =>
            new(outcome, targetDate, dayOfWeek, minutes, start, end, revision);

        // Read the row now, not the copy of the last 30-second read: an approval right after a Pairing must go to the
        // server, else the next revision would remove the local change.
        ServerLink? link;
        try { link = ServerMode.Refresh(); }
        catch (Exception) { link = ServerMode.Link; }
        if (link is null)
        {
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
            return Result(ScheduleChangeOutcome.AppliedLocally);
        }

        if (UserRepository.GetById(request.UserId) is not { } user)
            return Result(ScheduleChangeOutcome.UnknownUser);

        var edit = BuildEdit(user.Sid, request.Id, permanent, targetDate, dayOfWeek, minutes, start, end);
        DevicePolicyEditResult? answer = null;
        if (SendPolicyEdit is { } send)
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(ServerTimeout);
            try
            {
                answer = await send(edit, timeout.Token);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                answer = null; // a network error or the timeout: not reachable
            }
        }

        if (answer is null)
            return Result(ScheduleChangeOutcome.ServerUnreachable);
        if (!answer.Accepted)
            return Result(ScheduleChangeOutcome.RefusedByServer);
        GraceRequestRepository.Resolve(request.Id, "APPROVED");
        return Result(ScheduleChangeOutcome.AcceptedByServer, answer.Revision);
    }

    /// <summary>The Device Policy Edit of an approved schedule change (design D13). <c>dayOfWeek</c> uses 0 = Sunday, as <c>schedule_days</c>.</summary>
    public static DevicePolicyEdit BuildEdit(string sid, long graceRequestId, bool permanent, DateOnly targetDate, DayOfWeek dayOfWeek,
        int minutes, TimeOnly start, TimeOnly end) =>
        new(permanent ? DevicePolicyEdit.KindScheduleDay : DevicePolicyEdit.KindScheduleException,
            sid,
            permanent ? null : targetDate,
            permanent ? (int)dayOfWeek : null,
            minutes,
            start.ToString("HH:mm", CultureInfo.InvariantCulture),
            end.ToString("HH:mm", CultureInfo.InvariantCulture),
            graceRequestId);
}
