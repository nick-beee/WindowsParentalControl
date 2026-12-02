# category-breaks on VM 103 (2026-12-02)

This run checks the tasks 8.10 to 8.13 of the change `category-breaks` on Windows 11 (VM 103). The run used `main` at 7fff016 and, for 8.12, the older build e2e1df7. The task list is `openspec/changes/category-breaks/tasks.md`. The record of VM 102 (8.1 to 8.9) is `2026-12-02-category-breaks-vm102.md`.

Result:

- 8.10 and 8.13 pass.
- 8.11 passes without Telegram. The Telegram notice of the server bot and its button need the parent (see "Steps for the parent").
- 8.12 is partial. The server refused the rule, and the old PC refused the revision and kept its policy. The run did not check how the PC shows the error (the line "Last error" in the Admin app, or `server_link.last_error`).
- 8.13 used an image of the server that the run built from the tag `server-v0.1.0`, not the image from GHCR. The GHCR image is for amd64 only, and on the Mac (arm64) it stopped at each Pairing. See "8.13".

The run found no violation of the hard rule. The service closed or killed no program of `Kid`. No program of `Kid` ended during the checks. The operator did not use `taskkill`. Each rollback of the VM discarded the running programs.

All times are local time (CET, UTC+1). The server logs and the server database use UTC.

## Setup

