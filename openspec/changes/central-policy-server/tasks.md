# Tasks

## 1. Policy document in the Domain

- [x] 1.1 Add the policy document model to `ParentalControl.Domain` (users, per-user limits, day schedules, exceptions, break rules, App Categories, App Rules, settings, Bonus Grants; design D8) with JSON serialization; verify a round-trip xUnit test in `tests/ParentalControl.Domain.Tests`.
- [x] 1.2 Add the settings allowlist and the revision check (signature over the received bytes, Device ID, revision higher than applied, no key outside the allowlist; design D6, D8) as pure code; verify xUnit tests for each refusal case of the `server-mode` spec ("Only a valid and newer Policy Revision applies", "Secrets are not in the policy").
- [x] 1.3 Add the request signature (canonical string, ECDSA P-256/SHA-256, ±5 minutes, nonce; design D5) with an abstraction for the key so the Domain needs no CNG; verify xUnit tests for a valid, an old, a replayed and a changed request.
- [x] 1.4 Add the fingerprint format (design D6) and the Pairing Code format (design D7); verify xUnit tests with fixed vectors.

## 2. Server project and container

- [x] 2.1 Create `src/ParentalControl.Server` (`net10.0`, ASP.NET Core minimal API) with a reference to `ParentalControl.Domain`, and add it to the solution; verify `dotnet build` on the Mac.
- [x] 2.2 Add the server schema in `/data/server.db` with `PRAGMA user_version` (tables in design "New tables and columns"); verify a test that a fresh start creates version 1 and a second start keeps the data.
- [x] 2.3 Add the signing key and the self-signed TLS certificate at the first start, the `PCS_TLS_CERT`/`PCS_TLS_KEY` and `PCS_TRUSTED_PROXY` settings, and the HTTPS-only rule (design D15); verify tests: plain HTTP from a non-proxy source gets no web admin, a restart keeps the same key and certificate.
- [x] 2.4 Add the multi-stage `Dockerfile` (non-root user, volume `/data`) and `deploy/server/compose.yaml`; verify `docker build` and `docker run` on the Mac start the server and `docker logs` shows the Setup Token.

## 3. Server admin access

- [x] 3.1 Add the Setup Token flow and the TOTP setup (design D15) and the `pcserver reset-admin` command; verify tests for the scenarios of "Admin setup with a one-time Setup Token".
- [x] 3.2 Add the sign-in, the throttle (10/30 in 24 h), the 12-hour sessions, the Secure cookie and the Origin check, with `Totp`, `LoginThrottle` and `AdminRoutePolicy` from the Domain; verify tests for "Admin sign-in with TOTP" and "Admin routes need an Admin Session".

## 4. Server policy and revisions

- [x] 4.1 Add the admin policy routes below `/api/admin/devices/{deviceId}/` with the request and response shapes of the PC routes (schedule, schedule exception, settings, categories, App Rules with the device scope, breaks, grant; design D10, D16); verify API tests that each route changes the server tables and writes `audit_log`.
    - **Result (2026-11-30):** `AdminPolicyApi` below `/api/admin/devices/{deviceId}/`: dashboard, grant, schedule, schedule-exception, settings, categories, app-rules (with `deviceScope`), blocked-starts, breaks, with the bodies and shapes of the PC routes. Each write runs in `PolicyService.Change` with its `audit_log` entry. `AdminPolicyTests`: each route changes the tables and writes the audit entry; a user or a rule of another device gives 404; a value out of range gives 400 and no change.
- [x] 4.2 Make a new signed revision for each affected device after each policy change (a global change for each device), with the open Bonus Grants; verify tests: the number grows, a global change gives each device a revision, a device-scoped rule reaches only its device.
    - **Result (2026-11-30):** `RevisionBuilder` (one builder for each change, validated with `PolicyContentValidator`, signed, the exact bytes stored, the poll woken after the commit). `AdminPolicyTests`: the number grows, a Games limit gives each device that is not removed a revision, a device-scoped rule reaches only its device, a global rule with the key of a device rule gives one rule.
