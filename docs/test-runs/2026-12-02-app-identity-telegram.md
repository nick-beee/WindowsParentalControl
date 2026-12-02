# app-identity: check 6.5, Telegram `/status` (2026-12-02)

This run checks the task 6.5 of the change `app-identity` on VM 102. The parent sends `/status` to the Telegram test bot while `Kid` plays the Steam copy of the test game. The expected line is "Aktives Programm: Test Game (`Game_x64.exe`)".

Result:

- The first run used `main` at 96070a9. The service answered `/status` with the App Name "Test Game", but the reply showed `Game\_x64.exe` with a visible backslash. This is a defect. See "Defect".
- The second run used the fix on the branch `fix/telegram-code-escape` at 021fe16. The reply showed `Game_x64.exe` without a backslash. 6.5 passes with the fix.

The run found no violation of the hard rule. The service closed no program of `Kid`. It closed only one Blocked Start of Edge at the sign-in of `Kid` (11:18:09). The test operator (`nick`) ended only the first-run dialog of Open-Shell (`StartMenu.exe`) with `taskkill`, as in the earlier runs. The redeploy at 11:26 did not end the test game. The rollback stopped the test game with the VM.

All times are local time (CET, UTC+1).

## Setup

| Item | Value |
|---|---|
| VMs | VM 103 was stopped. VM 102 rolled back to `test-base-net10` and started at 11:14:57. At the end, VM 102 stopped and rolled back to `test-base-net10` at 11:47:48. VM 102 and VM 103 are stopped. |
| First build | `main` at 96070a9, copied with the `tar` step of `scripts/vm-test.sh` (without the test run) at 11:15:18. `scripts/vm/guest/deploy.ps1` installed the build (VmTest, framework-dependent). The service ran at 11:16:12. |
| Second build | `fix/telegram-code-escape` at 021fe16, copied with the same `tar` step at 11:25:41. `deploy.ps1` ran again over the installed build at 11:26, while the service ran. The data folder stayed, so the Telegram settings, the Restricted User and the Break Rule stayed. The service started again at 11:26:17. `Kid` stayed signed in. |
| Restricted User | `Kid` (`VmTool restrict Kid 300`). `VmTool totp setup` set up the admin sign-in for `admin-call.ps1`. |
| Breaks | At 11:17:07 `admin-call.ps1 PUT /api/admin/breaks/1` turned off the default Break Rule 45/10 of `Kid`. This is the route of the web admin. Each Category Break was off already. |
| Telegram | Local Mode. `VmTool setting` wrote `telegram_bot_token` and `telegram_chat_id` (the parent chat) into `app_settings` at 11:17:16. The Save button of the Admin app writes the same two keys. The token went to the VM in a temporary file, and the run deleted that file after the write. The poll loop reads the two keys again on each loop, so the service needed no restart. The rollback removed the token from the VM. |
| Bot check | Before the configuration, `getMe` from the Mac gave the test bot `nick_parental_bot`, and `getWebhookInfo` gave no webhook and 2 updates in the queue (the `/start` of the parent). After the configuration the count was 0, so the service received them. The run did not call `getUpdates`, because a second poller takes the updates of the service. |
| Test game | `TestGame` published as one framework-dependent file (`-p:PublishSingleFile=true -r win-x64`) and copied to `C:\Program Files (x86)\Steam\steamapps\common\Test Game\Game_x64.exe`. It started as `Kid` through a scheduled task with `/ru Kid /it` and the argument `sound=off` at 11:19:42 (pid 9252). `front.ps1` brought it to the front at about 11:19:50 and again at 11:26:45. The same process ran until the rollback. |
| Console | `Kid` signed in on the Proxmox console at 11:18:07 with a temporary password (`net user`, kept only in the scratchpad). The rollback restores the password. |

## Results

| Task | Time | Result |
|---|---|---|
| 6.5 First run (96070a9) | 11:21–11:25 | FAIL. The App Name is correct, but the reply shows `Game\_x64.exe`. |
| 6.5 Second run (021fe16) | 11:27–11:47 | PASS. |

