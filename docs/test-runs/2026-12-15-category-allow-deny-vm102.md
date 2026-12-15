# category-allow-deny on VM 102 (2026-12-15)

This run checks the tasks 7.1–7.4 and 7.7–7.9 of the change `category-allow-deny` on Windows 10 (VM 102), with the branch `feat/category-allow-deny`. The tasks 7.5 and 7.6 are in `2026-12-15-category-allow-deny-vm103.md`.

Result: PASS.

| Check | Result |
|---|---|
| 7.1 Update from v1.7.4 | PASS. All 38 App Rules stayed, with the same limits and the same block. Chrome and the test game closed at their start, and Firefox ran and counted in Unknown. |
| 7.2 Games "Gesperrt" and "Erlaubt" | PASS. The running game was suspended after 10 seconds and stayed open. New starts closed with the message. The game resumed in the same second as "Erlaubt". |
| 7.3 Browser "Erlaubt" with a limit of 2 minutes | PASS. The 1-minute warning came, then Firefox was suspended and not closed. Browser grew to 2 minutes, and Unknown stayed at 6. |
| 7.4 The exceptions `allow` and `block` | PASS. |
| 7.7 Rollback to v1.7.4 and update again | PASS. Chrome and the test games closed in v1.7.4. The modes and the exceptions were the same after the second update. |
| 7.8 Server Mode, first with v1.7.4 | PASS. The old PC applied each revision. The server answered 409 with the PC name until the update. |
| 7.9 Server Mode, downgrade while Browser is Allowed | PASS. The PC refused the revision with the guard key and kept its last policy. The device list showed the warning. |
| `scripts/vm-test.sh` after the review fixes | PASS. `ALL ASSERTIONS PASSED`, and 2739 Domain tests passed. |

All times are local time (CET, UTC+1).

## Setup