- [x] 4.3 Add `GET /api/device/poll?after=` with long polling (50 s) and the device signature check; verify tests: answer at once for a newer revision, 204 after the hold, 410 for a removed device, refusal of a replayed request.
    - **Result (2026-11-30):** `DeviceAuthFilter` (signature over the raw target, ±5 minutes, `seen_nonces`), `Date` on each answer, `GET /api/device/poll` with `DeviceSignals`. `DeviceAuthTests` and `PollAndCommandTests`: an answer at once for a newer revision, 204 after 50 s of the fake clock, a grant wakes an open poll, 410 for a removed device (also for an open poll), a replayed, changed, old or foreign request gives 401.
- [x] 4.4 Add `POST /api/device/edits` that accepts only `schedule_exception` and `schedule_day` for a user of that device (design D13); verify tests for an accepted edit (new revision) and a refused kind.
    - **Result (2026-11-30):** `POST /api/device/edits`. `DeviceDataTests`: an approved exception and a day schedule give a new revision; another kind, a wrong shape, a past date, bad values and a user of another device give `accepted: false` and no revision.
- [x] 4.5 Compute the dates of Bonus Grants, schedule exceptions and usage summaries in the Control Time Zone that the device sent last (design D8); verify a server test with a grant at 00:30 local time in a UTC container.
    - **Result (2026-11-30):** `DeviceClock` (Windows zone IDs, UTC with a warning for a missing or unknown ID). `DeviceDataTests`: a grant at 00:30 local time on 2 December (23:30 UTC on 1 December) is for 2 December; the exceptions start at the local today; without a zone the date is the UTC day and the device list warns. The runtime image resolves "W. Europe Standard Time".

## 5. Pairing

- [x] 5.1 Server: add "PC hinzufügen" (Pairing Code, 10 minutes, one use, 5 wrong tries, 20 wrong codes per hour in total) and `POST /api/pair` that saves the device, its users and its first policy (design D7, spec "The first policy comes from the PC"); verify tests for the scenarios of "One-time Pairing Codes" and that the first revision equals the sent policy.
    - **Result (2026-11-30):** `POST /api/admin/pairing-codes` (code, address, Server Signing Key and TLS fingerprints), `PairingService`, `POST /api/pair` (403 for a refused code, 429 for the limit), `DELETE /api/pair/{deviceId}` and `DELETE /api/device` (signed), the device list and the removal. `PairingTests`: one use, expiry after 10 minutes, 5 wrong tries, 20 per hour, the first revision equals the sent policy, the rules of a PC stay on that PC, a second PC keeps the categories of the server, a cancel removes only the signed device.
- [x] 5.2 Admin app: add the Device Key (`CngKey.Create` machine key, no export, DACL SYSTEM and Administrators only; design D5) and the dialog "Mit Server verbinden" with the TLS confirmation and the fingerprint confirmation; verify on test VM 102: after a Pairing the key exists, and `icacls`-equivalent output of the key file under `C:\ProgramData\Microsoft\Crypto\Keys` lists only SYSTEM and Administrators.
    - **Result (2026-11-30):** `DeviceKeyStore.CreateMachineKey` (Core) makes the key with the DACL `D:P(A;;GA;;;SY)(A;;GA;;;BA)` as a creation parameter; `ServerPairing` holds the steps (TLS probe, `POST /api/pair`, check, save, apply, signed cancel); the dialog `ServerConnectWindow` asks for the two confirmations. `ServerPairingChecks` on VM 102 (with the test key name `ParentalControl-Device-Test`): the key DACL read back and the ACL of the key file under `C:\ProgramData\Microsoft\Crypto\Keys` list only SYSTEM and Administrators, the export fails, the Pairing against a Kestrel HTTPS server with a self-signed certificate needs the confirmed pin, sends the policy of the PC, and after the confirmation the key exists and `server_link` has revision 1. The dialog itself is checked in the integration run (5.3, 5.4).
- [ ] 5.3 Check on test VM 102 as `Kid`: a PowerShell call that opens the key `ParentalControl-Device` fails with access denied (spec "Child cannot use the key"); `Kid` finds no route on port 5050 and no Agent Channel message that pairs.
- [ ] 5.4 Check on test VM 102: "Cancel" at the fingerprint leaves no `server_link` row and no key, and the server removes the device or lists it as not confirmed.

## 6. Sync worker on the PC

