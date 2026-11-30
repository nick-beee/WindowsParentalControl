# Design

## Context

See proposal.md for the motivation. The current state that shapes the design:

- One SQLite file (`data.db` in the admin-only data folder) holds policy, usage, runtime state and secrets. `DatabaseManager` and static repositories open it. The service and the elevated Admin app both write it directly; there is no API between them.
- Almost every reader queries SQLite on each use (`ScheduleRepository.GetEffectiveLimit`, `BreakRepository.GetRule`, `SettingsRepository.Get`). The one cache is `CategoryConfigCache` for `app_categories` and `app_rules`, invalidated in-process only. So a change that a second process writes to the tables reaches the enforcement without a notice, except the category cache.
- `usage` mixes the counted `minutes_used` with the parent's `bonus_minutes`. `app_settings` mixes policy keys, secrets (`totp_*`, `telegram_bot_token`, `admin_session_epoch`) and internal flags (`data_folder_*`, `*_seeded`).
- The default `app_rules` contain folder paths of this PC (`CategoryRepository.LocalDefaultRuleFolders()`).
- The Telegram bot runs in the service and long-polls `getUpdates`. Its schedule-change buttons (`app_exc`, `app_perm`) write `schedule_exceptions` and `schedule_days`.
- There is no schema version and no device identity. Users are local rows keyed by SID.
- `ParentalControl.Domain` is `net10.0` and has no WinAPI calls, so a Linux server can use it.

Decisions marked "decided by the orchestrator" were taken under the user's delegation (memory `autonomous-orchestration`). The user approves this proposal before any build.

### One web admin, two hosts

The web admin (the SPA and the Admin API contract) has two hosts:

- **The PC (Local Mode).** The service holds the policy in `data.db` and serves the web admin on port 5050, as today. Its access stays limited to this PC (and to the LAN only if the parent opens a firewall port). The user accepts this limit (2026-11-30).
- **The Policy Server (Server Mode).** A container on another machine holds the policy of one or more PCs and serves the same web admin. This is the preferred mode: the README and the Admin app recommend it.

The two hosts share the SPA and the route contract (D16), not the storage code: the PC keeps its Windows repositories, and the server has its own tables. One API test set runs against both hosts to keep them equal (task 10.3). A PC moves from the first host to the second with a Pairing, which takes its policy along (spec "The first policy comes from the PC").

*Alternative rejected:* the server in Docker Desktop on the controlled PC. Docker on Windows needs WSL2 or Hyper-V, runs in a user session, and adds a second copy of the policy on the same PC with no gain over the service that already serves the web admin.

## Goals / Non-Goals

**Goals:**
- The policy has one source in Server Mode: the Policy Server.
- The PC enforces from local tables, with or without the server. The enforcement code does not change its reads.
- No new attack path for the child: no inbound port, no route of the Agent or the child that pairs or changes the policy, no rollback.
- Local Mode stays exactly as today.

**Non-Goals:**
- Capture, prompt and the live session view from the server, the Telegram bot on the server, AI classification (named follow-ups in proposal.md).
- One time budget across several PCs.
- A replacement of SQLite or of the static repositories on the PC.

## Decisions

### D1. Two modes; Server Mode is opt-in per PC

A PC is in Local Mode until a Pairing. The mode is the presence of the one row of the new table `server_link`. Local Mode runs no new code path except a read of `server_link`. The service has no channel from the Admin app, so it reads the row at start and then every 30 seconds; a new row starts the sync worker, a deleted row stops it. The Admin app does not restart the service.

*Alternative rejected:* the server as the only mode (the PC needs the server). That breaks the PCs without a server and makes the server a single point of failure for the limits.

### D2. Local SQLite stays the cache that the enforcement reads

The sync worker writes each Policy Revision into the existing policy tables. The enforcement keeps its queries. After an apply, the worker calls `CategoryConfigCache.Invalidate()` and raises the existing in-process events (`CategoryConfigCache.Changed`), so `CategoryEnforcer` and `BlockEnforcer` see the new rules at once.

*Alternatives rejected:* a new in-memory policy object that all enforcers read (a large refactor of each enforcer, with no gain for the limits); reads from the server at each tick (the limits would depend on the network).

### D3. The server: ASP.NET Core, .NET 10, SQLite, one container

New project `src/ParentalControl.Server` (`net10.0`, runs on Linux). It uses `ParentalControl.Domain` for the policy model (categories, App Rule matching, schedule logic) and `Microsoft.Data.Sqlite` for its own file `/data/server.db`. One `Dockerfile` (multi-stage: Node 22 builds `web/admin`, the .NET SDK builds the server, the runtime image `mcr.microsoft.com/dotnet/aspnet:10.0` runs it as a non-root user). The volume is `/data` (database, keys, certificate). CI builds the image and pushes it to `ghcr.io/nick-beee/parental-control-server` on a `server-v*` tag.

Recommended install (decided by the orchestrator): an LXC with Docker on pve2, the app in `ansible-proxmox`, as the roadmap planned for stage 4. A remote host works the same.

*Alternatives rejected:* Node.js/TypeScript (the policy logic would exist two times); PostgreSQL (a second container and a backup job for a few MB of data).

### D4. Transport: outbound HTTPS from the PC with long polling

The PC calls the server; the server never calls the PC.

- `GET /api/device/poll?after=<rev>`: the server answers at once if a newer revision exists or a Server Command waits (D18); otherwise it holds the request up to 50 s and then answers 204. The PC calls again at once. So a change reaches the PC in seconds while the server is reachable.
- On an error the PC waits 5 s, then doubles up to 5 minutes (spec: at least every 5 minutes).
- `POST /api/device/usage`, `POST /api/device/edits`, `POST /api/device/commands/{id}/result`, `POST /api/pair`.

`HttpClient` with `SocketsHttpHandler` in the service. TLS check: the OS trust store, or the SHA-256 of the SubjectPublicKeyInfo of the server certificate that the Pairing saved (for the self-signed certificate of D7). A certificate that passes neither check is a connection error (fail closed, D9).