| Item | Value |
|---|---|
| VM | VM 103, Windows 11 Pro 26300 (`w11-base`). VM 102 was stopped. The run rolled back VM 103 three times: at 15:12:47 (8.10 and 8.11), at 15:50:04 (8.12) and at 15:58:14 (8.13). |
| Build | `main` at 7fff016 (8.10, 8.11, 8.13) and e2e1df7 (8.12), copied with `tar` to `C:\dev\…` and installed with `scripts/vm/guest/deploy.ps1 -Source …` (VmTest, framework-dependent). Both builds have the version 1.6.0. |
| Restricted User | `Kid` (`VmTool restrict Kid 300`, Allowance Time 300 minutes, 00:00–23:59). |
| Rules | Package Rule 36 `Microsoft.Paint_8wekyb3d8bbwe` changed from Creative to Games (8.10, 8.11). File rule 37 `Homework.exe` → Study. Folder rule 37 `C:\Games\` → Games (8.13). |
| Break Rules | The session Break Rule of `Kid` was off. The Games Category Break Rule was on, N = 10, M = 5 (8.10, 8.13), and N = 12, M = 5 after the change in the server web admin (8.11). `telegram_notify_break` was on. |
| Servers | Two throwaway Docker containers on the Mac (192.168.11.75), not the Policy Server in LXC 221: `pcs-cb-main` (image built from `main` at 7fff016, port 8443) for 8.11 and 8.12, and `pcs-cb-v010` (port 8444) for 8.13. The logs say "Parental Control Server v0.1.0" for both, because the server keeps its own version. |
| Pairing | A small test program (`PairTool`, scratchpad only) calls `ServerPairing` of `ParentalControl.Core` with the Pairing Code and confirms the pin. It does the same steps as the Admin app. |
| Shorter play phases | The run set `play_minutes` of `category_break_state` with `VmTool sql`, after the first counted minute (see "Findings"). |
| Console | `Kid` signed in on the Proxmox console with a temporary password. For the Admin app in 8.13, `nick` signed in with a temporary password. The passwords were only in the scratchpad. The rollback restores them. |
| Telegram | No bot token. |
| After the run | VM 103 stopped and rolled back to `w11-base` at 16:17. The containers, their volumes and the test images are removed. |

## Results

| Task | Time | Result |
|---|---|---|
| 8.10 Store app in Games on Windows 11 | 15:25–15:37 | PASS. See "8.10". |
| 8.11 Pairing with the server of this change | 15:38–15:49 | PARTIAL (needs the parent): all parts without Telegram pass. See "8.11". |
| 8.12 Older PC build with the new server | 15:50–15:57 | PARTIAL: all parts pass except the error on the PC, which was not checked. See "8.12". |
| 8.13 This PC build with the server v0.1.0 | 15:58–16:16 | PASS, with the server image built from the tag. See "8.13". |

### 8.10

1. Paint (`mspaint.exe`, pid 4700, a Store app of the package `Microsoft.Paint_8wekyb3d8bbwe`) was in front. `Homework.exe` was open behind it. A notification window ("Neue Benachrichtigung") of `ShellExperienceHost` held the foreground at first. A click into Paint ended that.
2. The run set `play_minutes` to 4 at 15:25:49.
3. 15:27:20.762 "Dispatched the 5m Category Break warning for "Games" to Kid". 15:31:20.832 "Dispatched the 1m Category Break warning".
4. 15:32:20.859 "Category Break "Games" of Kid starts: 5 min until 15:37". 15:32:20.869 "Pending suspension of C:\Program Files\WindowsApps\Microsoft.Paint_11.2609.441.0_x64__8wekyb3d8bbwe\PaintApp\mspaint.exe (pid 4700, "Games", "CategoryBreak"): suspend in 10 s".
5. 15:32:31.379 "Suspended … mspaint.exe (pid 4700, "Games", "CategoryBreak") of Kid": 10.5 s after the start. 14 of 14 threads were suspended. Paint was minimized. `Homework.exe` ran. The session was not locked.
6. The widget showed "Spiele: Pause bis 15:37". The tray tooltip showed "Parental Control: noch 4 Std. 45 Min. / Spiele: Pause bis 15:37" (screenshots below).
7. 15:34:20.918 "Child Resume of Kid: a paused program runs again (1 of 3 in 10 min)". Nobody resumed Paint. The thread count of Paint went from 14 to 20. 15:34:31.413 "Suspended … (pid 4700 …) of Kid again". See "Findings".
8. 15:37:20.981 "Category Break "Games" of Kid ended (elapsed, suspended a process: true)". 15:37:20.996 "Resumed … mspaint.exe (pid 4700, "Games"): Category Break ended ("Ok")": 15 ms after the end. pid 4700 still ran at 15:37:31. Windows did not end Paint.
9. The end message "Die Pause für Spiele ist vorbei. Deine Programme laufen weiter." showed. The Category Usage of Games stayed 7 during the break.
10. The run did not check the mute, because Paint plays no sound. 8.2 on VM 102 checked the mute.

![Start of the break: Paint is minimized, the widget line](img/2026-12-02-category-breaks-vm103-start.png)

![Tray tooltip during the break](img/2026-12-02-category-breaks-vm103-tray.png)

![End message](img/2026-12-02-category-breaks-vm103-end.png)

### 8.11

The run used the throwaway container `pcs-cb-main` (built from `main` at 7fff016), not the Policy Server in LXC 221.

1. Pairing at 15:38:09 with `https://192.168.11.75:8443`. Server log: "Device 6dIUsb-pqV4KLAzmt9H_IQ (WIN11-VM) paired from 192.168.65.1, revision 1". PC log 15:38:20: "Server Mode: the sync … starts".
2. `GET /api/admin/devices`: `"policyFeatures":["category_breaks"]`, `"categoryBreaksWarning":null`. The server took over the Games rule of the PC (on, 10/5).
3. 15:39:54 the run set N = 12 in the card "Pausen pro Kategorie" of the server web admin and selected "Speichern" (screenshot below). Audit: "category_break_rule … user 1 Games: CategoryBreakRule { Enabled = True, UseMinutes = 12, BreakMinutes = 5 }".
4. Revision 1 and revision 2 have `"policy_requires":"category_breaks"` in their settings. PC log 15:40:21.042: "Category Break Rule "Games" of user 1 changed outside this step from … UseMinutes = 10 … to … UseMinutes = 12 …". The server showed `appliedRevision` 2, `newestRevision` 2.
5. Paint in front. 15:47:21.145 the 1-minute warning. 15:48:21.172 "Category Break "Games" of Kid starts: 5 min until 15:53". 15:48:31.689 "Suspended … mspaint.exe (pid 4700 …) of Kid".
6. The server received the alert: `parent_alerts` row `category_break_started`, `"category":"Games"`, `breakEndsUtc` 14:53:21Z, received at 14:48:22Z. `sent_at_utc` is empty, because the server has no bot.
7. 15:49:03 the run selected "▶️ Pause beenden" in the category card. The page asked "Die Pause für Spiele von Kid jetzt beenden? Die Programme laufen dann weiter." Command `end_category_break` (category Games), delivered at 14:49:03.548Z, result `done` at 14:49:03.589Z.
8. PC log 15:49:02.579 "Category Break "Games" of Kid ended (parent, suspended a process: true)". 15:49:02.580 "End of the Category Break "Games" of Kid by the parent: "Ended"". 15:49:02.588 "Resumed … mspaint.exe (pid 4700, "Games")". The clock of the VM was about 1 s behind the clock of the Mac. The end message showed (screenshot below).
9. Before step 7 the run by mistake selected the first "▶️ Pause beenden" on the page. That button is in the command card and ends a session Break. The command `end_break` got the result `no_break`, and the Category Break continued. This is correct. See "Findings".

