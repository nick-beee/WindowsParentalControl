using System.Text.Json;
using ParentalControl.Core.Data;
using ParentalControl.Core.ServerSync;
using ParentalControl.Core.Models;
using ParentalControl.Domain.PolicySync;
using ParentalControl.Domain.Sessions;

namespace ParentalControl.Service.ServerSync;

/// <summary>
/// The failures of the sync (design D9). Each failure goes to the log and to <c>server_link.last_error</c>; the event
/// <c>SERVER_SYNC</c> is written at most one time per hour for each kind.
/// </summary>
public sealed class ServerSyncReporter(Serilog.ILogger logger)
{
    public static readonly TimeSpan EventInterval = TimeSpan.FromHours(1);

    private readonly WarningLimit _events = new(EventInterval);

    /// <summary>The number of events that this reporter wrote (for the tests).</summary>
    public int EventsWritten { get; private set; }

    /// <summary>The kind of the last failure (for the tests).</summary>
    public string? LastKind { get; private set; }

    /// <param name="kind">A fixed label, for example "BadSignature" or "connection".</param>
    /// <param name="detail">A short English text. It has no data of the child.</param>
    public void Report(string kind, string detail)
    {
        LastKind = kind;
        var text = $"{kind}: {detail}";
        try { ServerLinkRepository.SetLastError(text); }
        catch (Exception ex) { logger.Warning(ex, "Could not store the last error of the server sync"); }

        if (!_events.Take(kind, TimeSpan.FromMilliseconds(Environment.TickCount64), out var suppressed))
        {
            logger.Debug("Server sync failure {Kind}: {Detail}", kind, detail);
            return;
        }
        logger.Warning("Server sync failure {Kind}: {Detail} ({Suppressed} more of this kind in the last hour). The PC keeps the applied policy.",
            kind, detail, suppressed);
        if (StorageHealth.Shared.TryWrite(() => EventRepository.LogEvent("SYSTEM", EventType.SERVER_SYNC, text), "server sync event", logger))
            EventsWritten++;
    }
}

/// <summary>
/// One connection of the sync worker to the Policy Server (design D4, D8, D9, D18): one poll per call of
/// <see cref="PollOnceAsync"/>. A valid newer revision applies; each failure keeps the applied tables (fail closed).
/// The Server Commands of an answer run after the server <c>Date</c> of that answer is recorded.
/// </summary>
public sealed class ServerSyncSession
{
    private readonly ServerDeviceClient _client;
    private readonly ServerPolicySync _policySync;
    private readonly IServerCommandRunner _runner;
    private readonly ServerSyncReporter _reporter;
    private readonly Serilog.ILogger _logger;
    private readonly ServerCommandRepository _commandLog;
    private readonly ServerTelegramSync? _telegram;

    /// <param name="telegram">The Request Decisions of the poll answers (server-telegram); null in the tests of the sync without them.</param>
    public ServerSyncSession(ServerDeviceClient client, ServerPolicySync policySync, IServerCommandRunner runner,
        ServerSyncReporter reporter, Serilog.ILogger logger, ServerTelegramSync? telegram = null)
    {
        _telegram = telegram;
        _client = client;
        _policySync = policySync;
        _runner = runner;
        _reporter = reporter;
        _logger = logger;
        // The time of the receipt is server time when the PC has one, so the child cannot move the retention.
        _commandLog = new ServerCommandRepository(() => client.Clock.ServerNow ?? DateTimeOffset.UtcNow);
    }

    public ServerDeviceClient Client => _client;

