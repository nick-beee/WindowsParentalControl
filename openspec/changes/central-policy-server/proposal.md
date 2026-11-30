# Proposal

## Why

The policy (limits, schedules, categories, App Rules, breaks) lives only in the SQLite file on the child's PC. The parent can change it only at that PC or through the web admin on port 5050, which other devices reach only on the LAN and only over plain HTTP (#41). The parent wants one place that holds the settings and the web admin. It can be on the controlled PC itself, or in Docker on the home server or on a remote host. The second way is preferred, because only it is reachable from the phone at any time. The PC must keep the hard rule and keep its limits also when that server is down.

## What Changes

- **One web admin, two hosts.** The same German web admin and the same Admin API run either in the service on the controlled PC (Local Mode, as today) or on a separate Policy Server (Server Mode). Local Mode needs nothing new, but its access stays limited to the PC (and the LAN only if the parent opens it). Server Mode is the preferred mode, and the docs recommend it.
- A new **Policy Server**: one Docker container (ASP.NET Core, .NET 10, SQLite on a volume) that holds the policy of one or more PCs, serves the German web admin over HTTPS, and signs each Policy Revision. It runs on the LAN (recommended: an LXC with Docker on pve2) or on a remote host, and the parent reaches it over Tailscale or a TLS proxy.
- A new **Server Mode** of the Windows service. After a Pairing in the elevated Parental Control Admin app, the service opens an outbound HTTPS connection to the server, pulls signed Policy Revisions, writes them into the local tables in one transaction, and keeps enforcing from these tables. The PC opens no new inbound port.
- **Local Mode** stays the default and keeps today's behaviour: the service holds the policy and serves the web admin itself. A PC that never paired does not change.
- **Fail closed**: a missing server, a TLS error, a bad signature or an older revision never relaxes a limit. The PC keeps the last applied policy.
- In Server Mode the **local web admin of the PC is off**: `/admin` shows only a German text with the server address, and each admin route, also the login, is refused. The child request page and the Agent Channel stay. The Admin app shows the policy read-only; its local settings (Telegram, Control Time Zone, TOTP, data folder) stay editable. Live actions come from the server (Server Commands) or from Telegram.
- **Server Commands** from the server web admin: lock the session of a user (with the countdown of the parent's lock), sign out a user, and end a running break. They use the same open connection, so they reach the PC in a few seconds. Each command is signed, runs one time only, and expires 2 minutes after the parent sends it. The web admin shows whether it was delivered, done, failed or expired.
- Bonus Minutes from the server come as **Bonus Grants** with a server id, so each grant applies one time.
- The PC uploads day summaries of usage (Category Usage, daily minutes, App Activity, Blocked Starts, Grace Requests). It never uploads screen captures.
- A Telegram approval of a schedule change on the PC goes to the server as a **Device Policy Edit**, so the server stays the one source of the policy.
- New ADR 0015 (central Policy Server, enforcement stays on the PC). New GLOSSARY terms.
- #41 (web admin on the LAN, HTTPS on port 5051) is parked: the limited access in Local Mode is accepted, and the Policy Server is the way to reach the web admin from other devices.

## Out of scope

Each item is a named follow-up change:

- `server-live-actions`: capture, prompt and the live session view from the server web admin. These need data back from the PC (images, answers, the live state).
- `server-telegram`: the Telegram bot moves to the server (one bot for all PCs; Grace Requests go through the server).
- `server-app-classification`: stage 4, the AI category of a new program on the server (OpenAI API).

Also out of scope: one time budget for a child across several PCs (each PC keeps its own per-user limits), a public CA certificate made by the server, push from the server to the PC over an inbound port, and the install of the server on the child's PC during the shadow week.

## Capabilities

### New Capabilities

- `policy-server`: the server: install as a container, HTTPS, admin sign-in, Pairing Codes, device authentication, Policy Revisions, Server Commands, Device Policy Edits, usage summaries, the device list.
- `server-mode`: the PC side: Local Mode and Server Mode, Pairing in the Admin app, the Device Key, the pull and the apply of Policy Revisions, Server Commands, fail closed, the local web admin off and the Admin app read-only in Server Mode, Bonus Grants, the usage upload, unpair.

### Modified Capabilities

Each change below only adds the Server Mode case; Local Mode keeps the requirement as it is.

- `app-categories`: "Parent edits categories and rules in the web admin": in Server Mode the web admin of the Policy Server does this; the local web admin is off.
- `blocked-programs`: "Parent manages blocks through the admin API": the same.
- `usage-breaks`: "Admin API for Breaks" and "Admin page for Breaks": in Server Mode the Policy Server offers them; the end of a running Break is a Server Command; the local routes are off.

The other editors of the policy (the daily limits and schedules, the settings and texts, the restricted flag in the Admin app, and the Telegram schedule-change buttons) have no requirement in `openspec/specs/` yet; `server-mode` covers them.

## Impact

- New project `src/ParentalControl.Server` (net10.0, Linux container) that uses `ParentalControl.Domain`. New `Dockerfile`, a compose example, and a CI job that builds the image and pushes it to GHCR on a `server-v*` tag.
- `src/ParentalControl.Service`: a new sync worker, the apply of a revision, the Server Commands, the usage upload, the local web admin off in Server Mode.
- `src/ParentalControl.Core/Data`: new tables `server_link` and `bonus_grants`, and a policy allowlist for `app_settings`. The PC gets only the App Rules for all PCs and for itself, so `app_rules` gets no new column (design D10).
- `src/ParentalControl.Admin`: the Pairing dialog, the server status, read-only editors in Server Mode, unpair.
- `web/admin`: one build for both hosts; the server host shows a device picker and hides the cards that need data back from the live PC; the PC host in Server Mode shows only the server text. One API test set runs against both hosts.
- Telegram: the schedule-change buttons on the PC send a Device Policy Edit in Server Mode.
- Docs: ADR 0015, GLOSSARY, README (install of the server), ROADMAP (stage 4 split), CLAUDE.md (next ADR number).