*Alternatives rejected:* WebSocket or SignalR (more code and proxy settings for a gain of seconds); an inbound port on the PC (a new attack surface for the child, and a firewall rule; #41 showed the cost).

### D5. Device Key and request signatures

The Admin app makes the Device Key at the Pairing: an ECDSA P-256 CNG machine key, name `ParentalControl-Device`, created with `CngKey.Create(CngAlgorithm.ECDsaP256, name, new CngKeyCreationParameters { KeyCreationOptions = CngKeyCreationOptions.MachineKey, ExportPolicy = CngExportPolicies.None })` (WinAPI `NCryptCreatePersistedKey`, `NCryptFinalizeKey`). Its security descriptor (property `Security Descr`, WinAPI `NCryptSetProperty` with `DACL_SECURITY_INFORMATION`) gives SYSTEM and Administrators full access and nobody else any access.

Each device request carries the header `Authorization: PC-Device id=<deviceId>, ts=<unix seconds>, nonce=<16 random bytes, base64url>, sig=<base64url>`. The signature is ECDSA P-256 with SHA-256 over `METHOD \n path-and-query \n ts \n nonce \n base64(SHA-256(body))`. The path-and-query is the raw request target as sent (on the server `IHttpRequestFeature.RawTarget`), not the decoded path. The server checks the key of the device, the time (±5 minutes of the server clock) and that it did not see the nonce in the last 10 minutes (table `seen_nonces`).

The time does not come from the system clock, because the child can change it between two requests. The PC keeps the `Date` header of the last valid server answer and the value of `Environment.TickCount64` (a monotonic clock that the child cannot set) at that answer. The request time is that server time plus the elapsed ticks. Before the first answer after a start it uses the system clock; a wrong clock then gives a refused request, which is a connection error (fail closed).

*Alternatives rejected:* mutual TLS (breaks behind Tailscale serve and most TLS proxies); a bearer token in a file (the child cannot read the data folder, but a token is copyable and a machine key is not exportable).

### D6. Server Signing Key and signed revisions

At the first start the server makes an ECDSA P-256 key and keeps it in `/data/keys/signing.pem` (file mode 0600). A revision is a JSON document (UTF-8, the bytes as sent) plus a detached ECDSA P-256/SHA-256 signature over these bytes. The PC checks the signature over the received bytes before it parses them. The document contains `deviceId`, `revision` (a 64-bit number that only grows per device), `createdUtc` (only for display), and the policy (D8).

The Pairing saves the public key in `server_link.server_key`. The fingerprint that the Admin app and the server web admin show is the first 20 bytes of SHA-256 of the SubjectPublicKeyInfo, in 4 groups of 8 base32 characters (RFC 4648 alphabet, 160 bits).

*Why both TLS and signatures:* the signature protects the policy end to end, also with a TLS proxy in front and with a self-signed certificate. The revision number blocks a replay of an older, looser policy by a host on the LAN. The order never uses a time, because the child can change the clock of the PC (control-clock).

### D7. Pairing flow

1. In the server web admin the parent selects "PC hinzufügen". The server makes a Pairing Code (10 characters of Crockford base32, one use, 10 minutes, 5 wrong tries) and shows it with the server address and the fingerprint.
2. In the elevated Admin app the parent selects "Mit Server verbinden" and enters the address and the code. The Admin app connects. If the certificate is not trusted by the OS, the app shows the certificate fingerprint and asks the parent to confirm it (trust on first use).
3. The Admin app makes the Device Key (D5) and sends `POST /api/pair` with the code, the public key, the machine name, the local users (SID, name, restricted flag) and the current policy of the PC (D10).
4. The server answers with the Device ID, the Server Signing Key and the first revision. The Admin app shows the fingerprint and the parent confirms it. Only then the app writes `server_link` and the first revision applies.
5. On "Cancel" the app deletes the Device Key and sends `DELETE /api/pair/<deviceId>` signed with it; the server removes the device. If that call fails, the parent removes the device in the web admin.

The Admin app does the Pairing, not the service, because the Pairing needs a parent at the screen to confirm the fingerprints. The service only reads `server_link`. The Agent Channel and the routes of port 5050 get no message or route for the Pairing.

### D8. Content of a revision and the apply

The policy part of a revision contains:
- `users`: SID, display name, `is_restricted`, and `removed` (true only for a user that the parent removed on the server; step 2 below).
- Per user (by SID): `limits`, `schedule_days`, `schedule_exceptions` (from today on), `break_rules`.
- `app_categories`; the App Rules for all PCs and for this PC (D10).
- `settings`: only the keys of an allowlist in code: `alert_intervals`, `max_daily_requests`, `language_preset`, the `msg_*` keys of `MessageCatalog`, `prompt_response_presets`, `notify_blocked_telegram`, `telegram_notify_sign_in`, `telegram_notify_sign_out`, `telegram_notify_admin_logon`, `telegram_notify_break`, `probe_locks_enforced`.
- `bonus_grants`: the server grants of today and of the day before (id, SID, date, minutes).

The server computes "today" (the date of a Bonus Grant, the first day of `schedule_exceptions`, the default date in the web admin) in the Control Time Zone of the PC, not in the time zone of the container (often UTC). The Control Time Zone stays a local setting of the PC; the PC sends its value at the Pairing and with each usage upload (D14), and the server keeps the last value per device. Without a value the server uses UTC and the web admin shows a warning.

A revision with a settings key outside the allowlist is invalid as a whole (spec: secrets are not in the policy).

The apply runs in one SQLite transaction (`BEGIN IMMEDIATE`):
1. Check `revision > server_link.applied_revision`.
2. Upsert `users` by SID; set `is_restricted`. A user of the revision that does not exist on the PC gets a row, so it is ready for its first sign-in. A local user that the revision does not name keeps its row and gets `is_restricted = 0` only if the server marks it as removed (never by omission).
3. Replace the rows of `limits`, `schedule_days`, `schedule_exceptions`, `break_rules` of the users of the revision; replace `app_categories` and `app_rules`; upsert the allowlisted keys of `app_settings`.
4. For each Bonus Grant: `INSERT OR IGNORE INTO bonus_grants`; if a row went in, add the minutes to `usage.bonus_minutes` of that user and day (create the row with `minutes_used = 0` if needed).
5. Set `server_link.applied_revision`, `applied_at_utc`.

The apply never writes `usage.minutes_used`, `category_usage`, `app_usage`, `app_activity_hourly`, `events`, `screen_captures`, `blocked_starts`, `suspended_processes`, `break_state`, `resume_locks`, `grace_requests`, `session_prompts`, `admin_login_failures` or the non-allowlisted keys. `break_state` stays, so a running break continues after a change of the break rule, as with `BreakEnforcer.ChangeRule` today; the worker calls the same path after the apply.

### D9. Fail closed

Each failure keeps the applied tables: no network, DNS, TLS, an HTTP error, a removed device (HTTP 410), a bad signature, a lower revision, an invalid allowlist, an exception in the apply (rolled back). The worker writes an event for each kind once per hour at most and keeps the last error in `server_link.last_error`. Nothing on the PC expires: a PC that is offline for a month enforces the last revision for a month. The only way back to Local Mode is the unpair in the elevated Admin app (D12).

### D10. App Rules: a device scope on the server

The server keeps each App Rule with an optional device scope: no scope means all PCs, a Device ID means that PC only. At a Pairing the server saves the App Rules of the PC with the scope of that PC, so the folder paths of this PC never reach another PC. A rule that the parent adds in the web admin has no scope unless the parent selects a PC. A file-name rule and a Package Rule fit each PC; a folder rule usually needs a scope. The revision of a PC contains the rules without a scope plus the rules of that PC, so `app_rules` on the PC needs no new column.

*Alternative rejected:* tokens for the paths (`%ProgramFiles%`, a Steam library). Steam and Epic libraries are on any drive, so tokens cannot cover them, and a wrong token gives a wrong category.

### D11. Users and the per-user policy

A user on the server is (Device ID, SID). The display name comes from the PC. The per-user policy is per PC: a child with accounts on two PCs has two sets of limits. One budget across PCs is a non-goal.

### D12. The local web admin is off in Server Mode; the Admin app is read-only; unpair

- **Local web admin off.** In Server Mode `AdminGateAsync` refuses each `/api/admin/*` route, also the login, with 403 and the German text "Dieser PC wird vom Server <Adresse> verwaltet." before any handler runs. `/admin` serves the SPA with the view `managed` (meta tag `pc-admin-view`), which shows only this text and a link to the server. No Admin Session is issued on the PC, so the login and its throttle are not reachable from the child's side at all. `/request`, `/api/request` and the Agent Channel stay. The check reads the mode at each request (the `server_link` read of D1), so the switch needs no restart.
- **Admin app read-only.** The policy editors are read-only with the same text. The Control Time Zone, the Telegram settings, the TOTP setup and the data folder stay editable: they are local settings of the PC, and the TOTP secret is needed again after an unpair.
- **Live actions in Server Mode.** Lock, sign-out and the end of a break come from the server as Server Commands (D18). Capture and prompt stay in Telegram (`/capture`, `/ask`) until the follow-up `server-live-actions`; the web admin of the server does not offer them in this change.
- **Bonus Minutes on the PC.** Bonus Minutes that the parent grants in the Admin app or in Telegram add to `usage.bonus_minutes` as today. The apply never overwrites that column, it only adds server grants (D8). So both kinds add up.
- **Unpair** ("Vom Server trennen" in the Admin app): the app sends a signed `DELETE /api/device` (best effort), deletes the Device Key (`CngKey.Delete`, WinAPI `NCryptDeleteKey`), and deletes the `server_link` row. The policy tables keep the last revision, so the PC continues in Local Mode with the same limits, and the local web admin works again with the existing TOTP secret.

### D13. Telegram in change 1

The bot stays on the PC in this change; the server runs no bot, so `getUpdates` has one consumer per token. In Server Mode the buttons `app_exc` and `app_perm` send `POST /api/device/edits` (signed) with the kind (`schedule_exception` or `schedule_day`), the SID, the date or weekday, the window and the id of the Grace Request. The server checks the kind and the user, applies the edit and makes a revision; the PC applies it through the normal pull. If the call fails, the bot answers "Der Server ist nicht erreichbar. Die Änderung gilt nicht." and writes nothing. The follow-up `server-telegram` moves the bot to the server and must stop the poller on the PC in the same release.

### D14. Usage upload

Day summaries, idempotent: `POST /api/device/usage` with the Control Time Zone of the PC (D8) and one document per (SID, date): `minutes_used`, `bonus_minutes`, Category Usage per category, App Activity per exe and hour, Blocked Starts, Grace Requests (status, kind, time). The server replaces the stored summary of that key. The PC sends today every 5 minutes and each earlier day from `server_link.usage_confirmed_through` until the server confirms it. No `screen_captures` row and no file of `captures/` is ever sent. The exe names and window titles are untrusted text; the web admin shows them as text only (no raw HTML, as ESLint and `AdminSpaSourceTests` already enforce).

### D15. Server admin access

- Setup: at the first start the server writes a one-time Setup Token (160 bits, base32) to stdout, so `docker logs` shows it. `/admin` asks for the token, shows the QR code of a new TOTP secret and saves it after a valid code. `docker exec <container> pcserver reset-admin` writes a new token, deletes the secret and ends all Admin Sessions; it needs shell access to the container host.
- Sign-in, throttle (10 per source, 30 in total per 24 h), 12-hour sessions, the Origin check: the same rules as `admin-access`, with code shared through `ParentalControl.Domain` where it is pure (`Totp`, `LoginThrottle`, `AdminRoutePolicy`). The cookie is Secure because the server is HTTPS only.
- TLS: `PCS_TLS_CERT`/`PCS_TLS_KEY` name a certificate, or the server makes a self-signed ECDSA P-256 certificate at the first start (`/data/keys/tls.pem`, 825 days, renewed 30 days before the end with the same key, so the pin of D4 stays valid). `PCS_TRUSTED_PROXY=<IP or CIDR>` allows plain HTTP from that proxy only and takes the client address from its `X-Forwarded-For`; other sources get no web admin over HTTP.
- Recommended access (decided by the orchestrator): Tailscale on the server host with `tailscale serve` (a certificate that the phone trusts, no port open to the internet). Opening the server to the internet without a VPN is possible but not recommended in the README.

### D16. One web admin build for both hosts

The SPA stays one build. The host writes the meta tag `pc-admin-host` (`pc` or `server`). On `server` the API client adds the selected Device ID to each policy call (`/api/admin/devices/{deviceId}/...` on the server), the app shows a device picker and the device list, it offers the Server Commands per user, and it hides the cards that need data back from the live PC (sessions, capture, prompt). The server API keeps the request and response shapes of the PC routes, so the cards do not change. On `pc` in Server Mode the SPA shows only the view `managed` (D12).

### D17. #41 and stage 4

#41 (`web-admin-on-the-lan`) stays open and parked: the user accepts the limited access in Local Mode (2026-11-30), and the Policy Server is the preferred way to reach the web admin from the phone. If a household wants LAN access without a server later, #41 continues from its D1 (which needs an update for the Agent Channel anyway). Stage 4 (AI classification) runs on the server in the follow-up `server-app-classification`.

### D18. Server Commands

The server web admin can send three commands for a user of a device: `lock` (with the parent's countdown of 5 to 60 seconds and an optional message, as the local `POST /api/admin/lock-session`), `sign_out` (as the local `POST /api/admin/force-logoff`, which resumes the Suspended Apps of the session first), and `end_break` (as the local `POST /api/admin/breaks/{userId}/end`). Bonus Minutes are not a command: the server makes a Bonus Grant and a new revision at once (D8), so a grant also reaches the PC in seconds, and it still applies when the PC comes back after a time offline.

- **Delivery.** The poll answer (D4) carries the waiting commands. The server answers an open poll at once when the parent sends a command, so it reaches the PC in about 1 to 3 seconds while the PC is connected.
- **Format.** A command is a JSON document with `commandId` (128 random bits), `deviceId`, `kind`, `sid`, the parameters, and `notAfter` in server time (2 minutes after the parent sent it), with a detached signature of the Server Signing Key as in D6.
- **Checks on the PC.** Before the first server answer after a start, the PC has no server time and refuses each command (`NoServerTime`); the worker records the `Date` of a poll answer before it checks the commands in it. The PC also refuses a command whose `notAfter` is more than 10 minutes after the server time (`ExpiryTooFar`), so the 7-day retention of the seen ids is always enough. The PC runs a command only if the signature is valid, the Device ID is its own, the kind is one of the three, `notAfter` is not past in the request time of D5 (server time plus monotonic ticks, never the system clock), and the id is not in `server_commands`. It writes the id before it runs the command, so a replay or a second delivery never runs it again. It keeps the ids for 7 days; an older command is past `notAfter` anyway.
- **Same paths as the local actions.** The PC runs a command through the same code as the local route, so the existing rules apply: the Lock Deferral and "Delayed lock of the parent" for `lock`, the resume before a Forced Logoff for `sign_out`, and the 409 rule ("no Break runs") for `end_break`. A limit, a break or a schedule end still never closes a program. `sign_out` ends the session of the child as the local Force Logoff does today, which is an explicit action of the parent.
- **Result.** The PC sends `POST /api/device/commands/{id}/result` with `done`, `not_signed_in` (the user has no session), `no_break` or `failed` and a short reason. The web admin shows each command as waiting, delivered, done, failed or expired. The server does not deliver a command after `notAfter`; it shows it as expired. A command never waits for a PC that is offline longer than 2 minutes, so a lock does not fire hours later.
- **Session choice.** A command names a user, not a WTS session id, because the server has no live session view in this change. The PC applies it to each active session of that user.

*Alternatives rejected:* commands without an expiry (a lock would fire when the PC comes online hours later); a command channel separate from the poll (a second connection with no gain); commands as part of a revision (a revision is the state of the policy, not an action, and it never expires).

### Wire formats (fixed by the Domain code, PR #88)

- JSON property names are camelCase. Each user carries one `limit` and one `breakRule` object.
- Signatures are ECDSA P-256 with SHA-256 in the IEEE P1363 form (64 bytes), base64url in headers.
- A Device ID has 1 to 64 characters of `[A-Za-z0-9_-]`. A command id is 16 random bytes in base64url.
- A lock countdown outside 5 to 60 seconds makes the command invalid; the PC does not clamp it.

### Notes from the build (PR #89)

The PC side of tasks 6.1–6.3, 7.1 and 13.3 fixed these points. The orchestrator accepted them.

- **Server time (D5).** The PC takes the `Date` of each answer with a status below 500, also of a refusal (401). Each such answer passed the TLS check (the OS trust or the pin), so the `Date` comes from the server. A PC that starts with a wrong clock is refused one time and then signs with the server time. A 5xx can come from a proxy, so its `Date` is not used.
- **App Rules (D8, step 3).** The apply matches the App Rules by (match type, pattern without letter case). An unchanged rule keeps its row and its id, because the daily warning keys use the id (`rule:{id}`).
- **App Categories (D8, step 3).** The apply writes one row for each App Category. A category that the revision does not name gets no limit. So the seed at the next start does not add a default limit again.
- **Value check (D8, D9).** One bad value refuses the whole revision (`PolicyContentValidator`). Examples are a time that is not "HH:mm", minutes out of range, an unknown category, or an App Rule that `AppRule.Validate` refuses. A Bonus Grant for a SID that has no user row is skipped and logged.
- **Retention.** The PC deletes the `bonus_grants` rows after the retention of the usage rows, and the ids of `server_commands` after 7 days. Both use the server time, not the clock of the PC. A clock that the child moves forward thus cannot delete the id of a grant, which would apply it again.
- **Command results.** `server_commands` has one more column, `result_detail`, for the short reason of a result.
- **Refused revisions and commands (D4, D18).** The PC runs the commands of a poll answer also if it refuses the revision of the answer. While the server sends a revision that the PC refuses, the wait before the next poll is at most 30 seconds (`ServerSyncRetry`). So a command with its expiry of 2 minutes still arrives. A connection failure keeps the wait of 5 seconds to 5 minutes.
- **Follow-up.** A Bonus Grant of the server does not show the child message `msg_bonus_granted`, which the local grant of the web admin shows.

### Notes from the build (Pairing, unpair, Telegram, usage)

The PC side of tasks 5.2, 7.2, 7.3, 8.1 and 9.1 fixed these points.

- **Shared code (D5, D7, D12).** `ServerDeviceClient` and `DeviceKeyStore` are in `ParentalControl.Core` (namespace `ParentalControl.Core.ServerSync`), so the Admin app signs the cancel and the unpair with the same client as the service. The Admin app does not reference the service. `ServerPairing` holds the steps of the Pairing and the unpair; the dialog holds only the UI state.
- **Device Key (D5).** The DACL `D:P(A;;GA;;;SY)(A;;GA;;;BA)` is a creation parameter (`Security Descr` with `DACL_SECURITY_INFORMATION`), so the key file never has the default DACL. A leftover key of a Pairing that did not end is deleted before a new Pairing, but only in Local Mode.
- **TLS confirmation (D7, step 2).** The probe is a TLS handshake only; the Pairing Code goes only over a connection that passed the OS trust or the confirmed pin. The Admin app shows the fingerprint of the certificate in the format of `KeyFingerprint` (first 20 bytes of SHA-256 of the SPKI, 4 groups of 8 base32 characters). The server web admin must show the fingerprint of its TLS certificate in the same format. `tls_pin` stays the full SHA-256 of the SPKI.
- **The first policy (D7, step 3).** `PolicyContentReader` maps the local tables to `PolicyContent` (the inverse of the apply): all users, the exceptions from today on, one entry for each App Category, the allowlisted keys that have a row, no Bonus Grants. The Admin app checks it with `PolicyContentValidator` before the send, because the server sends it back as the first revision.
- **Confirmation (D7, step 4).** `PolicyRevisionCheck` (applied revision 0) runs first. Then `PolicyContentComparer` compares the policy of the first revision with the policy that the PC sent (without the order of the lists, the letter case of SIDs and patterns, the display names and the Bonus Grants); a difference stops the Pairing, so a server error never changes the enforcement at the Pairing. Then the read of the mode, `ServerLinkRepository.Save` and `PolicyRevisionStore.Apply` (which needs the row) have one cleanup: after a failure the row of this Pairing goes, the signed cancel goes to the server and the key goes. If the sync worker applied the same revision first, the Pairing is complete. A timeout, a broken connection, a 5xx or an answer that is not valid after the send tells the parent to remove the PC in the server web admin if it is listed there.
- **Mode reads in the Admin app and the bot.** The Telegram approval and the user list of the dashboard read `server_link` at each use, not the copy of the 30-second read, so an approval right after a Pairing goes to the server. In Server Mode the dashboard does not write `users`.
- **Telegram (D13).** A 200 answer with `accepted = false` and a 4xx other than 401, 408, 410 and 429 are a refusal ("Der Server hat die Änderung abgelehnt. Die Änderung gilt nicht."). No connection, a network error, the timeout of 10 seconds and the other statuses give "Der Server ist nicht erreichbar. Die Änderung gilt nicht.". In both cases the Grace Request stays open, so the parent can approve again.
- **Usage upload (D14).** Each upload sends today; the PC saves the confirmed day as at most yesterday, so the day before goes one more time after midnight with all its minutes. The range never starts before the retention of the usage rows, and a request has at most 10 days. "Today" comes from the server time in the Control Time Zone when the PC has it.

## New tables and columns

On the PC (`data.db`, created with `CREATE TABLE IF NOT EXISTS` as the other tables):

- `server_link` (at most one row): `id INTEGER PRIMARY KEY CHECK (id = 1)`, `server_url TEXT`, `device_id TEXT`, `server_key BLOB` (SubjectPublicKeyInfo), `tls_pin BLOB NULL` (SHA-256 of the SPKI, only for a certificate that the OS does not trust), `applied_revision INTEGER`, `applied_at_utc TEXT`, `last_contact_utc TEXT`, `last_error TEXT`, `usage_confirmed_through TEXT`, `removed_by_server INTEGER DEFAULT 0`, `paired_at_utc TEXT`.
- `bonus_grants`: `grant_id TEXT PRIMARY KEY`, `user_id INTEGER`, `date TEXT`, `minutes INTEGER`, `applied_at_utc TEXT`.
- `server_commands`: `command_id TEXT PRIMARY KEY`, `kind TEXT`, `user_sid TEXT`, `received_at_utc TEXT`, `result TEXT`, `result_sent INTEGER DEFAULT 0`.

On the server (`/data/server.db`): `devices` (with `control_time_zone`), `device_users`, `policy_users`, `limits`, `schedule_days`, `schedule_exceptions`, `break_rules`, `app_categories`, `app_rules` (with `device_scope`), `settings`, `bonus_grants`, `revisions` (device, number, document, signature), `commands` (id, device, kind, SID, parameters, created, not_after, state, result), `pairing_codes`, `seen_nonces`, `usage_days`, `admin` (TOTP data), `admin_login_failures`, `audit_log`. The exact columns follow the PC tables; the server has a schema version (`PRAGMA user_version`) from the start.

### Notes from the build (PR #90)

The server foundation (tasks 2 and 3) adds these details to D15 and to the table list:

- **TLS key file.** The self-signed certificate is in `/data/keys/tls.pem` and its key is in `/data/keys/tls-key.pem` (mode 0600). A renewal reads the key file, so the pin of D4 stays valid. A given certificate (`PCS_TLS_CERT`/`PCS_TLS_KEY`) is never renewed; the server reads its files again each hour when their time changes, and keeps the current certificate if the new files are not valid.
- **`pairing_failures`.** One more table on the server: one row per wrong Pairing Code, for the limit of 20 per hour from all sources. A wrong code has no row in `pairing_codes`, so the count needs its own table.
- **Setup Token at each start.** The server keeps only the SHA-256 of the newest Setup Token. Each start without a TOTP secret writes a new token and the old one stops. A token that expires while the server runs needs a restart or `pcserver reset-admin`.
- **Setup routes.** `POST /api/setup/start` and `POST /api/setup/complete` are outside `/api/admin`, because `AdminRoutePolicy` needs an Admin Session for each route below `/api/admin/` except the login and the logout. They get the same Origin check as the login.
- **Cookie.** The Admin Session cookie is `__Host-pcs_admin_session` (Secure, HttpOnly, SameSite=Strict, path `/`).
- **Sessions in memory.** The Admin Sessions are in memory only, as on the PC: a restart of the container signs the parent out. The TOTP secret, the replay guard, the session epoch and the failed logins are in `server.db`, so `pcserver reset-admin` (another process) ends all sessions through the epoch.
- **Trusted proxy.** `PCS_TRUSTED_PROXY` with the prefix /0 stops the start; an IPv4 prefix shorter than /16 writes a warning. The compose example publishes port 8080 only on `127.0.0.1`.

### Notes from the build (server routes)

Tasks 4.1–4.5, 5.1, 9.2 (server side) and 13.2 fixed these points. The schema needed no step 2.

- **The device gate (D5).** `DeviceAuthFilter` parses the header, finds the device (401 if unknown, 410 if removed), reads the body into memory (at most 4 MB, else 413), and checks the signature over `IHttpRequestFeature.RawTarget` with `DeviceRequestVerifier` and the nonces in `seen_nonces`. Each refusal is 401 with an `error` code (`unsigned`, `unknownDevice`, `signature`, `time`, `replayed`). Minimal APIs bind the handler parameters before an endpoint filter runs, so a signed handler never binds the body: it reads the bytes from `HttpContext.Items` and parses them with `PolicyJson`. The TestServer has no raw target, so the test fixture sets it; the production code has no fallback to the decoded path.
- **`Date` on each answer (D5).** A middleware at the start of the pipeline sets `Date` from the `TimeProvider` of the server, also on a refusal. Kestrel sets the same value; the TestServer sets none.
- **Contact and confirmation (D7, task 5.4).** Each valid signed request sets `devices.last_contact_utc`. The first signed request other than `DELETE /api/pair/{deviceId}` sets `confirmed = 1`, because the PC writes `server_link` only after the fingerprint confirmation. The poll saves its `after` value, clamped to 0 to the newest revision of the device, as `devices.applied_revision`; so a device value never makes the next number overflow. The device list shows it with the newest revision and `revisionBehind`: true if a revision above the applied one is older than 2 minutes (the PC is offline or refused it). Known limit: after a restore of an older backup of `/data`, a PC with a higher applied revision refuses the new revisions until the numbers pass it; pair it again.
- **Pairing Codes (D7).** A wrong code cannot name the code that it tried to guess. So each wrong, expired or used code adds one row to `pairing_failures` and one wrong try to each open code; a code with 5 wrong tries is refused, also when it is correct. The limit of 20 failures per hour from all sources is checked before the code, so a correct code also gets 429 while it applies. A refusal commits its rows. The status codes: 403 for each refused code, 429 for the limit, 400 for a body or a policy that is not valid (the code stays valid). A Device ID is 16 random bytes as Base64url (22 characters).
- **The first policy (spec "The first policy comes from the PC").** The per-user policy comes from `policy.users`; `users` of the request fills `device_users` only. The App Rules of the PC get the scope of that PC. The App Categories and the settings of the PC are taken only if the server has no App Categories yet. Revision 1 is built in the same transaction.
- **The revision builder (D6, D8, D10).** One builder makes each revision: the users by SID, the categories in enum order (each category, a missing one without a limit), the rules by id, the settings by key, the exceptions from today and the Bonus Grants of today and yesterday in the Control Time Zone. A rule of the device replaces a rule for all devices with the same match type and pattern (without letter case): the unique index allows both, and the PC refuses a revision with the same rule two times. The builder checks the full policy with `PolicyContentValidator` and a stand-in for the protected programs of a PC (`C:\Windows`, `C:\Program Files\ParentalControl`, the WebView2 runtime). If the check fails, the change rolls back and the admin route answers 400. Known limit: the stand-in knows only the default folders, so a PC with other folders (another Windows drive, another install folder) can still refuse a revision with a block on one of its own protected folders. The device list then shows `revisionBehind` (below). The number is one above the newest stored revision (checked arithmetic). The server keeps the newest 20 revisions per device.
- **Scope of a change.** App Categories, settings and a rule without a scope give each device that is not removed a revision; a per-user change, a rule of one device, a Bonus Grant and a Device Policy Edit give only that device one. A per-device write to a removed device answers 410. A global write works from the path of each device.
- **Long poll (D4).** The poll takes the in-process signal of its device before it reads the database, so a change that commits after the read still ends the wait. Each change wakes the signal after its commit. The hold uses the `TimeProvider` and ends at the disconnect of the client, the stop of the server, or a newer poll of the same device: the newest poll wins (a `CancellationTokenSource` per device in `DeviceSignals`), so a poll that the PC gave up cannot take commands. Only a newer revision or a waiting command ends the hold early; the answer marks the waiting commands delivered. Each answer also carries the delivered commands without a result that are not expired, and at the end of the hold such commands give a 200 instead of 204. So a lost answer is sent again at most once per hold, without a loop of answers; the PC records each id before it runs a command and refuses a second delivery.
- **Server Commands (D18).** A lock without `seconds` gets 15 (as the PC route); a value outside 5 to 60 gives 400, and the server never signs it. The result `done` sets the state `done`; `not_signed_in`, `no_break` and `failed` set the state `failed`, with the result and its detail stored. A result is accepted only from the device of the command (404 else); a second result answers 200 and keeps the first. A waiting command past its expiry becomes `expired` when a poll or the command list reads it. The removal of a device sets its waiting commands to `expired`. `POST /api/admin/devices/{id}/breaks/{userId}/end` sends `end_break` and answers 202 with `{ended: false, queued: true, commandId, state}`, because the server does not know if a Break runs.
- **Usage summaries (D14).** The server checks each upload: no null item, at most 400 days, 32 categories, 5000 App Activity rows, 1000 Blocked Starts and 1000 Grace Requests per day, names up to 260 and paths up to 1024 characters, minutes in range (else 400). A read skips null items. A usage upload writes no audit entry: the audit log has the changes of the parent, the Pairing and the removal. The server stores each summary (any SID of the signed device) and replaces it per device, SID and date. `confirmedThrough` is the latest date of the upload, not today: today could confirm a day that the PC did not send. An empty upload confirms today in the Control Time Zone. The admin route returns each summary as nested JSON, so each exe name, path and file name is a JSON string.
- **Control Time Zone (D8).** An unknown zone ID counts as no value: UTC and the warning `timeZoneWarning` in the device list. The runtime image resolves Windows IDs through ICU ("W. Europe Standard Time" checked in the container).
- **Device Policy Edits (D13).** A refused edit answers 200 with `accepted: false`: another kind, a shape that does not fit the kind, a user that is not on the device or is removed, a date before today in the Control Time Zone, minutes outside 0 to 1440 or a time that is not "HH:mm". Bad JSON answers 400.
- **Parity of the admin routes (D16).** The routes take the PC bodies and give the PC shapes. The values that need the live PC are empty or zero: `sessions` and `requests` of the dashboard, `continuousUseMinutes` and `breakEndsAt`, `telegramConfigured` and `probeWouldLockEvents`. The dashboard, the blocked starts and the usage of the categories come from the day summaries. The settings keep the stored forms of the PC (`"true"`/`"false"` for `telegram_notify_*`, `"1"`/`"0"` for `notify_blocked_telegram` and `probe_locks_enforced`). The App Rule list adds `deviceScope` (null for all devices), and `deviceScope: true` in the body of a new rule limits it to the device of the path. The texts for the parent are German (`ServerTexts`); a refusal of a Domain check (`AppRule.Validate`, `PolicyContentValidator`) has a German lead and the English detail of the Domain.
- **Body size.** Kestrel has a global request body limit of 4 MB. The Pairing and the signed routes read the body in chunks and stop at 4 MB (413), also for a chunked body without a length.
- **Pairing input.** The check of `POST /api/pair` refuses a null item in each list (users, day schedules, schedule exceptions, App Rules, App Categories, Bonus Grants), as `PolicyRevisionCheck` does; another value error gives 400 too.
- **Retention.** `RetentionService` runs at the start and each hour: Server Commands 30 days after the send, day summaries and Bonus Grants after 400 days, schedule exceptions 30 days after their day, old nonces, wrong Pairing Codes and expired codes.
- **Bonus Grant ids.** A grant id is 128 random bits (Base64url), so it is unique across servers: the PC keeps its `bonus_grants` rows after an unpair and a Pairing with another server.
- **Web admin build.** The npm build is one MSBuild project (`web/admin/AdminSpa.proj`), which the service and the server call through `web/admin/AdminSpa.targets` with the same global properties, so a parallel solution build runs npm one time. The server copies `dist` after that build, and only if `node_modules` exists does it wait for it; so the Linux CI and the Docker build run no npm. Before, the server copied `dist` while the npm build of the service emptied it (MSB3030).
- **TLS fingerprint.** "PC hinzufügen" shows the fingerprint of the certificate of the server itself. Behind a TLS proxy the PC sees the certificate of the proxy, which the OS usually trusts, so the Admin app asks for no fingerprint then.

### Notes from the build (web admin)

Tasks 10.1, 10.2, 10.3 and 13.4, and the web admin part of 9.2, fixed these points.

- **One client, a base path per host (D16).** `createApi(base)` in `web/admin/src/api/client.ts` makes the client: `/api/admin` on the PC, `/api/admin/devices/{deviceId}` on the server. The cards get it from `ApiProvider` (`useApi`, `useHost`); without a provider they use the client of the PC. The server page puts each device in its own provider with the Device ID as the key, so a change of the device starts the cards again and drops the answers of the previous device. The login and the logout stay below `/api/admin` on both hosts. The routes that only the server has (devices, Pairing Codes, commands, usage) are in `api/server.ts`.
- **Hidden cards on the server.** The server page has no live sessions, no capture, no prompt (D16), and also no Grace Requests and no update button: the server has no `resolve-request` route and no `update/*` route, and its dashboard sends no requests. A Vitest test checks that the page calls none of these routes. The Bonus buttons of the live sessions move to the card "Benutzer des PCs".
- **Users and Server Commands (D18, task 13.4).** The card "Benutzer des PCs" lists the users of the device list that are not removed. "Sperren" and "Abmelden" are there for each user (the PC route also locks an admin session); "Pause beenden" and +15/+30 Min. only for a Restricted User. "Pause beenden" calls the route with the PC shape (`breaks/{userId}/end`), which answers 202 `{queued: true}`; the page then says that the command is sent, not that the Break ended. The lock dialog takes a whole number from 5 to 60 (default 15; the PC dialog has a select with 5, 15, 30 and 60) and an optional message of at most 500 characters (`CommandService.MaxMessageLength`); an empty message is not in the body. The command list shows the 50 newest commands of the device, with the countdown from `parameters.lockSeconds` and the result detail of the PC as text. It reloads every 2 seconds while a command is waiting or delivered and its `notAfter` plus 10 seconds is not past in the clock of the browser; a failed load does not stop the reload. The server sets "expired" when it reads the list, for a waiting command and also for a delivered command without a result (review of PR #95: before, such a command stayed "delivered" and the page reloaded for ever). A result that arrives after the expiry is still stored, because the PC ran the command before its expiry.
- **The other cards on the server.** The Break card shows "An" or "Aus", because the server has no Continuous Use. The settings dialog says that the settings apply to each PC and that each PC keeps its own Telegram bot, and it does not show the "would lock" count. The categories card says that the limits and the rules without a scope apply to each PC; a new App Rule has the option "nur für diesen PC" (`deviceScope: true`), and a rule with a scope has a badge. The scope of a rule stays as created.
- **Device list and picker (D7, spec "Device list").** The list reloads every 30 seconds. A device without a contact shows "noch nie"; `confirmed: false` shows "nicht bestätigt" (the visible half of task 5.4). The picker has only the devices that are not removed, because a write to a removed device answers 410; the first one is selected at the start. Two devices with the same name get the first 8 characters of the Device ID in the list, the picker, the section title and the removal dialog. This answers the open question about the picker.
- **"PC hinzufügen" (D7).** The dialog makes one code when it opens (a ref stops a second code when React runs the effect two times in development). The countdown compares `expiresAt` with the clock of the browser; a wrong clock of the phone changes only the shown rest, the server keeps its 10 minutes. After the expiry or an error the dialog offers a new code, and its close reloads the device list. The texts use the words of the Admin app ("Pairing-Code", "Fingerabdruck des Server-Signaturschlüssels", "Fingerabdruck des Zertifikats") and say to compare the TLS fingerprint only if the Admin app shows it (not behind a proxy with a trusted certificate).
- **Usage summaries (D14, task 9.2).** The card asks for the last 7 days of the browser date by default and refuses a range of 92 days or more before the request, as the server does. It shows each day per user as text: minutes, bonus, categories, the minutes per process (the sum of its hours), the blocked programs with the path, and the Grace Requests (kind and status; the summary has no free text). A Vitest test shows a process name, a file name and a path with markup as text.
- **The view `managed` (D12, task 10.2).** A new placeholder `__PC_SERVER_URL__` (meta tag `pc-server-url`) carries the server address. The PC writes it HTML-attribute-encoded and only for the view `managed`; each other view and the server write an empty value. The page links the address only if it is an `http` or `https` URL, because React does not block a `javascript:` address. The link goes to the address itself; the server redirects `/` to `/admin`. `managedText` in `de.ts` is a copy of `ServerModeTexts.Managed`, and `AdminSpaSourceTests` checks the copy.
- **One API test set (task 10.3).** `tests/shared/AdminApiParity` holds the cases (`admin-api-cases.json`) and the comparer (`AdminApiParity.cs`). Both test projects link the comparer and copy the cases to their output. The server runs them in `AdminApiParityTests` (TestServer), the PC in `AdminApiParityChecks` (the web server in process, Local Mode, a new sign-in) on test VM 102. The two runs are on different machines, so the file holds the expected shapes: the check compares the status, the keys and the JSON kinds, and a null fits each kind. A key that only one host sends is an error, except `deviceScope` of the App Rule list. Values are checked only where the case names them (`capture` and `expect`: numbers, booleans, dates and category names), because the error texts of the PC are English or Indonesian and those of the server German. An empty or null body never fits a shape. The dates come from each host (`{today}`, `{tomorrow}` in its Control Time Zone). The set has 40 cases; after the review of PR #95 it also covers the dashboard (day and week), the grant, the blocked starts (with a date, without a date, a bad date) and the end of a Break. Documented host differences (`hostDifference` in the case): `deviceScope` of the App Rule list; `grantId` and `date` in the answer of the server grant (a Bonus Grant, D8); and the end of a Break, which is 200 or 409 on the PC and 202 `queued` on the server (D18), with a shape per status. The lists of the live PC (sessions, Grace Requests) and `usageToday` of the categories are empty on both hosts in the runs, so their item shapes are not compared. The page checks of `pc-server-url` fail if the build has no web admin (503); `scripts/vm-test.sh` and CI build it first.
- **Contract of the server routes.** `WebAdminContractTests` checks the keys of the answers that only the server host reads (device list, Pairing Code, command, end of a Break, usage range) against the types in `web/admin/src/api/types.ts`. It found one difference in the first draft of the page: the lock countdown is `parameters.lockSeconds`, not `seconds`.

## WinAPI calls

- `NCryptCreatePersistedKey`, `NCryptFinalizeKey`, `NCryptSetProperty` (`Security Descr`), `NCryptOpenKey`, `NCryptSignHash`, `NCryptDeleteKey`, through `CngKey` and `ECDsaCng`.
- No other new WinAPI call. The TLS check uses `SslStream` through `HttpClient`.

## Risks / Trade-offs

- [The server is down for days] → The PC enforces the last revision (D9); the parent can still use the local live actions and Telegram (bonus, lock). Server Commands expire and the web admin shows them as expired. The device list shows the last contact.
- [A lock from the server arrives after the child signed out] → The PC answers `not_signed_in`; the command does not wait for the next sign-in.
- [The child resets the PC clock to break the signatures] → The requests fail, which is fail closed; the time offset to the server (D5) limits the effect after the first contact.
- [The Admin app and the sync worker write at the same time] → In Server Mode the Admin app writes no policy table; both use SQLite transactions with WAL as today.
- [A Pairing Code leaks] → One use, 10 minutes, the fingerprint check at the Admin app, and a Pairing needs the elevated Admin app on the PC.
- [The server key leaks (a backup of `/data`)] → An attacker can sign a looser policy, but only with a higher revision and only if they also reach the PC through a host it trusts. Recovery: unpair and pair again with a new server key. The README says to protect the backup of `/data`.
- [Two parents edit at the same time] → Last write wins per row; each change makes a new revision. The audit log shows who changed what.
- [A large Package Rule set or many App Activity rows] → A revision is a few tens of KB; the usage upload sends one document per day and user.
- [The server image has a vulnerability] → A non-root user, a small runtime image, and the CI build on each `server-v*` tag; no access to the internet is needed except for the follow-up AI.

## Migration Plan

1. Release the server image and a PC release with Server Mode. PCs stay in Local Mode until the parent pairs.
2. Pair one PC: the first revision is the policy of the PC (spec: the first policy comes from the PC), so the enforcement does not change at the switch.
3. Rollback: unpair in the Admin app. The PC keeps the last policy in Local Mode. An older PC release without Server Mode ignores `server_link` and `bonus_grants`.

Not on the child's PC during the shadow week (until about 2026-12-06), and not while Time Boss is the enforcer for the child.

## Open Questions

- The exact design of the device picker and the device list in the web admin. It does not change the specs or the tasks. (Answered by the build: see "Notes from the build (web admin)".)
