using ParentalControl.Core.Data;
using ParentalControl.Core.ServerSync;
using ParentalControl.Core.Services;
using ParentalControl.Domain.PolicySync;

namespace ParentalControl.Service.ServerSync;

/// <summary>
/// The sync worker of Server Mode (central-policy-server, design D1, D4, D5, D9). It reads <c>server_link</c> at the
/// start and then every 30 seconds. While the row exists, it runs one connection to the Policy Server: a long poll,
/// the apply of each valid newer revision, the Server Commands, and the slot of the usage upload. A deleted row stops
/// the connection. In Local Mode the worker only reads the row: no key, no HTTP client, no request.
/// <para>
/// Fail closed (design D9): no failure changes the policy tables or goes back to Local Mode. After a failure the
/// worker waits 5 seconds, then two times longer, at most 5 minutes; while the server sends a revision that the PC
/// refuses, at most 30 seconds (<see cref="ServerSyncRetry"/>).
/// </para>
/// </summary>
public sealed class ServerSyncWorker : BackgroundService
{
    public static readonly TimeSpan ModeReadInterval = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan UsageUploadInterval = TimeSpan.FromMinutes(5);

    /// <summary>The time between two checks for the first server answer before the first usage upload.</summary>
    private static readonly TimeSpan FeatureWaitInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MinPollSpacing = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CleanupInterval = TimeSpan.FromHours(1);

#if VM_TEST
    /// <summary>
    /// The test switch of task 6.5, only in a build with <c>-p:VmTest=true</c>: the path of a file. While that file
    /// exists, the apply of a revision waits inside its transaction, so a test can stop the service in the middle of it.
    /// </summary>
    private const string TestApplyWaitEnv = "PARENTAL_CONTROL_TEST_APPLY_WAIT";
#endif

    private readonly ServiceStartup? _startup;
    private readonly ServerPolicySync _policySync;
    private readonly IServerCommandRunner _runner;
    private readonly IServerUsageUploader _usageUploader;
    private readonly Serilog.ILogger _logger;
    private readonly ServerSyncReporter _reporter;
    private readonly DeviceRequestClock _clock;
    private readonly ServerTelegramSync _telegram;
    private Connection? _connection;
    private bool _unfinishedClosed;

    public ServerSyncWorker(ServerPolicySync policySync, IServerCommandRunner runner, IServerUsageUploader usageUploader,
        Serilog.ILogger logger, ServiceStartup? startup = null, DeviceRequestClock? clock = null, ServerTelegramSync? telegram = null)
    {
        _telegram = telegram ?? new ServerTelegramSync(logger);
        _policySync = policySync;
        _runner = runner;
        _usageUploader = usageUploader;
        _logger = logger;
        _startup = startup;
        _clock = clock ?? DeviceRequestClock.CreateDefault();
        _reporter = new ServerSyncReporter(logger);
    }

    /// <summary>Opens the Device Key of a connection. Tests give a software key.</summary>
    public Func<ServerLink, DeviceKeyHandle> OpenDeviceKey { get; init; } = _ => DeviceKeyStore.OpenMachineKey();

    /// <summary>Makes the HTTP handler of a connection; null gives the real handler with the TLS check. Tests give a fake server.</summary>
    public Func<ServerLink, HttpMessageHandler>? CreateHandler { get; init; }

    /// <summary>The wait between two reads of <c>server_link</c>. Tests use a short wait.</summary>
    public TimeSpan ReadInterval { get; init; } = ModeReadInterval;

    /// <summary>The request clock of the worker (the server time of design D5).</summary>
    public DeviceRequestClock Clock => _clock;

    public ServerSyncReporter Reporter => _reporter;

    /// <summary>The client of the running connection, or null in Local Mode and before the first connection.</summary>
    public ServerDeviceClient? CurrentClient => Volatile.Read(ref _connection)?.Session.Client;

    /// <summary>The Telegram part of the sync (server-telegram): the request page wakes its outbox.</summary>
    public ServerTelegramSync Telegram => _telegram;

    /// <summary>The time between two rounds of the outbox of alerts, requests and acks (server-telegram).</summary>
    public static readonly TimeSpan OutboxInterval = TimeSpan.FromSeconds(5);

