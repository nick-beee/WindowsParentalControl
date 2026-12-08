# Design

## Context

See proposal.md for the motivation and the specs for the required behaviour.

The current code has these properties:

- `NotificationManager` (Core, static) sends each session message with `WTSSendMessageW`. About 20 call sites in the service and in `TelegramBotService` use `SendMessage(sessionId, title, message, isWarning, timeoutSeconds, wait)`. With `wait: false`, Windows shows the box and the call returns at once. The box takes the activation and so the keyboard focus.
- The calls with `wait: true` come directly before a lock or at a sign-in: limit reached and Schedule Window end reached (`UsageMonitorWorker`), the Break lock and the Break re-lock (`BreakEnforcer`), the sign-in refusals and the session-end message (`SessionTracker`), and the Resume Lock message (`CategoryEnforcer`, with `LockMessageRetry` of issue #115, which reads the result and the time of `WTSSendMessageW`).
- The Session Agent polls the service every 5 seconds on the Agent Channel (`type: "status"`). The service only answers; it never sends a frame without a request. The codec of the service fails, and the service closes the channel, for an unknown frame type.
- `AgentRequests.Status` has two return paths: one for a user that is not a Restricted User, and one for a Restricted User.
- `PromptDialogWindow` calls `Activate()` and `Focus()` in `Window_Loaded`.
- The widget is already a window without activation (`WS_EX_NOACTIVATE` and `MA_NOACTIVATE`, session-probe-and-agent-channel D5), so that the Session Probe never counts the agent as the Foreground Window.

Each decision below is decided by the orchestrator under the user's delegation, 2026-12-08.

## Goals / Non-Goals

**Goals:**

- No session message without a wait takes the focus from a game while the Session Agent runs.
- The child still gets each message: the message box is the fallback.
- The pure logic (the outbox of the service, the display queue of the agent, the display times) is in `ParentalControl.Domain` with xUnit tests on the Mac.
- The change stays easy to rebase for another change that adds a session message: a new call of `NotificationManager.SendMessage` takes the new route without a change.

**Non-Goals:**

- A change of the messages with a wait (see D9).
- A push channel from the service to the agent.
- A new text key for the child.

## Decisions

### D1. Route at `NotificationManager`, with a fallback

`NotificationManager.Send` checks `wait`. With `wait: false`, it asks the new class `ChildNotices` (Core) to post a Child Notice. `ChildNotices.TryPost` returns false if the session has no live agent; then `NotificationManager` calls `WTSSendMessageW` at once, as before. `SendMessage` gets one new optional parameter `bool final = false` (D4); no other signature changes.

A live agent is an agent that sent a status poll in the last 12 seconds (more than two polls of 5 seconds). `AgentChannelHost` tells `ChildNotices` of each status poll of a channel (`Polled(sessionId)`) and of the end of a session (`SessionEnded(sessionId)`).

`ChildNotices` has one `System.Threading.Timer` of 2 seconds. At each tick it takes the overdue notices (D2) out of the outbox and sends each of them with `WTSSendMessageW`, outside its lock.

Rejected:

- **The agent makes its own warnings from the status.** The service has the state of the Breaks, the Allowance Time and the Schedule Window, and the request answers come from Telegram and the web admin. Two places with the same rules would drift apart.
- **A Windows toast notification.** Windows 11 suppresses notifications while a game runs in fullscreen (Do not disturb, the automatic rule "when playing a game"), the child can turn notifications off in the settings, and a toast needs an AppUserModelID with a shortcut. The child would get no warning.
- **A push frame from the service.** The agent reads only answers to its own requests. A push needs a change of the reader loop and of the codec in both directions. The poll of 5 seconds is short enough for a warning (D7).

### D2. The outbox of the service (`ChildNoticeOutbox`, Domain)

One outbox for all sessions, protected by one lock in `ChildNotices`. Each notice has a number that is unique in the service process and increases (a `long`), the session, the kind, the title, the text, the hold time, the creation time (UTC, for the agent) and the creation tick (`Environment.TickCount64`, for the fallback).

- `Post` adds a notice. For an 11th open notice of a session, it removes the oldest open notice and returns it for the fallback.
- `Open(sessionId, max: 3)` gives the oldest open notices of the session for the status answer. A notice stays open until it is confirmed or overdue, so a lost answer gives the notice again in the next answer.
- `Confirm(sessionId, upTo)` removes each open notice of that session with a number up to `upTo`.
- `TakeOverdue(nowTick)` removes and returns each notice that is 20 seconds or older.
- `DropSession(sessionId)` removes the notices of an ended session, without a fallback.
- The agent presence: `Polled(sessionId, nowTick)` and `IsLive(sessionId, nowTick)`.

Why 20 seconds: the agent confirms a notice in its next poll after it took it, so a working agent confirms within about 10 seconds (one poll to take it, one poll to confirm it, each with a timeout of 3 seconds). 20 seconds leaves a margin so that a late confirmation does not give a second display as a message box.

### D3. The wire form

- Status poll: `{ "type": "status", "id": n, "noticeAck": m }`. The codec reads `noticeAck` with `TryGetInt64`. A missing, negative or non-number value gives no confirmation and is not an error, so the channel stays open (an earlier agent sends no field).
- Status answer: the new field `notices` of `AgentStatus`, a list of `{ id, kind, title, text, holdSeconds, createdUtc }`. `kind` is `"info"`, `"warning"` or `"final"`. Both return paths of `AgentRequests.Status` set it.
- Caps (`AgentStatusLimits`, `ChildNoticeOutbox`): at most 3 notices, the title at most 100 characters and the text at most 300 characters. `System.Text.Json` writes each non-ASCII character as `\uXXXX` (6 bytes). The largest status answer without notices has 57 419 bytes (measured in the apply with the test below), so 3 notices may add at most about 8 KB. 3 notices of 100 + 300 characters add about 7.6 KB. The test `Largest_status_answer_fits_in_one_frame` gets 3 notices of the largest size; it proves that the frame stays at or below 64 KB.
- A message with a longer title or text stays a message box (`ChildNoticeOutbox.Fits`), so that no text is lost. The longest default text for the child has about 190 characters; only a long text of the parent (for example the message of a remote lock) can be longer. Rejected: a cut of the text, because the child would miss the end of a parent message.

### D4. The kinds and the display times (`NoticeTiming`, Domain)

| Kind | Source | Display time | Sound |
|---|---|---|---|
| `info` | `isWarning: false` | 10 s | no (yes in exclusive fullscreen) |
| `warning` | `isWarning: true` | 15 s | yes |
| `final` | `final: true` | the hold time, 10 to 90 s | yes |

These call sites pass `final: true`:

- `NotificationManager.SendWarning` and `SendCurfewWarning` with 1 minute or less, hold time 60 seconds.
- `BreakEnforcer.SendWarning` with 1 minute or less, hold time 60 seconds.
- `ParentActions.LockWithCountdown` with a countdown of 15 seconds or more, hold time = the countdown. A shorter countdown stays a message box (`NotificationManager.SendBox`): the poll can take 5 seconds, and the lock would clear the notice before the child sees it (D9).

The hold time of a final warning comes from `timeoutSeconds`. The warnings of a Category Break and of a Category Limit stay `warning` (15 seconds): their sender (`CategoryBreakEnforcer.IMessageSender`, `CategoryEnforcer.SendToUser`) has no field for it, and a change there gives a larger diff for the rebase.

### D5. The display queue of the agent (`NoticeDisplayQueue`, Domain)

A class without WinAPI and without a clock of its own: each call gets the time. `ChildNoticeRouter` (Domain) holds the outbox under one lock, with the message box sender and the clocks as parameters, so that the route and the fallback have xUnit tests on the Mac; `ChildNotices` (Core) only connects it to `WTSSendMessageW` and the timer.

- `Add(notice, nowUtc)`: ignores a number that it already took, and a notice older than 60 seconds. A notice with the same title and the same text as a waiting notice replaces it at its place. Only an exact copy: many messages have the same title ("Parental Control", the title of the Category Limit messages), so a rule on the title alone would drop different messages. With more than 3 waiting notices, it drops the oldest waiting `info` notice, else the oldest waiting notice.
- `Tick(nowUtc)` returns the notice to show, or none. The shown notice ends at the end of its display time. If a notice waits, the shown notice ends after 5 seconds of display. The next waiting notice that is not older than 60 seconds then shows.
- `Pause()` (a lock) hides the shown notice, drops each `warning` and `final` notice, keeps each `info` notice, and shows nothing. A `warning` or `final` notice that comes during the pause is taken but dropped. `Resume(nowUtc)` (the unlock) shows the kept notices again; their age of 60 seconds starts at the unlock.
- `Clear()` drops the shown and the waiting notices.
- `LastTaken` is the highest number that it took. The agent sends it as `noticeAck` in its next poll.

The agent calls `Tick` from a `DispatcherTimer` of 250 ms while the overlay or the queue has a notice, and stops the timer when both are empty.

Why 5 seconds for a shown notice when another waits: two messages in one poll are common (a request answer and a warning). The child reads one line in 5 seconds, and the next message does not wait for 15 seconds.

### D6. The Notice Overlay (`NoticeOverlayWindow`, Agent)

- WPF window: `WindowStyle="None"`, `AllowsTransparency="True"` (gives `WS_EX_LAYERED`), `Topmost="True"`, `ShowActivated="False"`, `ShowInTaskbar="False"`, `Focusable="False"`, `SizeToContent="WidthAndHeight"`, at most 560 DIP wide.
- In `SourceInitialized`: `GetWindowLongPtrW` and `SetWindowLongPtrW` with `GWL_EXSTYLE` add `WS_EX_NOACTIVATE`, `WS_EX_TRANSPARENT` (each mouse click goes through) and `WS_EX_TOOLWINDOW` (not in Alt+Tab). A hook answers `WM_MOUSEACTIVATE` with `MA_NOACTIVATE`, as the widget does.
- Position: `GetForegroundWindow`, `MonitorFromWindow` (`MONITOR_DEFAULTTONEAREST`), `GetMonitorInfoW`. The overlay goes to the top center of `rcMonitor` (not `rcWork`: a fullscreen game covers the taskbar), 32 DIP below the top edge. The DIP factor comes from `PresentationSource.CompositionTarget.TransformToDevice`, as in `PromptDialogWindow`.
- At each show, and every 1 second while it shows: `SetWindowPos` with `HWND_TOPMOST` and `SWP_NOACTIVATE | SWP_NOMOVE | SWP_NOSIZE | SWP_SHOWWINDOW`. A game that makes its own window topmost then does not cover the overlay for long.
- Look: the dark card of the prompt dialog (`#0f172a`, border `#38bdf8`; `#f59e0b` for a warning, `#ef4444` for a final warning), an icon (ℹ️, ⚠️, ⏰), the title in bold, the text below it. The text goes into a `TextBlock`, never as markup.
- Sound: `SystemSounds.Exclamation.Play()` (warning, final) and `SystemSounds.Asterisk.Play()` (info in exclusive fullscreen). A failure of the sound is logged and ignored.

### D7. Exclusive fullscreen

`SHQueryUserNotificationState` (shell32) gives `QUNS_RUNNING_D3D_FULL_SCREEN` (3) while an application runs in exclusive Direct3D fullscreen. The agent reads it at each show.

Research: since Windows 10 1803, "fullscreen optimizations" run most DirectX 9 to 11 games that ask for exclusive fullscreen as a borderless flip-model window, and DirectX 12 has no exclusive mode. DWM composes a topmost window over such a game, so the overlay shows. Only a game with fullscreen optimizations turned off (or an old game) keeps true exclusive mode. There a topmost window does not show, but a window without activation also does not take the focus, so the game stays in fullscreen and is not minimized. The sound then tells the child that a message came. The agent does not use the message box in this state, because the activation of the message box ends the exclusive mode and minimizes the game.

The agent writes one Information log line for each notice in this state: the number and the kind, never the text.

Rejected: an overlay inside the game (Steam or Discord kind). It needs code injection into the game process; anti-cheat programs block it, and it is a security risk.

### D8. The prompt dialog without activation

`PromptDialogWindow.xaml` gets `ShowActivated="False"`. `Window_Loaded` no longer calls `Activate()` and `Focus()`. The dialog stays `Topmost`. The window keeps its normal styles, so a click of the child activates it and the reason box takes keyboard input. `WS_EX_NOACTIVATE` does not fit here, because it blocks the keyboard input of the reason box.

### D9. The messages with a wait stay message boxes

The lock follows within 5 seconds. The Resume Lock retry (issue #115) needs the result and the time of `WTSSendMessageW` to know if the message showed. A notice in the overlay gives no such result, and the poll of 5 seconds can delay it until the lock. A later change can move them, if the parent asks for it.

### D10. The lock pauses the overlay

The agent pauses the display queue and hides the overlay at `SystemEvents.SessionSwitch` with `SessionSwitchReason.SessionLock`, and when a status answer says `isLocked: true`. It resumes the queue when both say that the session is unlocked.

- A warning and a final warning are dropped at the lock, and also when they come during the lock. After the unlock they are wrong (the Break or the end came), so they must not show. This fixes issue #152 for the messages without a wait: the start message of a Category Break no longer shows after the unlock.
- An information notice is kept and shows after the unlock. The parent often answers a request after the lock at the end of the Allowance Time, and the message box of Windows showed such an answer after the unlock too. A later message for a later end (change `bedtime-extension`) also comes during a lock.
- The agent takes and confirms each notice also during a lock, so the outbox of the service does not send a message box for it.
- The lock of the service (`SessionManager.LockSession`) is `WTSDisconnectSession`: during that lock the session is disconnected, and `GetActiveSessions` does not give it (found on VM 103, 2026-12-08: a grant during the lock sent no message at all). So the senders of an information message to the child use `SessionManager.GetSessionsForInfo`, which also gives the disconnected sessions of the user: the Bonus Minutes and the answers of the web admin, of the Telegram bot of the PC and of Server Mode, and `TodayNotices.ShowInSessions` (Bedtime Extension, Breaks Off Today). The Session Agent of a disconnected session still polls, so it takes the notice and shows it after the unlock (its pause follows `isLocked` of the status, so the display comes up to one poll after the reconnect). Without a live agent, the message box goes to a disconnected session; the result of that box is not verified. A warning and a decline (`isWarning: true`) keep `GetActiveSessions`: the agent drops a warning during a lock anyway, and a box into a disconnected session must not come back after the unlock (issue #152).
- The hold of the change `bedtime-extension` stays (merge of 2026-12-08). `BreakEnforcer` keeps the Breaks Off Today message after a Break that it ended, and sends it in the first tick with an unlocked session. The hold sends the message once, so it cannot show twice, and without a live agent it sends no box into a disconnected session. With a live agent, the message shows as an overlay up to about 1 minute after the unlock (the next tick of the service plus one poll), not at the unlock. Design D8 of `bedtime-extension` gives the cause "Windows does not show a session message in a locked session". That cause is not confirmed: the service lock disconnects the session, so the earlier senders most likely found no session to send to.

### D11. Security

- The child controls its Session Agent. Code of the child in the agent can confirm each notice and show none. Then the child misses only its own warnings. No limit, lock, Break or suspension reads the confirmation (spec "No limit depends on data of the Session Agent"). The confirmation only stops the fallback of a notice of the session of the channel.
- The outbox gives a channel only the notices of its own session, and `Confirm` removes only the notices of that session.
- The overlay shows the text as plain text. The text can contain a message that the parent typed; it is not markup.

## Risks / Trade-offs

- [A notice shows up to 5 seconds later than the message box, because of the poll] → Acceptable for a warning of 1 minute or more. The countdown of a remote lock is at least 5 seconds; its hold time starts at the display.
- [An old agent with a new service during an update never confirms] → The fallback sends the message box 20 seconds later. The installer replaces the agent and the service together.
- [The child does not look at the top of the screen] → A warning plays a sound. The widget still shows the remaining time.
- [Another topmost window covers the overlay] → `SetWindowPos` with `HWND_TOPMOST` every second while it shows.
- [The overlay shows on the wrong monitor] → It uses the monitor of the foreground window, which is the monitor of the game.
- [True exclusive fullscreen hides the overlay] → The sound (D7). The VM check covers a borderless fullscreen window; a true exclusive game is not on the test VMs.

## Migration Plan

No data migration and no setting. The agent and the service ship in one installer. A rollback to an earlier release restores the message boxes.