    /// <summary>
    /// One long poll. The worker polls again at once after <see cref="ServerPollOutcome.Ok"/> and waits with
    /// <see cref="ServerSyncRetry"/> after the other outcomes. The commands of an answer run also if its revision is refused.
    /// </summary>
    public async Task<ServerPollOutcome> PollOnceAsync(CancellationToken cancellationToken)
    {
        // The applied revision of the database, not of the start: the apply of an earlier poll raised it.
        var link = ServerLinkRepository.Get();
        if (link is null || link.HasOtherConnection(_client.Link))
            return ServerPollOutcome.Failed; // the worker stops or starts again this connection at its next read of server_link

        await FlushResultsAsync(cancellationToken);

        ServerResponse response;
        try
        {
            response = await _client.PollAsync(link.AppliedRevision, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TimeoutException or IOException or OperationCanceledException)
        {
            _reporter.Report("connection", $"{ex.GetType().Name}: {ex.Message}");
            return ServerPollOutcome.Failed;
        }

        switch (response.Status)
        {
            case DeviceRoutes.NothingNewStatus:
                ServerLinkRepository.RecordContact(DateTime.UtcNow, removedByServer: false);
                ServerLinkRepository.SetLastError(null);
                return ServerPollOutcome.Ok;

            case DeviceRoutes.RemovedStatus:
                // The parent removed the Device on the server. The PC keeps the policy and stays in Server Mode (design D9).
                ServerLinkRepository.RecordContact(DateTime.UtcNow, removedByServer: true);
                _reporter.Report("removed", "The server removed this Device (HTTP 410). The PC keeps the applied policy.");
                return ServerPollOutcome.Failed;

            case 200:
                ServerLinkRepository.RecordContact(DateTime.UtcNow, removedByServer: false);
                var outcome = await HandleAnswerAsync(link, response.Body, cancellationToken);
                if (outcome == ServerPollOutcome.Ok)
                    ServerLinkRepository.SetLastError(null);
                return outcome;

            default:
                _reporter.Report("http", DeviceRefusal.Describe(response.Status, response.Body));
                return ServerPollOutcome.Failed;
        }
    }

    private async Task<ServerPollOutcome> HandleAnswerAsync(ServerLink link, byte[] body, CancellationToken cancellationToken)
    {
        PollResponse answer;
        try
        {
            answer = PolicyJson.Deserialize<PollResponse>(body);
        }
        catch (JsonException ex)
        {
            _reporter.Report("malformed", $"The poll answer is not valid: {ex.Message}");
            return ServerPollOutcome.Failed;
        }

        // A refused revision does not stop the commands of the same answer (design D18: a command expires after 2 minutes).
        var ok = true;
        if (answer.Revision is { } signed)
            ok = ApplyRevision(link, signed);

        foreach (var command in answer.Commands ?? [])
        {
            if (command is null)
                continue;
            await RunCommandAsync(link, command, cancellationToken);
        }

        // server-telegram, design D8: the decisions after the revision of the same answer, so an approval finds its
        // revision applied and the child never sees "+30" before the minutes count.
        if (answer.Decisions is { Count: > 0 } decisions && _telegram is not null)
        {
            try
            {
                await _telegram.ApplyDecisionsAsync(_client, link, decisions, _reporter, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "The Request Decisions of a poll answer failed; the server sends them again");
            }
        }

        await FlushResultsAsync(cancellationToken);
        return ok ? ServerPollOutcome.Ok : ServerPollOutcome.RevisionRefused;
    }

    /// <summary>The check of design D6, D8 and the apply in one transaction. False for a refusal or a failed apply.</summary>
    private bool ApplyRevision(ServerLink link, SignedDocument signed)
    {
        var check = PolicyRevisionCheck.Check(signed.Document, signed.Signature, link.ServerKey, link.DeviceId, link.AppliedRevision);
        if (!check.IsValid)
        {
            _reporter.Report(check.Refusal.ToString(), check.Detail ?? "The revision is not valid.");
            return false;
        }
        try
        {
            _policySync.Apply(check.Document!);
            return true;
        }
        catch (PolicyApplyException ex)
        {
            _reporter.Report(ex.Refusal.ToString(), ex.Message);
        }
        catch (Exception ex)
        {
            // The transaction rolled back: the PC keeps the complete old revision.
            _logger.Error(ex, "The apply of revision {Revision} failed; the PC keeps the applied policy", check.Document!.Revision);
            _reporter.Report("apply", $"{ex.GetType().Name}: {ex.Message}");
        }
        return false;
    }

    /// <summary>
    /// The check of design D18 with the server time of the request clock, the record of the id before the run, the run
    /// through the code of the local route, and the save of the result.
    /// </summary>
    private async Task RunCommandAsync(ServerLink link, SignedDocument signed, CancellationToken cancellationToken)
    {
        ServerCommandCheckResult check;
        try
        {
            check = ServerCommandCheck.Check(signed.Document, signed.Signature, link.ServerKey, link.DeviceId,
                _client.Clock.ServerNow, _commandLog);
        }
        catch (Exception ex)
        {
            // The id could not be recorded (for example a full disk): the command does not run.
            _reporter.Report("command", $"{ex.GetType().Name}: {ex.Message}");
            return;
        }

        if (!check.IsValid)
        {
            if (check.Refusal == ServerCommandRefusal.AlreadySeen)
                _logger.Information("Server Command not run again: {Detail}", check.Detail);
            else
                _reporter.Report("command_" + check.Refusal, check.Detail ?? "The command is not valid.");
            return;
        }

        var command = check.Command!;
        var result = await _runner.RunAsync(command, cancellationToken);
        try
        {
            ServerCommandRepository.SetResult(command.CommandId, result.Result, result.Detail);
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not store the result of Server Command {CommandId}", command.CommandId);
        }
        StorageHealth.Shared.TryWrite(() => EventRepository.LogEvent(command.Sid, EventType.SERVER_COMMAND,
            $"{ServerCommandCheck.WireName(command.Kind)}: {result.Result}"), "server command event", _logger);
    }

    /// <summary>
    /// Sends each saved result that the server does not have. A network error or a server error stops the flush; the
    /// next poll sends the rest. A refusal of the server for one result (4xx) ends the retry of that result.
    /// </summary>
    public async Task FlushResultsAsync(CancellationToken cancellationToken)
    {
        List<UnsentCommandResult> unsent;
        try { unsent = ServerCommandRepository.GetUnsentResults(); }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not read the unsent results of the Server Commands");
            return;
        }

        foreach (var item in unsent)
        {
            ServerResponse response;
            try
            {
                response = await _client.SendCommandResultAsync(item.CommandId, new ServerCommandResult(item.Result, item.Detail), cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                _logger.Information("The result of Server Command {CommandId} is not sent yet: {Error}", item.CommandId, ex.Message);
                return;
            }

            if (response.Status is >= 200 and < 300 || response.Status is >= 400 and < 500 and not (401 or 408 or 429))
            {
                if (response.Status >= 400)
                    _logger.Warning("The server refused the result of Server Command {CommandId} with HTTP {Status}", item.CommandId, response.Status);
                ServerCommandRepository.MarkResultSent(item.CommandId);
            }
            else
            {
                _logger.Information("The result of Server Command {CommandId} is not sent yet: HTTP {Status}", item.CommandId, response.Status);
                return;
            }
        }
    }
}