    /// <summary>True while a connection to the Policy Server runs.</summary>
    public bool IsConnectionRunning => Volatile.Read(ref _connection) is not null;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (_startup is not null)
            await _startup.WaitReadyAsync(stoppingToken);

#if VM_TEST
        var applyWaitFile = Environment.GetEnvironmentVariable(TestApplyWaitEnv);
        if (!string.IsNullOrWhiteSpace(applyWaitFile))
        {
            _logger.Warning("Test switch {Env} is set: the apply of a revision waits while {File} exists", TestApplyWaitEnv, applyWaitFile);
            PolicyRevisionStore.InsideTransactionForTest = () =>
            {
                var waited = System.Diagnostics.Stopwatch.StartNew();
                while (File.Exists(applyWaitFile) && waited.Elapsed < TimeSpan.FromMinutes(10))
                    Thread.Sleep(200);
            };
        }
#endif

        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await CheckModeAsync(stoppingToken);
                try { await Task.Delay(ReadInterval, stoppingToken); }
                catch (OperationCanceledException) { break; }
            }
        }
        finally
        {
            await StopConnectionAsync();
        }
    }

    /// <summary>
    /// One read of <c>server_link</c> (design D1): starts, keeps, starts again or stops the connection. Public for the
    /// tests. It never throws: a failed read keeps the current state.
    /// </summary>
    public async Task CheckModeAsync(CancellationToken stoppingToken)
    {
        ServerLink? link;
        try
        {
            link = ServerMode.Refresh();
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "Could not read server_link; the sync keeps its state");
            return;
        }

        var current = Volatile.Read(ref _connection);
        if (current is not null && (link is null || link.HasOtherConnection(current.Session.Client.Link) || current.Loop.IsCompleted))
        {
            await StopConnectionAsync();
            current = null;
            if (link is null)
                _logger.Information("Server Mode ended (no server_link row): the sync stops. The PC keeps the applied policy.");
        }

        if (link is not null && current is null)
            StartConnection(link, stoppingToken);
    }

    private void StartConnection(ServerLink link, CancellationToken stoppingToken)
    {
        if (!_unfinishedClosed)
        {
            _unfinishedClosed = true;
            // A command whose id is in the table without a result did not run to its end before a stop: it never runs again.
            try
            {
                var unfinished = ServerCommandRepository.FailUnfinished(ServerCommandResult.Failed, "The service stopped before the command ran to its end.");
                if (unfinished > 0)
                    _logger.Warning("{Count} Server Command(s) did not run to their end before the last stop", unfinished);
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "Could not close the unfinished Server Commands");
            }
        }

        DeviceKeyHandle? key = null;
        ServerDeviceClient? client = null;
        try
        {
            key = OpenDeviceKey(link);
            client = new ServerDeviceClient(link, key.Key, _clock, CreateHandler?.Invoke(link));
        }
        catch (Exception ex)
        {
            client?.Dispose();
            key?.Dispose();
            // No key or a bad address: no request, and the next read of server_link tries again (fail closed).
            _reporter.Report("setup", $"{ex.GetType().Name}: {ex.Message}");
            return;
        }

        // A new or a changed row: the Admin app can have applied the first revision of a Pairing in its own process,
        // which this process did not see. Read the category tables again and run the break rule path.
        _policySync.OnAppliedElsewhere();
        ServerContact.WaitForFeatures();

        var session = new ServerSyncSession(client, _policySync, _runner, _reporter, _logger, _telegram);
        var cts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var loop = Task.Run(() => RunConnectionAsync(session, cts.Token), CancellationToken.None);
        Volatile.Write(ref _connection, new Connection(session, key, cts, loop));
        _logger.Information("Server Mode: the sync with {Server} starts (Device {DeviceId}, applied revision {Revision})",
            link.ServerUrl, link.DeviceId, link.AppliedRevision);
    }

    private async Task StopConnectionAsync()
    {
        var connection = Interlocked.Exchange(ref _connection, null);
        if (connection is null)
            return;
        connection.Cancellation.Cancel();
        try { await connection.Loop.WaitAsync(TimeSpan.FromSeconds(10)); }
        catch (Exception) { /* the loop ends with a cancellation */ }
        connection.Session.Client.Dispose();
        connection.Key.Dispose();
        connection.Cancellation.Dispose();
    }

    private async Task RunConnectionAsync(ServerSyncSession session, CancellationToken cancellationToken)
    {
        var usage = Task.Run(() => RunUsageLoopAsync(session, cancellationToken), CancellationToken.None);
        var outbox = Task.Run(() => RunOutboxLoopAsync(session, cancellationToken), CancellationToken.None);
        var retry = new ServerSyncRetry();
        var lastCleanup = DateTime.MinValue;
        while (!cancellationToken.IsCancellationRequested)
        {
            var started = Environment.TickCount64;
            ServerPollOutcome outcome;
            try
            {
                outcome = await session.PollOnceAsync(cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Each failure is caught here: an exception must never end the sync of the PC.
                _logger.Error(ex, "Error in the server sync");
                _reporter.Report("internal", $"{ex.GetType().Name}: {ex.Message}");
                outcome = ServerPollOutcome.Failed;
            }

            if (DateTime.UtcNow - lastCleanup > CleanupInterval)
            {
                lastCleanup = DateTime.UtcNow;
                Cleanup();
            }

            try
            {
                // 5 s to 5 min after a connection failure; at most 30 s while the server sends a refused revision, so
                // a Server Command still arrives before its expiry.
                if (retry.DelayAfter(outcome) is { } delay)
                {
                    await Task.Delay(delay, cancellationToken);
                }
                else
                {
                    // A server that answers at once again and again does not make a busy loop.
                    var elapsed = TimeSpan.FromMilliseconds(Environment.TickCount64 - started);
                    if (elapsed < MinPollSpacing)
                        await Task.Delay(MinPollSpacing - elapsed, cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
        try { await usage; } catch (OperationCanceledException) { }
        try { await outbox; } catch (OperationCanceledException) { }
    }

    /// <summary>
    /// The outbox of server-telegram (design D6, D7, D8): the Parent Alerts, the Grace Requests and the acks of the
    /// Request Decisions, every 5 seconds and at once after a new request. A failure waits for the next round.
    /// </summary>
    private async Task RunOutboxLoopAsync(ServerSyncSession session, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await _telegram.SendPendingAsync(session.Client, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.Information("The outbox of the server sync waits for the next round: {Error}", ex.Message);
            }
            // A device that the server removed (410) gets no answer: wait as long as the poll does.
            bool removed;
            try { removed = ServerLinkRepository.Get()?.RemovedByServer == true; }
            catch (Exception) { removed = false; }
            try { await _telegram.WaitAsync(removed ? TimeSpan.FromMinutes(5) : OutboxInterval, cancellationToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>
    /// The slot of the usage upload (task 9.1): every 5 minutes while the connection runs. The first upload waits for the
    /// first server answer, because the shape of the upload depends on the features of the server (category-allow-deny D14).
    /// </summary>
    private async Task RunUsageLoopAsync(ServerSyncSession session, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            if (!ServerContact.FeaturesKnown)
            {
                try { await Task.Delay(FeatureWaitInterval, cancellationToken); }
                catch (OperationCanceledException) { return; }
                continue;
            }
            try
            {
                await _usageUploader.UploadAsync(session.Client, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                _logger.Warning(ex, "The usage upload failed; it tries again later");
            }
            try { await Task.Delay(UsageUploadInterval, cancellationToken); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>
    /// Deletes the ids of the Server Commands after 7 days and the Bonus Grants after the retention of the usage rows.
    /// Both use the server time, not the system clock: a clock that the child moves forward must not delete the id of a
    /// grant, which would apply it again.
    /// </summary>
    private void Cleanup()
    {
        if (_clock.ServerNow is not { } serverNow)
            return;
        try
        {
            ServerCommandRepository.DeleteExpired(serverNow);
            ServerDecisionRepository.DeleteOlderThan(serverNow);
            PolicyRevisionStore.DeleteGrantsOlderThan(DateOnly.FromDateTime(serverNow.UtcDateTime).AddDays(-DatabaseManager.RetentionDays));
        }
        catch (Exception ex)
        {
            _logger.Warning(ex, "The cleanup of the Server Commands and the Bonus Grants failed");
        }
    }

    private sealed record Connection(ServerSyncSession Session, DeviceKeyHandle Key, CancellationTokenSource Cancellation, Task Loop);
}