![The Games rule in the server web admin](img/2026-12-02-category-breaks-server-card.png)

![The server web admin after the end command](img/2026-12-02-category-breaks-server-end.png)

![The PC after the end from the server](img/2026-12-02-category-breaks-vm103-server-end.png)

### 8.12

1. Build e2e1df7 ("feat(service): send Telegram through the Policy Server in Server Mode (#117)"), the commit before `docs(spec): propose category-breaks (#120)`. Installed at 15:50–15:52 on the rolled-back VM.
2. The first Pairing at 15:52:28 stopped on the PC: "PairingException: The first revision of the server differs from the policy of this PC (the setting telegram_notify_break differs)". The server settings apply to all PCs, and the first PC had set `telegram_notify_break` to true. The run set it to true on this PC (`VmTool setting`) and paired again at 15:52:43: "paired, revision 1". Device `nHydBpK1C8uUJqYJ1I5mjg`, `policyFeatures` [], confirmed at 15:53:13. See "Findings".
3. 15:53:18 `PUT /api/admin/devices/nHydBpK1C8uUJqYJ1I5mjg/category-breaks/3/Games` with on, 10/5: 409 "Dieser PC kennt Kategorie-Pausen noch nicht. Aktualisiere zuerst Parental Control auf diesem PC." The table `category_break_rules` had only the row of the first PC (`1|Games|1|12|5`). The `newestRevision` of the old PC stayed 1.
4. 15:53:30 a normal change: the category limit Video 90/120. PC log 15:53:29.418 "Policy Revision 2 applied (0 new Bonus Grants, 0 Break Rule changes)". `VmTool limits`: "Video: 90/120".
5. The run stopped the container, added the row `3|Games|1|10|5` to `category_break_rules` of its database, and started the container again at 15:54:46.
6. `Kid` signed in. `TestGame.exe` (pid 10660) and `Homework.exe` (pids 10880 and 11212) ran from 15:56.
7. 15:56:30 one more change: the category limit Social 60/90. Revision 3 of the old PC has `"policy_requires":"category_breaks"`. Revision 2 has no such key.
8. PC log 15:56:29.937 "Server sync failure SettingNotAllowed: The settings key 'policy_requires' is not in the allowlist. (0 more of this kind in the last hour). The PC keeps the applied policy." `VmTool limits` still showed "Social: 120/180". The server showed `appliedRevision` 2, `newestRevision` 3.
9. The server web admin showed for this PC: "Dieser PC kennt seine Kategorie-Pausen nicht. Er lehnt neue Regeln ab, bis Parental Control auf ihm aktualisiert ist oder die Kategorie-Pausen aus sind." The card showed "Dieser PC kennt Kategorie-Pausen noch nicht. …" and for Games "An, aber der PC kennt die Regel nicht. Speichern schaltet sie aus." (screenshot below).
10. At 15:57:28 `TestGame.exe` (pid 10660) and both `Homework.exe` processes still ran. The service log of the old build has no close or kill line.

The run did not open the Admin app of the old PC and did not read `server_link.last_error`. The service log and the server web admin show the error. So the part "shows the error" of 8.12 is not checked on the PC.

![Server web admin: the old PC and its rule](img/2026-12-02-category-breaks-server-old-pc.png)

### 8.13