- [x] 6.1 Add the tables `server_link` and `bonus_grants` (design "New tables and columns"); verify a Windows test in `tests/ParentalControl.Tests` that a fresh and an upgraded database have both tables and that Local Mode needs no row.
    - **Result (2026-11-30):** `server_link`, `bonus_grants` and `server_commands` in `DatabaseManager.Initialize` (`CREATE TABLE IF NOT EXISTS`); `ServerLinkRepository` and the in-memory mode `ServerMode`. `ServerModeChecks` on VM 102: a fresh and an upgraded database (tables dropped, `Initialize` again) have the tables, Local Mode has no row, a second row is refused.
- [x] 6.2 Add the apply of a revision in one transaction (design D8), then `CategoryConfigCache.Invalidate()` and the break rule path of `BreakEnforcer.ChangeRule`; verify Windows tests: usage and Category Usage survive, a Bonus Grant applies one time, local bonus and server grants add up, an exception inside the apply rolls back.
    - **Result (2026-11-30):** `PolicyRevisionStore.Apply` (`BEGIN IMMEDIATE`, steps 1 to 5 of D8), with `PolicyContentValidator` before the transaction (xUnit), App Rules kept by (match type, pattern) so their ids stay, a row for each App Category, and `BreakEnforcer.ApplyStoredRuleChange` after the commit. `ServerModeChecks` on VM 102: usage and Category Usage survive, G1 in revisions 1 and 2 adds 30 one time, local 15 plus server 30 gives 45, an exception inside the transaction rolls back all tables.
- [x] 6.3 Add the sync worker (start and stop from a read of `server_link` every 30 seconds, long polling, back-off 5 s to 5 minutes, the TLS check with the OS store or the pin, the request time from the last server `Date` plus `Environment.TickCount64`, fail closed with events once per hour; design D1, D4, D5, D9); verify Windows tests with a fake server: a bad signature, an older revision, another Device ID and a 410 keep the applied policy, and a change of the system clock after the first answer does not change the request time.
    - **Result (2026-11-30):** `ServerSyncWorker`, `ServerSyncSession`, `ServerDeviceClient` (signed requests, TLS check with the OS store or the SPKI pin), `ServerSyncBackoff` (xUnit). `ServerModeChecks` on VM 102 with a fake server in memory: a bad signature, an older revision, another Device ID, a secret in the settings, a network error and 410 keep the applied policy; one event per kind and hour; the request time after a clock change is the server `Date` plus the monotonic time; the pin passes against a Kestrel HTTPS server with a self-signed certificate and a wrong or missing pin fails; Local Mode opens no key and sends no request, a deleted row stops the sync.
- [ ] 6.4 Check on test VM 102 with the server in Docker on the Mac: a change of the Games limit in the server web admin reaches the PC within 60 seconds; then pull the network of the VM (Proxmox: link down) for 10 minutes; expected: the limit of the last revision applies, `Kid` reaches it and the service suspends the Games process, no program closes.
- [ ] 6.5 Check on test VM 102: stop the service with `taskkill /f` during an apply (a test switch that waits inside the transaction); expected: after the restart the PC has the complete old revision.

## 7. Local editors, status and unpair

- [x] 7.1 Turn the local web admin off in Server Mode: each `/api/admin/*` route and the login answer 403 with the German text, `/admin` serves the view `managed`, `/request` and the Agent Channel stay (design D12); verify Windows tests for a policy route, the login (no Admin Session) and `/api/request`, and that after an unpair the local login works again.
    - **Result (2026-11-30):** `AdminGateAsync` answers 403 with `{error: "managed", message}` before any handler in Server Mode; `/admin` serves the view `managed` (the SPA shows the login form for it until 10.2, and the login shows the server text). `ServerModeChecks` on VM 102: the login with a valid code gives 403 and no cookie, `PUT /api/admin/categories` gives 403 and changes nothing, `/api/request` with a Request Token runs its handler, after the delete of the row the login works.
- [ ] 7.2 Make the Admin app editors of the policy read-only in Server Mode and keep the Control Time Zone, Telegram, TOTP and the data folder editable; add the status (address, last contact, applied revision, last error); verify on test VM 102 in the console: the editors are read-only and the status shows the values of `server_link`.
    - **Code (2026-11-30), console check open:** the limit, schedule and exception editors, the warning intervals, the request limit, the messages, the Language Preset and the Telegram notices are read-only in Server Mode with `ServerModeTexts.ReadOnlyEditors` (also a guard in each command); the bot token, the chat ID, the Control Time Zone, TOTP, the data folder and the Bonus Minutes stay editable. The card "Policy-Server" in the settings shows `ServerLinkStatus` (address, last contact, applied revision, last error, "removed by the server"); `ServerPairingChecks` checks the text. The check in the Proxmox console remains.
