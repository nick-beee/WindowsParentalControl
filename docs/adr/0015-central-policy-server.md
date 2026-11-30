# 15. A Central Policy Server; the Enforcement Stays on the PC

## Status
Proposed (change `central-policy-server`). The user asked for the server on 2026-11-29. The details were decided by the orchestrator under the user's delegation; the user approves the proposal before any build.

## Context
The policy lives only in `data.db` on the child's PC. The parent changes it at that PC, or in the web admin on port 5050, which other devices reach only on the LAN over plain HTTP (#41). The parent wants one place for the settings and the web admin that runs in Docker on the home server or on a remote host, and that the phone reaches at any time. The PC must keep the hard rule and keep its limits when that server is down. The child can pull the network cable, change the clock of the PC and run programs on the LAN.

## Decision
1. **One web admin, two hosts.** The same web admin and Admin API run in the service on the controlled PC (Local Mode, today's behaviour, access limited to the PC) or on a separate Policy Server (Server Mode, the preferred mode). A PC is in Local Mode until a Pairing in the elevated Admin app. Only the elevated Admin app pairs and unpairs. In Server Mode the local web admin is off, and the Admin app is read-only for the policy.
2. **The PC enforces; the server holds the policy.** The service pulls Policy Revisions over an outbound HTTPS connection (long polling) and writes them into the existing local policy tables in one transaction. The enforcement keeps its local reads. The PC opens no inbound port.
3. **Signed, ordered revisions.** The server signs each revision with its Server Signing Key (ECDSA P-256). The PC pins the key at the Pairing, checks the signature over the received bytes, the Device ID, and that the revision number is higher than the applied one. The order never uses a time.
4. **Device Key.** Each request of the PC carries an ECDSA P-256 signature of a non-exportable CNG machine key that only SYSTEM and Administrators can use, with a time and a nonce.
5. **Fail closed.** A missing server, a TLS error, a bad signature, an older revision or a removed device keep the last applied policy. Nothing expires. Only the unpair returns the PC to Local Mode.
6. **Only policy goes down.** The sync writes an allowlist of policy data. It never writes usage, runtime state, secrets or local settings (Control Time Zone, Telegram, TOTP, data folder). Server bonus comes as Bonus Grants with server ids that apply one time.
7. **One container.** ASP.NET Core on .NET 10 with SQLite on one volume, sharing `ParentalControl.Domain`, HTTPS only, its own TOTP admin sign-in set up with a one-time Setup Token from the container log. Recommended: an LXC with Docker on pve2, reached over Tailscale.
8. **App Rules have a device scope on the server**, so the folder paths of one PC never reach another PC.
9. **Server Commands on the same connection.** The parent can lock, sign out and end a break from the server web admin. The poll carries the command, so it arrives in seconds. Each command is signed, runs one time (seen ids), and expires 2 minutes after the send in server time, so a lock never fires hours later. The PC runs it through the code of the local action. Bonus Minutes are a Bonus Grant in a new revision, not a command.

### Rejected alternatives
- **The server as the only mode**: the limits would depend on the network, and a PC without a server would not work.
- **An inbound port on the PC** for pushes from the server: a new surface for the child and a firewall rule (#41 showed the cost).
- **Reads from the server at each tick** instead of a local copy: the limits would depend on the network.
- **Mutual TLS** for the device: it breaks behind Tailscale serve and most TLS proxies. A request signature works through each proxy.
- **TLS only, without signed revisions**: a TLS proxy or a self-signed certificate would then be the only protection of the policy, and a replay of an older policy would not be detected.
- **Tokens for local paths** in App Rules: game libraries are on any drive.
- **Node.js or PostgreSQL on the server**: two copies of the policy logic, or a second container for a few MB of data.
- **Docker Desktop on the controlled PC** as the local host: WSL2 or Hyper-V on a child's PC, a user session, and a second copy of the policy next to the service that already serves the web admin.

## Consequences
- In Server Mode the local web admin is off and the Admin app is read-only for the policy. Capture and prompt are only in Telegram until the follow-up `server-live-actions`.
- The Telegram bot stays on the PC until `server-telegram`; its schedule-change approvals go to the server as Device Policy Edits. Only one process may poll a bot token, so `server-telegram` must stop the poller on the PC in the same release.
- A leaked server key (a backup of `/data`) lets an attacker sign a looser policy. Recovery is a new Pairing. The backup of `/data` needs protection.
- #41 (HTTPS on the LAN for the web admin on the PC) is parked: the limited access in Local Mode is accepted. Stage 4 (AI classification) moves to the server.
- An older PC release ignores the new tables, so the rollback is the unpair.