1. This build (7fff016) on the rolled-back VM. 16:00:20 the Games rule went on in Local Mode (10/5).
2. The image `ghcr.io/nick-beee/parental-control-server:0.1.0` (amd64, label revision 9dd1813) ran on the Mac in emulation (qemu). The admin setup worked. At each Pairing (16:00:46 and after a restart) the server process stopped with "Process terminated. UnhandledException … at DynamicClass.InvokeStub_JsonPropertyInfo`1..ctor … qemu: uncaught target signal 6 (Aborted)". The PC said "The server does not answer. This PC saved nothing."
3. The run built the image again from the tag `server-v0.1.0` (commit 9dd1813) for arm64 and used it with the same volume. The Pairing worked at 16:02:57: "Device FfzaG6DrN_yji2ZmzXtZpQ (WIN11-VM) paired …, revision 1". The PC did not stop with "first revision … differs", although it had a Games rule.
4. The device list of the old server has no `policyFeatures` field. The server log has no warning, no error and no refusal after the Pairing. PC log 16:03:10 "Server Mode: the sync with https://192.168.11.75:8444 starts".
5. The PC kept the rule: `category_break_rules` `1|Games|1|10|5`. `server_link.server_features` was NULL.
6. `TestGame.exe` (pid 10700) in front. 16:06:40.459 the 1-minute warning. 16:08:40.505 "Category Break "Games" of Kid starts: 5 min until 16:13". 16:08:51.024 "Suspended C:\Games\TestGame\TestGame.exe (pid 10700, "Games", "CategoryBreak") of Kid". 16:13:40.629 "ended (elapsed …)". 16:13:40.642 "Resumed … (pid 10700 …)". pid 10700 still ran after the end.
7. `Kid` locked the session, and `nick` signed in as a second user. The Admin app, Settings, Policy Server showed "The server does not know category breaks. Update the server. This PC keeps its category breaks." (screenshot below).

The cause of the stop in step 2 is not confirmed. The same source worked as a native arm64 build. So the cause is probably the emulation on the Mac, not the server. The run did not check the GHCR image on an amd64 host.

![Admin app with the old server](img/2026-12-02-category-breaks-vm103-old-server.png)

## Findings

- **Windows 11 resumes a suspended Store app, and the service counts a Child Resume (8.10).** At 15:34:20, 2 minutes after the suspension, Paint ran again and had 20 threads instead of 14. Nobody resumed it. The service counted "Child Resume (1 of 3 in 10 min)" and suspended Paint again 10.5 s later. The probable cause is the Process Lifecycle Manager of Windows 11 for packaged apps. The cause is not confirmed. Three such resumes in 10 minutes start a Resume Lock without a fault of the child. Check this on the child's PC with a Store game.
- **Two buttons with the same text on the device page of the server (8.11).** The command card has "▶️ Pause beenden" for the session Break, and the category card has "▶️ Pause beenden" for a Category Break. Only the confirmation text and the accessible name ("Pause für Spiele von Kid beenden") tell them apart. The run selected the wrong one first. The server and the PC handled it correctly (`no_break`).
- **A second PC cannot pair if a server setting differs (8.12).** The server settings (for example `telegram_notify_break`) apply to all PCs. A new PC with another value stops the Pairing with "The first revision of the server differs from the policy of this PC". This is not part of this change.
- **The start of a break after the 1-minute warning (8.13).** The 1-minute warning came at 16:06:40 and the start at 16:08:40, 2 minutes later. In 8.10 and 8.11 the start came 1 minute after the warning. The run had changed `play_minutes` with SQL. The cause is not confirmed.
- **Category Rest after a SQL change (8.11).** The run set `play_minutes` to 11 at 15:41:59. Paint had been out of the foreground since 15:37, so the service saw a Category Rest of more than 5 minutes and set the play time to 0. This is correct. The second change at 15:47:16 worked.
- **An error at the service start.** At each first start after the install the log has "[ERR] Could not write the Control Time Zone W. Europe Standard Time … DataFolderUnsafeException: The data folder step of the service has not finished." The service ran normally after it. This is not part of this change.

## Steps for the parent

These parts need a Telegram test bot on a Policy Server. Do them with a throwaway server, not with the server in LXC 221 if it is in use:

1. In the server web admin, card "Telegram-Bot", enter the token of the test bot and connect the chat.
2. Pair VM 103 (build of this change) with the server. In the settings of the server, turn on the Telegram notice for breaks.
3. Set the Games Category Break Rule of `Kid` to on, 10/5. Play a Games program (Paint with the Package Rule set to Games) for 10 minutes.
4. Expected: a notice from the server bot with the name of the PC and the text "Pause für Spiele von Kid bis HH:mm Uhr.", with the button "▶️ Pause beenden".
5. Tap the button. Expected: the program runs again within 60 seconds, the PC log has "End of the Category Break "Games" of Kid by the parent", and the chat gets a confirmation.

## Not run

- The Telegram parts of 8.11 (see above).
- The GHCR image `server-v0.1.0` on an amd64 host.
- The Admin app of the old PC in 8.12.
- The child's PC.
