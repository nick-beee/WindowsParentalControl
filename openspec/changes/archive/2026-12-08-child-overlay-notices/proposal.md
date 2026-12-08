# Proposal

## Why

On the child's PC (Windows 11), each message to the child appears as a message box: the 5- and 1-minute warnings of a Break, the 15-, 5- and 1-minute warnings of the Allowance Time, the warning before the Schedule Window end, the answers to a request, and the parent messages. The message box takes the keyboard focus from a fullscreen game. The game does not pause and runs on behind the box, so the child loses the race or the game character dies. A fullscreen game can also minimize. The parent asks for an overlay that does not take the focus.

The code shows two sources of these boxes:

1. Almost all of the messages come from the **service**, not from the Session Agent. `NotificationManager.SendMessage` calls `WTSSendMessageW`, and Windows shows a system message box in the session. This box takes the focus.
2. The Interactive Session Prompt of the parent (a question with "Ja" and "Nein") is the `PromptDialogWindow` of the Session Agent. It calls `Activate()` and `Focus()` when it shows.

A change of only the prompt dialog does not help the child, because the warnings come from the service. This change moves the service messages to the Session Agent.

The change also fixes issue #152 for the messages without a wait: a `WTSSendMessageW` box that shows at a lock comes back after the unlock, but the Session Agent closes its overlay at a lock.

## What Changes

- **Child Notices.** The service sends each session message without a wait (`wait: false`) as a Child Notice to the Session Agent of the session, through the Agent Channel. The status answer carries the open Child Notices. The status poll of the agent confirms the notices that it took. All call sites stay the same: the routing is in `NotificationManager`, so a new message type of another change takes the same route.
- **Fallback to the message box.** If the session has no Session Agent that polled in the last 12 seconds, or if the agent does not confirm a notice within 20 seconds, the service sends the message with `WTSSendMessageW` as before. The child gets each warning. A message with a title over 100 or a text over 300 characters also stays a message box, so that the status answer fits in one frame and no text is lost.
- **Notice Overlay.** The Session Agent shows a Child Notice in a small overlay at the top center of the monitor of the foreground window. The overlay is topmost, never takes the activation or the keyboard focus, lets each mouse click through to the window below it, has no button, and is not in the taskbar or in Alt+Tab.
- **Display time by kind.** An information notice shows for 10 seconds, a warning for 15 seconds. A final warning (1 minute or less before a Break, the end of the Allowance Time or the Schedule Window end, and a remote lock countdown of 15 seconds or more) stays until its event, at most 90 seconds. A warning and a final warning play a short system sound.
- **One notice at a time.** The overlay shows one notice. Further notices wait in a queue of at most 3. A waiting notice shortens the shown notice to 5 seconds. An exact copy of a waiting notice replaces it. A notice that waited more than 60 seconds does not show.
- **Lock.** At a lock of the session, the agent hides the overlay and drops the warnings. It keeps the information notices (for example a request answer that comes during the lock) and shows them after the unlock.
- **Exclusive fullscreen.** A true exclusive-fullscreen game can hide a topmost window. The agent detects this state with `SHQueryUserNotificationState` (`QUNS_RUNNING_D3D_FULL_SCREEN`). In this state it still uses the overlay and plays the sound for each notice, also for an information notice. It does not fall back to the message box, because the message box minimizes the game.
- **The prompt dialog does not take the focus.** The `PromptDialogWindow` shows without activation. A click of the child on it activates it, so that the child can type a reason.
- **Unchanged: the messages with a wait, and a short countdown.** A remote lock countdown under 15 seconds stays a message box, because the poll can take 5 seconds. The messages directly before a lock or at a sign-in (`wait: true`: limit reached, Schedule Window end reached, a Break start, the sign-in refusals, the Resume Lock message with its retry of issue #115) stay `WTSSendMessageW` boxes. The lock follows within seconds, and the retry logic depends on the result of `WTSSendMessageW`.
- Decided by the orchestrator under the user's delegation, 2026-12-08: the service routes the messages to the agent with a fallback (rejected: the agent makes its own warnings; a toast notification of Windows), the overlay is click-through and without a button (rejected: an overlay with a "Mehr Zeit wünschen" button), the overlay is also used without a game in front (for consistency), and the messages with a wait stay as they are. See design.md.

## Capabilities

### New Capabilities

- `child-notices`: the route of the session messages to the Session Agent, the fallback to the message box, the Notice Overlay, its display times, its queue, its behaviour at a lock and in exclusive fullscreen, and the prompt dialog without activation.

### Modified Capabilities

- `session-agent-channel`: the status answer carries the Child Notices of the session, and the status poll confirms the notices that the agent took. The requirement "The status shows only the data of the agent user" gets the Child Notices of the session of the channel.

## Out of scope

- The messages with a wait (see above), the logon banner while no agent runs yet, and the Telegram texts for the parent.
- A new text for the child. The service sends the title and the text, as before; the agent adds no text key.
- A button on the overlay (for example "Mehr Zeit wünschen"). The widget keeps its request button.
- An overlay inside a game: no DLL injection, no hook into a game, no overlay of the Steam or Discord kind.
- A change of a limit, a lock, a suspension or a Break. The change does not lock a session, suspend a process or close a program.
- A release. The child's PC gets the change with the next release.

## Impact

- `src/ParentalControl.Domain/Notices/` (new, pure, xUnit tests): `ChildNotice`, `NoticeTiming`, `ChildNoticeOutbox` (service side: queue, confirmation, fallback, cap), `ChildNoticeRouter` (the route under one lock), `NoticeDisplayQueue` (agent side: one notice at a time, display times, replacement, expiry, clear).
- `src/ParentalControl.Domain/Sessions/AgentChannelCodec.cs` and `AgentStatus.cs`: the optional field `noticeAck` of the status poll, and the field `notices` of the status answer with its caps.
- `src/ParentalControl.Core/Platform/NotificationManager.cs` and a new `ChildNotices` class in Core: the routing, the fallback timer, the agent presence.
- `src/ParentalControl.Service/AgentRequests.cs` and `AgentChannelHost.cs`: the notices in both paths of the status answer, the confirmation, the agent presence.
- `src/ParentalControl.Agent/NoticeOverlayWindow.xaml(.cs)` (new), `AgentController.cs`, `PromptDialogWindow.xaml(.cs)`.
- `GLOSSARY.md`: the terms Child Notice and Notice Overlay.
- No change of the database, the web admin, the Admin app, the Policy Server or the installer.