### First run (main at 96070a9)

1. The log: `11:19:52.519 App Name lookup of C:\Program Files (x86)\Steam\steamapps\common\Test Game\Game_x64.exe: Test Game in 0.0 ms`.
2. At 11:21:15 the dashboard API (`GET /api/admin/dashboard`) gave the session `currentApp` `Game_x64.exe - Game_x64.exe (pid 9252)` and `isAppLive` true. The App Usage row: `processName` `Game_x64.exe`, `appName` "Test Game", the path of the Steam copy.
3. After 11:21:25 the parent sent `/status` in the parent chat. The reply, copied from Telegram:

   ```text
   📊 Bildschirmzeit heute:

   👤 Kid (🟢 Am Desktop aktiv)
      ⏳ Übrig: 297 Min. von 300 Min. (genutzt: 3 Min.)
      🌙 Computerzeit: 00:00 – 23:59 Uhr
      🎮 Aktives Programm: Test Game (Game\_x64.exe)
   ```

4. The App Name "Test Game" is correct. The exe name shows a backslash: `Game\_x64.exe`. FAIL.

### Second run (fix at 021fe16)

1. After the redeploy the log has `11:26:17.279 Telegram bot worker started` and `11:26:19.280 App Name lookup of C:\Program Files (x86)\Steam\steamapps\common\Test Game\Game_x64.exe: Test Game in 1.4 ms`.
2. At 11:27:34 the dashboard API gave `isAppLive` true, `isLocked` false, and the App Usage row `Game_x64.exe` / "Test Game" / 6 minutes.
3. After 11:27:36 the parent sent `/status` again. The reply, copied from Telegram:

   ```text
   📊 Bildschirmzeit heute:

   👤 Kid (🟢 Am Desktop aktiv)
      ⏳ Übrig: 273 Min. von 300 Min. (genutzt: 27 Min.)
      🌙 Computerzeit: 00:00 – 23:59 Uhr
      🎮 Aktives Programm: Test Game (Game_x64.exe)
   ```

4. The line is equal to the expected line. PASS.
5. At 11:47:35 the service log had no Telegram error and no send error. The only ERR line is the Control Time Zone error at the first start (see "Findings").

## Defect

**The `/status` reply shows a backslash in the exe name (fixed in 021fe16).** The service sends the text with `parse_mode` `Markdown` (legacy Markdown). In 96070a9, `ParentTelegramTexts.ActiveProgram` puts the exe name through `Escape` and then into a code span. `Escape` changes `_` to `\_`. Legacy Markdown does not remove a `\` escape inside a code span, so Telegram shows `Game\_x64.exe`. The unit test of task 2.7 expected the escaped form `` `Game\_x64.exe` `` in the sent text. It does not check the text that Telegram shows.

The fix (021fe16) adds `TelegramMarkup.CodeText`. For Markdown it puts the raw value in the code span and changes only a backtick to an apostrophe. Other texts with a code span of a value from outside (for example the user name of a schedule request) use `CodeText` too. The second run shows the fix on the VM for `/status` only.

## Findings

- **The service logs no Telegram command and no reply.** The log has "Telegram bot worker started" at the start gate, before the token exists. The service writes no line for a received command or a sent reply, and no line for a refused `getUpdates` (for example a bad token). It logs only an exception of a send. So the proof of 6.5 is the reply in the parent chat, not the log.
- **Start error.** At the first start of the service on a clean snapshot, the log has `ERR Could not write the Control Time Zone W. Europe Standard Time` (11:16:06). The runs of 2026-12-01 and 2026-12-02 saw it too. It is not part of this change.

## Not run

- The help text after `/start` and the sign-in notice of `Kid` were not confirmed in the parent chat. The two `/status` replies show that the service polls and sends.
- The other texts that use `CodeText` were not checked in Telegram.
- The child's PC.