| Item | Value |
|---|---|
| VM | VM 102, Windows 10 22H2. VM 103 was stopped. Rolled back to `test-base-net10` before the run. |
| Old version | v1.7.4, installed with the release installer (`/VERYSILENT`). |
| This build | c79c43c with the wider select fields of the same PR, installed with `scripts/vm/guest/deploy.ps1 -SelfContained`. The switch is new: a build without the .NET runtime does not start beside the runtime files of the release. The version text is v1.7.4, because the change does not change the version. |
| Restricted User | `Kid`, daily allowance 900 minutes, Break Rule off. `Kid` signed in on the Proxmox console with a temporary password that was kept only in the scratchpad. |
| Programs | Chrome and Firefox from the vendors. `TestGame.exe`, `BlockGame.exe`, `OtherGame.exe` and `Painter.exe` are copies of `scripts/vm/tools/TestGame` in `C:\Games\`. |
| Policy Server | The image of this branch in Docker on the Mac, with its own volume. The VM reached it through an SSH tunnel. The live server was not used. The Pairing used `VmTool pair` (new), which calls the steps of the Admin app and sends the name "Test-PC". |
| After the run | VM 102 stopped and rolled back to `test-base-net10`. The container and its volume are deleted. |

## 7.1 Update from v1.7.4

In v1.7.4, `BlockGame.exe` was in Games with an App Limit of 45/60 and a block, the folder `C:\Games\` was in Games, and `firefox.exe` had no block. Firefox and TestGame ran during the update and stayed open.

A comparison of the rules before and after the update showed two differences only. 14 default browsers moved from Unknown to Browser with `inherit`, and all stayed blocked. `BlockGame.exe` has the exception `block`. Browser is Blocked and has no limit.

```
14:06:27.970 Closed Blocked Start …\chrome.exe (pid 2476) of Kid
14:06:33.939 Closed Blocked Start C:\Games\BlockGame\BlockGame.exe (pid 9572) of Kid
usage after Firefox was in front: Games=3, Unknown=2
```

![The default browsers after the update](img/2026-12-15-category-allow-deny-vm102-2-browser-rules.png)

## 7.2 A mode change with a running game

```
14:14:46.370 Web Admin set the mode of "Games" to "Blocked"
14:14:56.873 Suspended C:\Games\TestGame\TestGame.exe (pid 9276, "Games", "Blocked") of Kid
14:15:56.826 Closed Blocked Start C:\Games\TestGame\TestGame.exe (pid 9380) of Kid
14:16:31.795 Closed Blocked Start C:\Games\OtherGame\OtherGame.exe (pid 7016) of Kid
14:17:22.996 Web Admin set the mode of "Games" to "Allowed"
14:17:23.016 Resumed C:\Games\TestGame\TestGame.exe (pid 9276, "Games"): block removed ("Ok")
```

The window of TestGame was minimized. The message comes one time for each program and day. TestGame used it at the suspension, so the image shows OtherGame.

![Games is Blocked](img/2026-12-15-category-allow-deny-vm102-1-categories.png)

![The message at a blocked start](img/2026-12-15-category-allow-deny-vm102-4-blocked-message.png)

## 7.3 Browser with a limit

The web admin saved three changes in one step: `firefox.exe` in Browser, Browser "Erlaubt", and 2 minutes on a weekday. The rule saves before the mode, so Firefox was in a Blocked category for less than one second. The wait of 10 seconds before a suspension covered this, and Firefox was not suspended.

![The unsaved change](img/2026-12-15-category-allow-deny-vm102-6-browser-limit.png)

The warning came at 14:19:39. All 11 Firefox processes were suspended at 14:20:45, and none ended.

![The warning and the pause](img/2026-12-15-category-allow-deny-vm102-5-limit-messages.png)

## 7.4 The exceptions

- Games was Blocked, and `Painter.exe` had `allow`: Painter ran, and it was not suspended.
- Games was Allowed, and `OtherGame.exe` had `block`: OtherGame closed at its start at 14:17:57, and a second TestGame ran.

![The exceptions and the blocked starts](img/2026-12-15-category-allow-deny-vm102-3-exceptions.png)

## 7.7 Rollback

Before the rollback, Games and Browser were Blocked. `BlockGame.exe` and `OtherGame.exe` had `block`, `Painter.exe` had `allow`, and `TestGame.exe` had `inherit`.

In v1.7.4 (installed over this build at 14:22) Chrome, TestGame and OtherGame closed at their start, and Painter ran. The running Firefox was suspended, because it was in the Blocked Browser category.

After the second update, the lists of the rules and the categories from the web admin were equal to the lists before the rollback. Chrome and TestGame closed again.

## 7.8 Server Mode with an old PC

The PC got its database of v1.7.4 back (a copy from before 7.1) and v1.7.4. It was paired at 14:26:30 and reported `breaks_off_today` and `category_breaks`.

| Change on the server | Answer |
|---|---|
| Video 90/150 minutes | 200. The PC applied revision 2. |
| Games "Gesperrt" | 200. The PC applied revision 3. TestGame, which only has a folder rule, closed at its start. |
| Browser "Erlaubt" | 409 with the name "Test-PC" |
| Browser limit of 30 minutes | 200 |
| `allow` on `chrome.exe` | 409 |
| `block` on the Package Rule of Paint | 409 |
| `firefox.exe` to the Blocked Browser and back | 200. The PC applied revisions 5 and 6. |

Chrome closed at its start, and Firefox ran. Chrome processes that Windows does not let the service close are suspended instead, as before this change.

![The answer of the server](img/2026-12-15-category-allow-deny-vm102-7-server-409.png)

After the update the PC reported `category_modes` and applied revision 7. "Browser erlauben" then gave 200, the PC applied revision 8, and Chrome ran. The server got the usage of Browser (6 minutes at 14:38:56).

## 7.9 Downgrade while Browser is Allowed

v1.7.4 started at 14:40:25 and refused revision 9:

```
14:40:26.407 [WRN] Server sync failure UnknownFeature: The revision needs a newer version of Parental Control on this PC
(unknown policy feature: category_modes). The PC keeps the applied policy.
```

![The warning in the device list](img/2026-12-15-category-allow-deny-vm102-8-device-warning.png)

As long as the policy has a setting that the old PC does not know, the server also answers 409 to a rule change that the PC knows. A `block` on `firefox.exe` got 409. The PC refuses each revision in this state, so the answer is correct.

Browser "Gesperrt" made the policy exact again. The PC applied revision 10 at 14:43:31, and the running Chrome was set for suspension.

## Finding

The select fields of the web admin were 92 pixels wide and cut "Wie Kategorie", "Immer sperren" and "Gesperrt". The same PR makes each select field as wide as its longest option. The images show the corrected page.
