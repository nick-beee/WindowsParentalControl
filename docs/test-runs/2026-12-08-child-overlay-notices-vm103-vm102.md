# child-overlay-notices on VM 103 and VM 102 (2026-12-08)

This run checks the tasks 4.2 to 4.4 of the change `child-overlay-notices` (PR #163). The branch had `main` merged into it two times: first with `bedtime-extension` (#164), then with `telegram-menu` (#167, #168).

Result: PASS, after one fix.

- 4.2 passes. `scripts/vm-test.sh` printed `ALL ASSERTIONS PASSED` on VM 103 (030d113, Domain tests 2544 of 2544) and on VM 102 (b0d6597, Domain tests 2581 of 2581).
- 4.3 passes on VM 103 (Windows 11), after the fix 6089449. The first try of step 7 failed: no message came after the unlock (see "Finding: no message during the lock of the service").
- 4.4 passes on VM 102 (Windows 10) with the final code (b0d6597): steps 2, 3, 5, 6 and 7.
- The service closed no program of `Kid`. The only "Closed" lines are Blocked Starts of Edge at the sign-in on VM 102.

All times are local time (CET, UTC+1).

## Setup

| Item | Value |
|---|---|
| VM 103 | Windows 11 Pro 26300, rolled back to `w11-base` and started at about 22:35. VM 102 was stopped. Console 1280×800. |
| VM 102 | Windows 10 22H2, rolled back to `test-base-net10` and started at about 23:19. VM 103 was stopped. Console 1024×768. |
| Build | VM 103: 030d113 (merge of `bedtime-extension`), then 6089449 (the fix) from 22:54. VM 102: b0d6597 (merge of `telegram-menu`). Copied with `scripts/vm-test.sh` and installed with `scripts/vm/guest/deploy.ps1` (VmTest). |
| Restricted User | `Kid` (`VmTool restrict Kid 300`, later 600). `Kid` signed in on the Proxmox console with a temporary password that was kept only in the scratchpad. The rollback restored the password. |
| Test programs | `C:\Games\TestGame\TestGame.exe fullscreen=on sound=off` (the game), and on VM 103 `C:\Games\Other\Other.exe sound=off` (a normal window). Both started as `Kid` through a scheduled task. |
| Foreground probe | `fg-watch.ps1` as `Kid`: it logs each change of the process of the foreground window (`C:\Users\Public\fg-watch.txt`). |
| Sound probe | VM 103 only (VM 102 has no sound card): a script as `Kid` ran `AudioState` every 150 ms and logged each active audio session. |
| Shorter waits | The used Allowance Time, `continuous_use_minutes` of `break_state` and `play_minutes` of `category_break_state` were set with `VmTool sql`. |
| After the run | VM 103 stopped and rolled back to `w11-base` at about 23:19. VM 102 stopped and rolled back to `test-base-net10` at about 23:37. Both are stopped. |

## 4.3 on VM 103 (Windows 11)

| Step | Time | Result |
|---|---|---|
| 1. Install, game in front | 22:39:20 | PASS. `fg=TestGame`. The widget is the pill. |
| 2. 15 Bonus Minutes | 22:39:36 | PASS. Agent: "Child Notice 1 (info) shown in the overlay" at 22:39:41.0. The overlay showed at the top center over the game for about 10 s. The foreground stayed `TestGame`. No message box, and the service log has no fallback line. |
| 3. Warnings of the Allowance Time | 22:43–22:48 | PASS. The 15-, 5- and 1-minute warnings were overlays (notices 3 and 4 `warning`, notice 5 `final`). The system sound session became active at 22:47:21.4, 0.15 s after the final warning showed. The final warning stayed from 22:47:21 to the "limit reached" message box at 22:48:19 (expected, `wait: true`). The lock came at 22:48:24. The foreground was `TestGame` until the lock. |
| 4. Click on the overlay | 22:41:11 | PASS. `Other` was in front. A click on the overlay over the game made `TestGame` the foreground window at 22:41:11.108. The overlay stayed and did not become active. |
| 5. Parent prompt during the game | 22:41:30 | PASS. The dialog showed over the game, and the foreground stayed `TestGame`. A click on "Nein" made the agent the foreground window (22:41:47.9), and the reason box took the text "mathe fehlt". |
| 6. Agent stop, then a grant | 22:58:42 | PASS. The service started a new agent at 22:58:38.7, before the grant. The new agent showed the bonus once ("Child Notice 3 (info)" at 22:58:44.2). No message box in the next 27 s. |
| 7. Grant during the lock, unlock | first 22:48:51 | FAIL with 030d113: after the unlock at 22:49:43 no message showed, and the agent took no notice. |
| 7. (again) | 22:57:21 | PASS with 6089449. The grant came during the lock of step 9. After the unlock at 22:58:07.2, the agent showed "Child Notice 2 (info)" at 22:58:09.9. The final warning of the countdown did not show again. No message box. |
| 8. Category Break with a fallback lock (#152) | 23:12–23:17 | PASS. Games 10/5 and `PARENTAL_CONTROL_TEST_SUSPEND_FAIL=TestGame.exe`. The start message was an overlay ("Child Notice 3 (warning)" at 23:12:33.5). The fallback lock came at 23:12:43.7. The service wrote "No Category Break message … session 1 is locked" each minute. The break ended at 23:17:33. After the unlock at 23:17:52 no message showed (screenshots for 20 s, no new notice in the agent log). |
| 9. Countdown 10 s, then 30 s | 22:50:46, 22:56:22 | PASS. 10 s: a message box, then the lock at 22:50:56. 30 s: "Child Notice 1 (final)" at 22:56:24.9; the overlay stayed until the lock at 22:56:52.8, and the foreground stayed `TestGame`. |
| 10. Bedtime Extension during a lock | 23:01:04 | PASS. The end moved from 23:20 to 23:50 during the lock of a 30 s countdown. Service: "Today's end of Kid moved to 23:50; message sent" at 23:01:38. After the unlock at 23:02:46.2 the overlay showed "Heute darfst du länger: bis 23:50 Uhr." ("Child Notice 5 (info)" at 23:02:49.3). No message box. |
| 10. "Pausen heute aus" during a Break | 23:07:03 | PASS. Break Rule 10/5; the Break started at 23:06:38 and locked the session. "Pausen heute aus" at 23:07:03 ended the Break ("waits for the unlock"). After the unlock at 23:07:28 the service sent the message at 23:07:44.0 ("sent after the unlock"), and the agent showed it once at 23:07:44.4 ("Child Notice 8 (info)"). The 1-minute break warning did not show again. |
| 11. Hard rule | whole run | PASS. The service log has no close and no end of a program of `Kid`. `TestGame.exe` (pid 9908) and `Other.exe` (pid 1632) ran until the end. The service minimized the game windows before the suspension of step 8 (existing behaviour). |

![Bonus Minutes as an overlay over the game](img/2026-12-08-child-overlay-notices-vm103-bonus-overlay.png)

![Click on the overlay: the click goes to the game below it](img/2026-12-08-child-overlay-notices-vm103-click-through.png)

![The parent prompt over the game, without the focus](img/2026-12-08-child-overlay-notices-vm103-prompt.png)

![The final warning of the Allowance Time](img/2026-12-08-child-overlay-notices-vm103-final-warning.png)

![Countdown of 10 s: a message box](img/2026-12-08-child-overlay-notices-vm103-countdown-10s-box.png)

![Countdown of 30 s: an overlay until the lock](img/2026-12-08-child-overlay-notices-vm103-countdown-30s-overlay.png)

![Bonus Minutes from the lock, after the unlock](img/2026-12-08-child-overlay-notices-vm103-bonus-after-unlock.png)

![Bedtime Extension from the lock, after the unlock](img/2026-12-08-child-overlay-notices-vm103-bedtime-after-unlock.png)

![Breaks Off Today after the unlock](img/2026-12-08-child-overlay-notices-vm103-breaks-off-after-unlock.png)

![After the end of the Category Break: no message](img/2026-12-08-child-overlay-notices-vm103-category-break-after-unlock.png)

## 4.4 on VM 102 (Windows 10)

| Step | Time | Result |
|---|---|---|
| 2. 15 Bonus Minutes | 23:26:19 | PASS. "Child Notice 1 (info)" at 23:26:20.0, an overlay over the game for about 10 s. The foreground stayed `TestGame`. No message box. |
| 3. Warnings of the Allowance Time | 23:28–23:33 | PASS. The 15- and 5-minute warnings (notices 2 and 3) and the 1-minute final warning (notice 4) were overlays. The final warning stayed until the "limit reached" message box at 23:33:15. The lock came at 23:33:20. The foreground was `TestGame` until the lock. Not checked: the sound (VM 102 has no sound card). |
| 5. Parent prompt | 23:26:50 | PASS. The dialog showed over the game, and the foreground stayed `TestGame`. A click on "Nein" made the agent the foreground window (23:27:07.1), and the reason box took text. |
| 6. Agent stop, then a grant | 23:35:00 | PASS. The service started a new agent at 23:34:59.2. The new agent showed the bonus once ("Child Notice 7 (info)" at 23:35:04.8). No message box in the next 28 s. |
| 7. Grant during the limit lock, unlock | 23:33:34 | PASS. `query user` showed the session as `Disc` during the lock. After the unlock at 23:34:19.0, the agent showed the bonus at 23:34:20.5 ("Child Notice 5 (info)"). Then the 15-minute warning of the new Allowance Time followed at 23:34:25.6 (the shown notice ended after 5 s because a notice waited). No message box. |

![VM 102: Bonus Minutes as an overlay](img/2026-12-08-child-overlay-notices-vm102-bonus-overlay.png)

![VM 102: the parent prompt over the game](img/2026-12-08-child-overlay-notices-vm102-prompt.png)

![VM 102: the final warning](img/2026-12-08-child-overlay-notices-vm102-final-warning.png)

![VM 102: Bonus Minutes from the lock, after the unlock](img/2026-12-08-child-overlay-notices-vm102-bonus-after-unlock.png)

## Finding: no message during the lock of the service

The first try of step 7 on VM 103 gave no message after the unlock. The cause:

1. The lock of the service (`SessionManager.LockSession`) is `WTSDisconnectSession`. During the lock, `query session` showed the session of `Kid` as disconnected (`Getr.`), and the lock screen was in another session.
2. The grant route of the web admin looked for the session with `SessionManager.GetActiveSessions`, which leaves out a disconnected session. So the service sent nothing, also no message box.

6089449 adds `SessionManager.GetSessionsForInfo` (the sessions of the user, also the disconnected ones) and uses it for each information message to the child: the grant and the request answers of the web admin, the bonus and schedule answers of the Telegram bot of the PC, the information messages of Server Mode, and `TodayNotices.ShowInSessions` (Bedtime Extension, Breaks Off Today). A warning and a decline keep `GetActiveSessions` (design D10, task 2.4). The Session Agent of the disconnected session still polls, so it takes the notice during the lock and shows it after the unlock.

The same cause most likely explains finding 6.3 of `bedtime-extension` ("Windows does not show a session message in a locked session"): the Break lock also disconnects the session. That cause is not confirmed. The hold of the Breaks Off Today message stays (design D10).

## Other observations

- On VM 103, at 22:50:24, the service sent a 15-minute warning of the Allowance Time right after `VmTool restrict Kid 600` raised the Allowance Time of a session that the limit had locked. The rest was then more than 5 hours. This is older than this change, and the test setup caused it.
- The icon of the overlay (ℹ️, ⚠️, ⏰) shows as a dark glyph on the dark card and is hard to see.
- On Windows 11, the scheduled tasks of the test scripts show a Windows Terminal window for a moment (`fg=WindowsTerminal` in the probe), as in the run of `widget-fullscreen-layout`.

## Not checked

- A true exclusive-fullscreen game (design D7). The test VMs have none.
- The fallback message box after 20 s without a confirmation: in step 6 the service started the new agent before the grant on both VMs. The xUnit tests of `ChildNoticeRouter` cover the fallback.
- A message box into a disconnected session without a live agent (design D10).
- The child's PC. It gets the change with the next release.