- [x] 7.3 Add "Vom Server trennen" (signed `DELETE /api/device`, delete the key, delete `server_link`); verify on test VM 102: in Server Mode `http://localhost:5050/admin` shows only the server text; after the unpair the PC is in Local Mode with the same limits and the local web admin signs in and changes a limit again.
    - **Result (2026-11-30):** `ServerPairing.UnpairAsync` and the button "Vom Server trennen". `ServerPairingChecks` on VM 102, with the web server in process (not the installed service): in Server Mode the login and a limit PUT answer 403; the unpair sends the signed `DELETE /api/device`, deletes the key and the row, keeps the policy tables; then the login with the same TOTP secret works and a limit PUT saves. The key delete works while another handle holds the key.
- [ ] 7.4 Check on test VM 102: remove the device in the server web admin; expected: the PC keeps the policy, stays in Server Mode, and the Admin app shows "removed by the server".

## 8. Telegram schedule changes

- [x] 8.1 Send the `app_exc` and `app_perm` approvals as a Device Policy Edit in Server Mode and answer the German error text when the server is not reachable (design D13); verify Windows tests with a fake server for both cases.
    - **Result (2026-11-30):** `ScheduleChangeApproval` (Core) with the hook `SendPolicyEdit`, set by the sync worker to `ServerPolicyEditSender` and `CurrentClient`. `ServerPairingChecks` on VM 102 with a fake server: accepted edits (one day and permanent) are signed, write no schedule table and resolve the request; a server that is down, a 502 and no connection give the German text and change nothing; a refusal changes nothing; Local Mode writes the exception as before.
- [ ] 8.2 Check on test VM 102 with a test bot: a schedule-change request from `Kid`, approved in Telegram, reaches the PC as a new revision; with the server stopped, the bot answers that the change did not apply and the schedule on the PC stays.

## 9. Usage upload

- [x] 9.1 Add the day summaries and `POST /api/device/usage` with the Control Time Zone and `usage_confirmed_through` (design D14); verify Windows tests: two offline days upload after the reconnect, and no document contains capture data.
    - **Result (2026-11-30):** `ServerUsageUploader` (registered instead of `NoServerUsageUploader`), `UsageSummaryReader` and `UsageUploadPlan` (xUnit). `ServerPairingChecks` on VM 102: two offline days and today upload in one signed request with the Control Time Zone, the data of each table and the parsed times; no reason text and no capture data are in the body; `usage_confirmed_through` is saved as yesterday, the next upload sends only today, a failed upload keeps the saved day.
- [x] 9.2 Server: save the summaries (replace per device, SID and date) and show them in the web admin as text only; verify a server test with an exe name that contains HTML markup.
    - **Result (2026-11-30):** `POST /api/device/usage` (replace per device, SID and date; the Control Time Zone; `confirmedThrough` is the latest date of the upload) and `GET /api/admin/devices/{deviceId}/usage`. `DeviceDataTests`: a day sent again replaces the stored one, and an exe name and a path with HTML markup come back as the same JSON strings in the usage, the dashboard and the blocked starts. The web admin shows them with task 10.1.

## 10. Web admin for both hosts

- [ ] 10.1 Add the `pc-admin-host` meta tag, the device picker, the device list and the server API base in `web/admin` (design D16); hide the live cards on the server host; verify `npm run lint`, `npm run typecheck` and Vitest tests for both hosts.
- [ ] 10.2 Add the view `managed` for the PC host in Server Mode (only the German server text and the link); verify a Vitest test and add all new texts to `web/admin/src/i18n/de.ts`.
- [ ] 10.3 Add one API test set for the policy routes that runs against the PC host (in `tests/ParentalControl.Tests`) and against the server host (server tests), with the same request bodies and response shapes (spec "The same Admin API as the PC"); verify that both runs pass.

## 11. Docs

