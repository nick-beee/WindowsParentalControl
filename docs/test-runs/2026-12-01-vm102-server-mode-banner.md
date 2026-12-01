# server-mode-dashboard-banner on VM 102 (2026-12-01)

This run checks task 3.1 of the change `server-mode-dashboard-banner` (issue #107) on Windows 10. The check uses a PC in Server Mode without the local sign-in.

Result: PASS. In Server Mode the dashboard of the Admin app shows the blue note with the address of the Policy Server, and no lock text. After "Disconnect from server", the amber lock banner shows again.

All times are local time (CET, UTC+1).

## Setup

| Item | Value |
|---|---|
| VM | VM 102 on pve2, Windows 10 22H2. The same session as the check of #115 (`docs/test-runs/2026-12-01-vm102-fix-115.md`). VM 103 was stopped. |
| PC build | Branch `t3/fix-resume-lock-relock` (main at d7edb87 plus the fix of #115), installed with `scripts/vm/guest/deploy.ps1` (VmTest build). The banner code is the code of `main`. |
| Policy Server | A throwaway server: the image built from the same tree (`docker build -f deploy/server/Dockerfile`), run in Docker on the Mac with its own volume, port 8443, self-signed certificate. The PC used the LAN address of the Mac. The server on LXC 221 was not used. |
| Server setup | The Setup Token from `docker logs`, the TOTP setup and the sign-in through the API with a Python script (HMAC-SHA1). The Pairing Code also came from the admin API of the server. |
| Local sign-in | Removed before the check: `VmTool sql` deleted `totp_secret`, `totp_enabled`, `totp_last_step` and `totp_setup_at` from `app_settings`. |
| Console | `nick` signed in on the Proxmox console with a temporary password (kept only in the scratchpad). The rollback restores the password. The session of `Kid` stayed disconnected under the Resume Lock of the #115 check. |
| Method | After the switch from the session of `Kid` to `nick`, the console ignored the mouse (the QMP tablet). The keyboard worked. A script as `nick` (elevated, through a scheduled task) used UI Automation to select the buttons, to fill the dialog and to read the texts. The keys `y` and `ret` answered the message boxes. The screenshots came from `screendump`. |

## Results

| Step | Time | Result |
|---|---|---|
| 1. Local Mode, no local sign-in | 11:10 | The amber banner "🔒 The web admin is locked." with "Open Settings and select "Set up sign-in" under "Web admin sign-in"." |
| 2. Pairing | 11:15 | "Connect to server" with the LAN address of the Mac and a new Pairing Code. The TLS fingerprint (`7GAPG2LB …`) and the fingerprint of the Server Signing Key (`QRCW2RGM …`) in the dialogs were equal to the server log. "This PC is now connected to the server … (revision 1)." The server listed the device with `confirmed: true` and revision 1 applied. |
| 3. Dashboard in Server Mode | 11:16 | PASS. The blue note "🖥 This PC is in Server Mode. The Policy Server https://… manages its policy." and the second line "The local web admin is off. Change the limits, the schedules and the messages in the web admin of the Policy Server." No "The web admin is locked" and no hint to set up the sign-in. |
| 4. Settings line "Web admin sign-in" | 11:16 | PASS. "Not set up. This PC is in Server Mode, so the local web admin is off. Use the web admin of the Policy Server https://…. The local sign-in works again after you disconnect this PC from the server." |
| 5. Disconnect from server | 11:17 | PASS. After "Disconnect from server" and "Yes", the settings showed "Mode: Local Mode". The dashboard showed the amber lock banner of step 1 again. The server listed the device with `removed: true`. |

The button "Set up sign-in" stays on the settings page in Server Mode. This agrees with the change: the managed text of the settings says that the sign-in (TOTP) stays editable on the PC, and the requirement covers the text of the line.

Local Mode without the local sign-in (step 1):

![Local Mode: amber lock banner](img/2026-12-01-banner-local-mode.png)

Server Mode (step 3). The address of the server is hidden:

![Server Mode: blue note with the Policy Server](img/2026-12-01-banner-server-mode.png)

After "Disconnect from server" (step 5):

![After the disconnect: amber lock banner](img/2026-12-01-banner-after-disconnect.png)

## After the run

The container, its volume and the test image were removed at 11:20. VM 102 was stopped and rolled back to `test-base-net10` at 11:20. VM 102 and VM 103 were stopped.
