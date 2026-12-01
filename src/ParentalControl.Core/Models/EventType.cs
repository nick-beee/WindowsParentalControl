namespace ParentalControl.Core.Models;

public enum EventType
{
    LOGIN,
    LOGOUT,
    SLEEP,
    WAKE,
    LIMIT_REACHED,
    FORCED_LOGOUT,
    LOGIN_DENIED,
    CLOCK_TAMPER,
    SESSION_LOCKED,
    SESSION_UNLOCKED,
    SECURITY_ALERT,
    PROMPT_SENT,
    PROMPT_ANSWERED,
    PROMPT_TIMEOUT,
    BREAK_STARTED,
    BREAK_ENDED,
    PROGRAM_BLOCKED,
    TIME_ZONE_CHANGE,
    STORAGE_LOCKDOWN,
    // session-probe-and-agent-channel (design D5, D6, D6a, D12): the Session Probe.
    PROBE_OUTAGE,
    PROBE_BLIND,
    PROBE_RESTART,
    PROBE_GAP,
    PROBE_WOULD_LOCK,
    // central-policy-server (design D9, D18): a failure of the sync with the Policy Server, and a Server Command.
    SERVER_SYNC,
    SERVER_COMMAND,
    // category-breaks (design D12): a Category Break of one App Category starts or ends.
    CATEGORY_BREAK_STARTED,
    CATEGORY_BREAK_ENDED
}