- [ ] 11.1 Update ADR 0015 (`docs/adr/0015-central-policy-server.md`, written with the proposal) to the built result and set its status to Accepted; verify that each decision in it matches the code.
- [ ] 11.2 Check the GLOSSARY terms of this change (Policy Server, Local Mode, Server Mode, Device, Device ID, Device Key, Pairing, Pairing Code, Server Signing Key, Policy Revision, Bonus Grant, Device Policy Edit, Setup Token; written with the proposal) against the built result; verify that the code, the specs and the UI texts use them.
- [ ] 11.3 Write the install of the server (Docker, LXC on pve2, Tailscale serve, the backup of `/data`, reset-admin) in `docs/server.md` and link it from the README; split stage 4 in `docs/ROADMAP.md` into this change and the three follow-ups and park #41 there; verify that a fresh install by the doc steps works on the Mac with Docker.

## 12. Release of the image

- [ ] 12.1 Add a CI job that builds the server and runs its tests on each PR, and a workflow that builds and pushes `ghcr.io/nick-beee/parental-control-server` on a `server-v*` tag; verify a CI run on the PR and a test tag in a fork branch.

## 13. Server Commands

- [x] 13.1 Domain: add the command document (id, Device ID, kind, SID, parameters, `notAfter`) and its check (signature, Device ID, kind, expiry in server time, seen id; design D18); verify xUnit tests for each refusal case of "Server Commands run one time and only in time".
- [x] 13.2 Server: add the command routes for `lock`, `sign_out` and `end_break`, the signature, the delivery on the open poll, the expiry after 2 minutes, the result route and the states in `commands`; verify server tests: delivery within 3 seconds to an open poll, no delivery after the expiry, state "expired".
    - **Result (2026-11-30):** `CommandService` and `POST /api/admin/devices/{deviceId}/commands` (`lock` 5 to 60 s, `sign_out`, `end_break`), the delivery on the open poll, the expiry after 2 minutes, `POST /api/device/commands/{id}/result` and the command list. `PollAndCommandTests`: an `end_break` reaches an open poll within 3 seconds, a command to an offline PC is never delivered and shows expired, a result is stored once and only from its device. `EndToEndTests` runs `PolicyRevisionCheck` and `ServerCommandCheck` of the PC on the answers.
- [x] 13.3 PC: add the table `server_commands`, run each command through the code of the local route (`lock-session`, `force-logoff`, `breaks/{userId}/end`), write the id before the run, and send the result; verify Windows tests with a fake server: a replayed command does not run, an expired command does not run also with the system clock set back, a user without a session gives `not_signed_in`.
    - **Result (2026-11-30):** `ParentActions` holds the bodies of `lock-session`, `force-logoff` and `breaks/{userId}/end`; the routes and `ServerCommandRunner` call it. `ServerCommandRepository` (the `IServerCommandLog`) writes the id before the run; results are sent and sent again after a failure (`result_sent`). `ServerModeChecks` on VM 102: a replayed command does not run, an expired command does not run with the system clock set back by one hour, a lock for a user without a session gives `not_signed_in`, `end_break` without a Break gives `no_break`.
- [ ] 13.4 Web admin (server host): add the buttons per user (lock with countdown and message, sign out, end break) and the command states; verify Vitest tests and add the texts to `web/admin/src/i18n/de.ts`.
- [ ] 13.5 Check on test VM 102 in the Proxmox console with `Kid` signed in: `lock` with 15 s from the server web admin shows the countdown within 10 s and locks at its end; `end_break` during a Break ends it; `sign_out` with a suspended Notepad resumes it and ends the session; with the VM network down for 3 minutes, a `lock` sent in that time never runs and shows "expired". Expected: no program of `Kid` closes except by the sign-out.

## 14. Integration checks

- [ ] 14.1 Run the full flow on test VM 103 (Windows 11) with the server in an LXC on pve2: Pairing, a limit change, a Bonus Grant, a break rule change during a break (the break continues), a `lock` and an `end_break` from the server, an offline hour, the usage summary, unpair; expected: each spec scenario of `server-mode` that the run covers passes, and no program of `Kid` closes.
- [ ] 14.2 Run `scripts/vm-test.sh`; expected: `ALL ASSERTIONS PASSED`. Run `dotnet test tests/ParentalControl.Domain.Tests`; expected: all tests pass.

## Workflow follow-up

- `/opsx:verify` against the specs, then `/opsx:archive`.
- The child's PC: pair only after the shadow week, after the user decides to switch from Time Boss, and after a release with this change.
- Follow-up changes: `server-live-actions`, `server-telegram`, `server-app-classification`.
