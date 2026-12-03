# Policy Server: install and operation

The Policy Server holds the policy of your PCs in one place and serves the German web admin over HTTPS. You reach it from your phone and from other devices. The service on each PC still enforces the limits. Decision record: [ADR 0015](adr/0015-central-policy-server.md).

## Contents

1. [What the Policy Server does](#1-what-the-policy-server-does)
2. [Requirements](#2-requirements)
3. [Get the image](#3-get-the-image)
4. [Install with Docker Compose](#4-install-with-docker-compose)
5. [Recommended setup: an LXC with Docker on Proxmox and Tailscale](#5-recommended-setup-an-lxc-with-docker-on-proxmox-and-tailscale)
6. [Other access: your own TLS proxy or certificate](#6-other-access-your-own-tls-proxy-or-certificate)
7. [First start: Setup Token and TOTP](#7-first-start-setup-token-and-totp)
8. [Pair a PC](#8-pair-a-pc)
9. [What you change on the server, and what on the PC](#9-what-you-change-on-the-server-and-what-on-the-pc)
10. [Disconnect a PC](#10-disconnect-a-pc)
11. [Reset the admin sign-in](#11-reset-the-admin-sign-in)
12. [Update the container](#12-update-the-container)
13. [Backup and restore](#13-backup-and-restore)
14. [Settings](#14-settings)
15. [Troubleshooting](#15-troubleshooting)
16. [Known limits](#16-known-limits)

## 1. What the Policy Server does

A PC is in one of two modes:

| | Local Mode | Server Mode |
| :--- | :--- | :--- |
| Where the policy is | In `data.db` on the PC | On the Policy Server. The PC keeps a copy of the last Policy Revision. |
| Web admin | `http://localhost:5050/admin` on the PC. Other devices cannot reach it, unless you open a firewall port on the LAN. | `https://<server>/admin`, from each device that reaches the server, also from the phone over Tailscale. |
| Several PCs | One web admin for each PC | One web admin for all paired PCs |
| Server down | Not applicable | The PC enforces the last applied Policy Revision. Nothing expires. |

Server Mode is the preferred mode. Use it if you want to change the limits from your phone, or if you control more than one PC. Local Mode stays the default: a PC that never paired works as before.

The server never enforces. It signs each Policy Revision with its Server Signing Key. The PC checks the signature, the Device ID and the revision number, and then writes the policy into its local tables. The PC opens no inbound port. It connects to the server over HTTPS and waits for changes (long polling). A change reaches the PC within a few seconds while the PC is connected.

If the server is not available, the PC keeps the last policy. A TLS error, a bad signature, an older revision and a removed device also keep the last policy. The PC returns to Local Mode only when you unpair it in the elevated Admin app.

## 2. Requirements

- A Linux host with Docker Engine and the Docker Compose plugin. The image on GHCR is for `linux/amd64`. A local build (section 3) is for the CPU of the build host.
- About 500 MB of disk space for the image, and a few MB for the data. A local build needs more space for its build stages.
- A correct clock on the host (NTP). The server uses its clock for the dates of Bonus Grants and for the expiry of Server Commands.
- A network path from each PC to the server: the LAN, or Tailscale on the PC.
- An authenticator app for TOTP (for example Google Authenticator, Microsoft Authenticator or 1Password).
- On each PC: a release of Parental Control with Server Mode, and an administrator account for the Admin app.

## 3. Get the image

The CI pushes the image `ghcr.io/nick-beee/parental-control-server` for each tag `server-v*`. Each release has the tag of its version (for example `0.1.0`, the first release on 2026-11-30) and the tag `latest`. The package is public: `docker compose pull` needs no `docker login`. To pin a version, write it in the `image` line of the compose file instead of `latest`.

To build the image yourself, use the same name, so the compose file finds it:

```sh
git clone https://github.com/nick-beee/WindowsParentalControl.git
cd WindowsParentalControl
docker build -f deploy/server/Dockerfile -t ghcr.io/nick-beee/parental-control-server:latest .
```

The build needs no .NET SDK and no Node.js on the host. Docker downloads them into the build stages. The next `docker compose pull` replaces a local build with the image from GHCR.

## 4. Install with Docker Compose

This setup publishes only the HTTPS port 8443. It uses the self-signed certificate of the server.

1. Make a folder for the compose file:

   ```sh
   mkdir -p /opt/pcserver
   cd /opt/pcserver
   ```

2. Copy `deploy/server/compose.yaml` of the repository into this folder:

   ```sh
   curl -fsSLo compose.yaml https://raw.githubusercontent.com/nick-beee/WindowsParentalControl/main/deploy/server/compose.yaml
   ```

3. Open `compose.yaml` and set `TZ` to your time zone. `TZ` sets the time of the log and the end of a login block. The days of a PC use the Control Time Zone of that PC, not `TZ`.
4. If the PCs use a DNS name or an IP address to reach the server, add it to `PCS_TLS_NAMES` (comma separated). The certificate then contains these names. The PCs do not need this: they pin the key of the certificate at the Pairing. Your browser shows fewer warnings with the correct name.
5. Start the server:

   ```sh
   docker compose up -d
   ```

6. Continue with [First start](#7-first-start-setup-token-and-totp).

The container runs as a user without root rights. It keeps all data in the volume `/data`:

| File | Content |
| :--- | :--- |
| `/data/server.db` | The SQLite database: the policy, the revisions, the devices, the usage summaries, the TOTP secret and the audit log |
| `/data/keys/signing.pem` | The Server Signing Key |
| `/data/keys/tls.pem`, `/data/keys/tls-key.pem` | The self-signed TLS certificate and its key |

The server makes the keys and the certificate at the first start. A new container with the same volume continues with the same data.

Port 8443 is HTTPS. The server opens the plain HTTP port 8080 only if you set `PCS_TRUSTED_PROXY` (section 6). Without it, the container has no HTTP port.

## 5. Recommended setup: an LXC with Docker on Proxmox and Tailscale

In this setup, the server runs in its own LXC container on a Proxmox host. Tailscale in the LXC gives the web admin a certificate that your phone trusts. No port is open to the internet.

```
 phone, laptop ──Tailscale (HTTPS)──► tailscale serve ──HTTP 127.0.0.1:8080──► container :8080
 PC on the LAN ──HTTPS :8443 (self-signed, pinned)─────────────────────────► container :8443
 PC with Tailscale ──Tailscale (HTTPS)──► tailscale serve ──► container :8080
```

### 5.1 Make the LXC

1. In Proxmox, create an unprivileged LXC with Debian 12 or later: 1 CPU core, 1 GB RAM and 8 GB disk are sufficient.
2. On the Proxmox host, allow Docker in the LXC. Replace `<CTID>` with the ID of the LXC:

   ```sh
   pct set <CTID> --features nesting=1,keyctl=1
   ```

3. Give the LXC the TUN device for Tailscale:

   ```sh
   pct set <CTID> --dev0 /dev/net/tun
   ```

   You can also use the web interface: the LXC, **Resources**, **Add**, **Device Passthrough**, path `/dev/net/tun`.

4. Restart the LXC.
5. In the LXC, install Docker Engine with the Compose plugin. Follow the Docker documentation for Debian.

### 5.2 Install Tailscale in the LXC

1. Install Tailscale with the Linux instructions of Tailscale. Then connect the LXC to your tailnet:

   ```sh
   tailscale up
   ```

2. In the Tailscale admin console, on the **DNS** page, enable **MagicDNS**. Then enable **HTTPS Certificates**. Tailscale publishes the machine names of your tailnet in a public certificate log.

### 5.3 Start the server behind `tailscale serve`

1. Make the folder `/opt/pcserver` and the image as in sections 3 and 4.
2. Write this file as `/opt/pcserver/compose.yaml`. The `compose.yaml` of the repository has the same lines as comments.

   ```yaml
   services:
     server:
       image: ghcr.io/nick-beee/parental-control-server:latest
       restart: unless-stopped
       ports:
         # HTTPS for PCs on the LAN. Remove this line if each PC uses Tailscale.
         - "8443:8443"
         # Plain HTTP for tailscale serve on this host only. Never publish 8080 on an address that is not loopback.
         - "127.0.0.1:8080:8080"
       environment:
         TZ: Europe/Berlin
         # Docker forwards the requests of tailscale serve from the gateway of the network below.
         PCS_TRUSTED_PROXY: 172.31.240.1
       volumes:
         - pcs-data:/data
       networks:
         - pcs

   networks:
     pcs:
       ipam:
         config:
           # A fixed subnet, so the gateway address stays the same after "docker compose down".
           # Use a free subnet if this one is in use on the host.
           - subnet: 172.31.240.0/24
             gateway: 172.31.240.1

   volumes:
     pcs-data:
   ```

3. Start the server:

   ```sh
   docker compose up -d
   ```

4. Let Tailscale serve the web admin over HTTPS on port 443 of the LXC. The flag `--bg` keeps it after a restart:

   ```sh
   tailscale serve --bg http://127.0.0.1:8080
   ```

5. Check the setting. The output shows the address of the web admin, for example `https://pcserver.example.ts.net`:

   ```sh
   tailscale serve status
   ```

6. Open `https://pcserver.example.ts.net/admin` on a device of your tailnet. Continue with [First start](#7-first-start-setup-token-and-totp).

To stop `tailscale serve`, run `tailscale serve --https=443 off`. To remove all its settings, run `tailscale serve reset`.

Do not use `network_mode: host` for this setup. The server then opens port 8080 on each address of the host.

## 6. Other access: your own TLS proxy or certificate

### A TLS proxy (Caddy, nginx, Traefik)

Use the compose file of section 5.3 without Tailscale, and let your proxy on the same host send its requests to `http://127.0.0.1:8080`.

Do not publish port 8080 on an address that is not loopback. Plain HTTP carries the sign-in code and the session cookie without TLS.

Obey these rules:

- `PCS_TRUSTED_PROXY` is the one address from which the proxy connects to the container. For a proxy on the host, this is the gateway of the network of the container. For a proxy in a container, it is the address of that container. Never set a wide network. The server refuses `/0` at the start, and it writes a warning for an IPv4 prefix shorter than `/16`.
- The proxy keeps the `Host` header of the browser, or it sets `X-Forwarded-Host`. The server compares the `Origin` of each change with this host. A wrong host gives 403.
- The proxy sets `X-Forwarded-For`. The server takes the client address from the last entry only, and only from the trusted proxy. The login limit counts the failed codes per client address.
- The proxy serves HTTPS only. The Admin Session cookie is `Secure`.

The server refuses each plain HTTP request from another address with 403 and the text "Dieser Server antwortet nur über HTTPS.".

### Your own certificate

Mount the certificate read-only and set `PCS_TLS_CERT` and `PCS_TLS_KEY` (PEM files). The server never renews this certificate. It reads the files again each hour when they change, for example after a renewal by Let's Encrypt. If the new files are not valid, it keeps the current certificate.

A PC that paired with the self-signed certificate pinned its key. Do not change a PC from the self-signed certificate to another certificate without a new Pairing. A certificate that Windows trusts needs no pin. A PC that paired with a trusted certificate keeps working after a renewal.

## 7. First start: Setup Token and TOTP

1. Read the Setup Token in the log of the container:

   ```sh
   docker compose logs server
   ```

   The log shows a block like this:

   ```
   ==================== Parental Control Server: Setup Token ====================
   ABCDEFGH IJKLMNOP QRSTUVWX YZ234567
   Open https://<server>:8443/admin (or https://<proxy address>/admin behind a TLS proxy)
   and enter this token to set up the sign-in.
   The token is valid one time, until 2026-12-01 11:34 UTC.
   ```

2. Open `https://<server>:8443/admin` (or the Tailscale address). With the self-signed certificate, the browser shows a warning. Accept it only on your own network.
3. Enter the Setup Token and select **Weiter**.
4. Scan the QR code with your authenticator app.
5. Enter the current code of the app and select **Einrichten und anmelden**. The server saves the secret and signs you in.

The Setup Token is valid one time and for 24 hours. Each start without a TOTP secret writes a new token, and the older token stops. If the token expired, restart the container: `docker compose restart server`.

After the setup, you sign in with a TOTP code only. The server accepts each code one time. It blocks the sign-in after 10 failed codes from one address or 30 from all addresses in 24 hours. An Admin Session ends after 12 hours. The sessions are in memory: a restart of the container signs you out.

## 8. Pair a PC

A Pairing connects one PC to the server. The current policy of the PC becomes the first Policy Revision on the server, so the limits on the PC do not change at the Pairing:

- The limits, schedules, exceptions and break rules of the users of the PC go to the server for that PC.
- The App Rules of the PC apply to that PC only. Folder paths of one PC never go to another PC.
- The App Categories and the settings of the PC go to the server only if the server has no App Categories yet, thus from the first PC. A later PC gets the categories and settings of the server.

### Select the address that the PC uses

| Address | When | Certificate |
| :--- | :--- | :--- |
| `https://pcserver.example.ts.net` | The PC has Tailscale. Also for a laptop outside of your home. | Windows trusts it. The Admin app asks for no TLS confirmation. |
| `https://<LAN address of the server>:8443` | The PC is on the same LAN as the server. | Self-signed. The Admin app shows its fingerprint, and you confirm it one time. The PC pins it. |

The PC keeps this address. For another address, unpair the PC and pair it again.

### Steps

1. In the web admin of the server, in the card **PCs**, select **PC hinzufügen**. The dialog shows:
   - **Pairing-Code**, for example `ABCDE-FGHJK`, with the time that it stays valid ("Gültig noch …", 10 minutes, one PC only),
   - **Adresse des Servers**, as your browser sees it,
   - **Fingerabdruck des Server-Signaturschlüssels**,
   - **Fingerabdruck des Zertifikats (TLS)**.

   Each fingerprint has 4 groups of 8 characters, for example `ABCDEFGH IJKLMNOP QRSTUVWX YZ234567`. The log of the container shows the same two fingerprints at each start. Keep the dialog open until step 6. If the code expires, select **Neuen Code erzeugen**.
2. On the PC, sign in with an administrator account and start **Parental Control Admin**.
3. Open the settings. In the card **Policy Server**, select **Connect to server**.
4. Enter the address that the PC uses (see the table above) and the Pairing Code. Select **Connect**.
5. If Windows does not trust the certificate, the dialog **Confirm the certificate** shows its fingerprint. Compare it with the TLS fingerprint in the web admin. Select **Yes** only if both are equal. Behind a TLS proxy, the PC sees the certificate of the proxy. Windows usually trusts it, so this dialog does not come.
6. The dialog **Confirm the fingerprint** shows the fingerprint of the Server Signing Key. Compare it with the web admin. Select **Yes** only if both are equal. This step always comes.
7. The Admin app shows "This PC is now connected to the server …". The service starts the connection within 30 seconds.
8. Close the dialog in the web admin. The PC is now in the card **PCs**. Select **Auswählen** (or the PC in **PC auswählen**) to see its rules and its usage.

If you select **No** at a fingerprint, the Admin app deletes the Device Key and sends the cancel to the server. The PC stays in Local Mode. If the server did not confirm the cancel, the card **PCs** shows the PC with the badge **nicht bestätigt**. Remove it with **PC entfernen**.

The server refuses a Pairing Code after 5 wrong tries, also if the code is correct after them. It accepts at most 20 wrong codes in one hour from all sources. After that, wait one hour. The Admin app shows "The Pairing Code is wrong, expired or already used." for a refused code: make a new code with **PC hinzufügen**.

The Device Key is a CNG machine key on the PC. It is not exportable, and only SYSTEM and the Administrators group can use it. The PC signs each request with it.

## 9. What you change on the server, and what on the PC

In the web admin of the server, select a PC. Then you change:

- the daily limits, the day schedules and the schedule exceptions of its users,
- the break rules of its users,
- the App Categories and the Category Limits. They apply to all PCs.
- the App Rules and the blocks of Blocked Programs. A rule applies to all PCs, unless you select **nur für diesen PC** (the badge **nur dieser PC**). Use this option for a folder rule.
- the settings and the messages to the child. They apply to all PCs.

In the card **Benutzer des PCs**, for each user:

- **Sperren**: lock the session. Set the countdown (5 to 60 seconds, 15 by default) and an optional message to the child. No program closes.
- **Abmelden**: sign out the user. The suspended programs resume first, then the session ends. Work that is not saved can be lost.
- **Pause beenden**: end a running Break. A running Category Break has its own button **Pause für … beenden** (for example **Pause für Spiele beenden**) in the card **Pausen**.
- **+15 Min.** and **+30 Min.**: Bonus Minutes as a Bonus Grant. The grant is a new revision: it reaches a connected PC within seconds, and an offline PC when it connects again.

The card **Befehle** shows each Server Command with its state: **wartet**, **zugestellt**, **erledigt**, **fehlgeschlagen** or **abgelaufen**, and the result of the PC (for example **nicht angemeldet** or **keine Pause**). A Server Command expires 2 minutes after you send it. If the PC is not connected within 2 minutes, the command never runs. Thus a lock never comes hours later.

The card **Nutzung (Tageswerte des PCs)** shows the day summaries that the PC uploads: the minutes, the Bonus Minutes, the categories, the programs, the blocked programs and the requests. The names and paths come from the PC, and the page shows them as text only.

Only on the PC:

- a screen capture and a prompt to the child (the Telegram commands `/capture` and `/ask` are not available for a PC in Server Mode yet, see section 16),
- the live view of the sessions,
- the Control Time Zone, the TOTP of the local web admin and the data folder (in the Admin app),
- Bonus Minutes in the Admin app. They add to the Bonus Grants of the server.

### The Telegram bot

In Server Mode one Telegram bot on the server serves all paired PCs. A PC in Server Mode runs no bot of its own and sends no request to Telegram: it sends its notices and the requests of the child to the server, and the server sends them to one private chat, the **Parent Chat**. Each message starts with the name of the PC.

Set up the bot one time:

1. Update the server first, then the PCs. A PC that is older than the server still runs its own bot; see "Telegram 409" in section 15.
2. In Telegram, send `/newbot` to **@BotFather** and copy the token. Or use the bot that a PC already has: see "Move the bot of a PC" below.
3. In the web admin of the server, in the card **Telegram-Bot**, paste the token and select **Token speichern**. The server checks the token with Telegram and then shows the name of the bot. The token is saved only: the page never shows it again, and no log line contains it.
4. Select **Chat verbinden**. The card shows a command `/start <Code>` and the link **In Telegram öffnen**. Open the link on your phone, or send the command to the bot in a private chat, within 10 minutes. The bot answers "Dieser Chat ist jetzt mit dem Parental-Control-Server verbunden.". A code works one time only, and only in a private chat: a group can contain the child.
5. Select **Testnachricht senden**.

Only the Parent Chat can use the bot. A button tap from another chat gets "Nicht erlaubt.". A new binding replaces the old chat, and the old chat gets "Dieser Chat ist nicht mehr verbunden.".

What the bot does:

- **Notices**: the sign-in and sign-out notices, the administrator sign-in alert, the Break start, the Category Break start, the blocked programs and the alerts of the service (for example a full disk). The notification settings of the policy decide which notices a PC sends. A PC that is offline sends its notices later, with the time of the event; a notice that waited 7 days goes away. The server sends at most 60 notices of one PC in one hour.
- **Requests of the child**: a card with the buttons of the PC bot. A request for minutes has buttons such as **✅ +30 Min. erlauben** and **❌ Ablehnen**. A schedule change has **✅ Nur für diesen Tag erlauben**, **🌟 Für jede Woche erlauben** and **❌ Ablehnen**. **❌ Ablehnen** opens the reasons, for example **📚 Erst Hausaufgaben**, **✍️ Eigenen Grund schreiben** and **❌ Ohne Grund ablehnen**. An approval of minutes is a Bonus Grant; an approval of a schedule change goes into the policy of the PC. After the tap the card shows the answer and its time, for example "✅ Erlaubt: +30 Min. (beantwortet um 12:27:38)". If the server had no contact with the PC in the last 2 minutes, the card adds "Der PC ist gerade offline. Die Änderung gilt, sobald er sich meldet.". The PC gets the answer within seconds, or when it connects again, and shows the child the message in its Language Preset. A decline sends the reason (a preset or your own text) to the child. The child can send a request only while the PC is connected to the server.
- **Buttons that act on a PC**: **▶️ Pause von … beenden** at a Break notice ends only the Break of that notice, and **▶️ Pause beenden** at a Category Break notice ends only that Category Break. The button of an older Break answers "ℹ️ Diese Pause ist schon vorbei.". **🔒 Nicht ich — PC sperren** at an administrator sign-in locks the PC at once. The card then shows the result of the PC, for example "🔒 Der PC ist gesperrt (um 12:09:35).", or "Der PC war nicht erreichbar. Es ist nichts passiert." if the PC was offline for 2 minutes.
- **Commands**: `/status` (from the data of the server: online or the last contact, the revisions, today's minutes and the open requests) and `/break` (the running Breaks). With more than one PC the bot asks for the PC first. `/help` lists the commands.

Nothing that Telegram or the server does changes a limit by itself: without Telegram, the requests stay open and the limits of the PC stay as they are.

#### Move the bot of a PC

A PC that had its own bot before the Pairing can give its token to the server:

1. On the PC, start **Parental Control Admin** as an administrator. In the Telegram section, select **Move bot to server**.
2. The server takes the offer only if it has no bot yet. Then the Admin app says "The server took the bot token. Confirm it in the web admin of the server ("Übernehmen"), then bind the Parent Chat there. This PC has no local bot token now." The PC deletes its local token at this step, before you confirm the offer. If the server has a bot, the Admin app says so, and the PC does not use its local bot while it is connected.
3. In the web admin of the server, the card **Telegram-Bot** shows "Ein PC bietet seinen Bot an" with the name of the PC and of the bot. Select **Übernehmen** only if you selected **Move bot to server** on that PC. An offer that you do not confirm goes away after 24 hours.
4. Bind the Parent Chat (step 4 above).

In Server Mode, the local web admin of the PC is off. `http://localhost:5050/admin` shows only "Dieser PC wird vom Server <Adresse> verwaltet." and the link **Zur Web-Verwaltung des Servers**. Each admin route and the local login answer 403. The request page of the child and the Session Agent work as before. In the Admin app, the editors of the policy are read-only.

## 10. Disconnect a PC

### Unpair on the PC

1. On the PC, start **Parental Control Admin** as an administrator.
2. In the card **Policy Server**, select **Disconnect from server** and confirm.

The Admin app sends a signed removal to the server, deletes the Device Key and deletes the server link. The PC keeps the last applied policy and continues in Local Mode with the same limits. The local web admin works again with the TOTP secret of the PC.

After the unpair the PC uses its local Telegram bot again, but only if it has a local bot token. If you moved the bot to the server, the PC has no token. Do not give the PC the token of the server: then both programs poll the same bot, and Telegram answers both with the error 409. The confirmation of **Disconnect from server** shows this warning too. The server card shows the 409 error within seconds (section 15).

### Remove the PC on the server

In the card **PCs** of the web admin, select **PC entfernen** and confirm. The list then shows the PC with the badge **entfernt**. The server then sends the PC no further revision, and the waiting commands of the PC expire. The PC keeps the last applied policy and stays in Server Mode. The Admin app shows "The server removed this PC". Then unpair the PC in the Admin app, or pair it again with a new Pairing Code. A removed PC cannot come back with its old Device ID.

## 11. Reset the admin sign-in

Use this if you lost the authenticator app.

```sh
docker compose exec server pcserver reset-admin
```

The command deletes the TOTP secret, ends all Admin Sessions and writes a new Setup Token. It shows the token in its own output, not in `docker compose logs`. Then do the setup of section 7 again. The policy and the PCs do not change.

The command needs shell access to the host of the container. Each person with this access can take over the web admin. Protect the host.

## 12. Update the container

Make a backup before each update (section 13).

With the image from GHCR:

```sh
cd /opt/pcserver
docker compose pull
docker compose up -d
```

With your own build:

```sh
cd WindowsParentalControl
git pull
docker build -f deploy/server/Dockerfile -t ghcr.io/nick-beee/parental-control-server:latest .
cd /opt/pcserver
docker compose up -d
```

The new container uses the same volume. It keeps the PCs, the policy, the revision numbers and the TOTP secret. The restart signs you out of the web admin. During the restart, the PCs cannot connect. They keep the last policy and connect again after at most 5 minutes.

## 13. Backup and restore

Protect the backup. It contains the Server Signing Key, the TLS key and the TOTP secret. A person with the backup can sign a looser policy and can sign in to the web admin. Keep the backup encrypted, or in a place that only you can read. A backup of the whole LXC (for example with `vzdump`) contains the same data.

Stop the container before the backup. While the server runs, the database has open WAL files, and a copy of the files can be inconsistent.

### Backup

```sh
cd /opt/pcserver
docker compose stop server
umask 077
docker run --rm --volumes-from "$(docker compose ps -aq server)" alpine tar czf - -C /data . > "pcs-data-$(date +%F).tgz"
docker compose start server
```

`umask 077` makes the backup file readable by your user only.

### Restore

A restore replaces all data of the server. A restored older backup has lower revision numbers than the PCs applied. These PCs refuse the new revisions until the numbers pass their applied revision. A PC that paired after the backup is not known to the server. Pair these PCs again: unpair each PC in the Admin app, remove it on the server, and pair it with a new Pairing Code.

```sh
cd /opt/pcserver
docker compose stop server
docker run --rm -i --volumes-from "$(docker compose ps -aq server)" alpine sh -c 'rm -rf /data/* && tar xzf - -C /data' < pcs-data-2026-12-01.tgz
docker compose start server
```

`tar` runs as root in the `alpine` container, so it keeps the owner of the files (the user of the server, ID 1654) and the modes (0700 for the folders, 0600 for the files).

## 14. Settings

Set these variables in the `environment` part of `compose.yaml`.

| Variable | Default | Meaning |
| :--- | :--- | :--- |
| `PCS_DATA_DIR` | `/data` | The folder with `server.db` and `keys/`. Keep the default in the container: the volume is `/data`. |
| `PCS_HTTPS_PORT` | `8443` | The HTTPS port in the container. |
| `PCS_HTTP_PORT` | `8080` | The plain HTTP port in the container. The server opens it only if `PCS_TRUSTED_PROXY` is set. |
| `PCS_TRUSTED_PROXY` | none | The IP address or the CIDR network of the TLS proxy. Only this source can send plain HTTP and `X-Forwarded-For`. The server refuses `/0` at the start. An IPv4 prefix shorter than `/16` gives a warning in the log. |
| `PCS_TLS_CERT` | none | A PEM certificate file. Without it, the server makes a self-signed ECDSA P-256 certificate (825 days, renewed 30 days before its end with the same key). |
| `PCS_TLS_KEY` | none | The PEM key file of `PCS_TLS_CERT`. Not necessary if the certificate file contains the key. |
| `PCS_TLS_NAMES` | none | More DNS names or IP addresses for the self-signed certificate, comma separated. The certificate always has `localhost`, the loopback addresses and the host name of the container. The server uses the names when it makes or renews the certificate. |
| `PCS_SPA_DIR` | `/app/admin` | The folder with the build of the web admin. For development only. |
| `PCS_TELEGRAM_API_BASE` | `https://api.telegram.org` | The address of the Telegram Bot API. For tests with a fake Bot API only. |
| `TZ` | UTC | The time zone of the log and of the end of a login block. The days of a PC use the Control Time Zone of that PC. |

To apply new `PCS_TLS_NAMES` at once, delete `/data/keys/tls.pem` and restart the container. The server makes a new certificate with the same key, so the pin of the PCs stays valid.

## 15. Troubleshooting

### The status of a PC

The Admin app shows the status in the card **Policy Server**: the address, the Device ID, the last contact, the applied revision and the last error. The service writes an event for each kind of error, at most one time per hour.

The last error starts with a kind, for example `connection: …` or `http: The server answered HTTP 401 (time).`. For a refused request, the code in the parentheses comes from the server.

| Last error or symptom | Cause and action |
| :--- | :--- |
| `connection: …` (network, DNS, timeout) | The PC cannot reach the server. Check the address, the network and Tailscale on the PC. The PC tries again after 5 seconds, then after a longer time, up to every 5 minutes. |
| `connection: …` with a TLS or certificate text | The certificate is not trusted and does not match the pin. Did the server get a new certificate key (a new volume, or a deleted `tls-key.pem`)? Pair the PC again. |
| `http: The server answered HTTP 401 (time).` | The time of the request is more than 5 minutes from the server time. After one refusal the PC takes the time from the server, so the error goes away. If it stays, check the clock of the server host (NTP). |
| `http: The server answered HTTP 401 (unknownDevice).` | The server does not know this PC, for example after a restore of an older backup. Pair the PC again. |
| `http: The server answered HTTP 401 (signature)`, `(replayed)` or `(unsigned)` | The server refused the signature of the request. The log of the server has the details: run `docker compose logs server` and look for "Device request … refused". If it stays, unpair the PC and pair it again. |
| `http: The server answered HTTP …` without a code | A proxy or the server gave an error without a code. Look in the log of the proxy and of the server. |
| `removed: …` and "Der Server hat diesen PC entfernt" | Someone removed the PC on the server. See section 10. |
| `BadSignature`, `NotNewer`, `OtherDevice` or `Malformed` | The PC refused a revision. `NotNewer` comes after a restore of an older backup: pair the PC again. `BadSignature` means that the server has another Server Signing Key than at the Pairing: pair the PC again. |
| A refusal of a value (for example a protected program) | The PC refused a revision with a bad value. See "PC hat die neue Revision noch nicht übernommen" below. |

### The card **PCs** in the web admin

| Field | Meaning and action |
| :--- | :--- |
| **Letzter Kontakt** | The time of the last valid request of the PC. An old time means that the PC is off or offline. |
| **Revision (angewendet / neueste)** | The revision that the PC applied, and the newest revision on the server. |
| **nicht bestätigt** | The PC did not confirm the Pairing. If the Pairing in Parental Control Admin stopped, remove the PC with **PC entfernen**. |
| ⚠️ **PC hat die neue Revision noch nicht übernommen** | The PC did not apply a revision that is older than 2 minutes. The PC is offline, or it refused the revision. A PC refuses a revision with a bad value, for example a block on a protected folder of that PC (another Windows drive or another install folder). Look at the last error in the Admin app, and undo the last change in the web admin. |
| ⚠️ "Der PC hat noch keine Kontroll-Zeitzone gemeldet. Der Server rechnet die Tage in UTC." | The server has no valid Control Time Zone of the PC. It then uses UTC for the dates. The PC sends its zone at the Pairing and with each usage upload (every 5 minutes). If the warning stays, check the Control Time Zone in the Admin app of the PC. |

### The web admin

| Symptom | Cause and action |
| :--- | :--- |
| "Dieser Server antwortet nur über HTTPS." | The request used plain HTTP from an address that is not `PCS_TRUSTED_PROXY`. Use `https://`. Behind a proxy, compare the address in the log line "Plain HTTP request from … refused" with `PCS_TRUSTED_PROXY`. |
| 403 at the sign-in or at each change | The `Origin` of the browser is not the host of the server. Let the proxy keep the `Host` header or set `X-Forwarded-Host`. |
| The Setup Token is refused | The token is used, older than 24 hours, or not the newest. Restart the container, or run `pcserver reset-admin`. |
| The sign-in is blocked | Too many failed codes in 24 hours. Wait until the time that the page shows. Check the clock of your phone and of the server host. |
| You are signed out | A session ends after 12 hours and at each restart of the container. Sign in again. |
| A Server Command shows **abgelaufen** | The PC was not connected within 2 minutes after the send. Send it again when the PC is online. |

### Telegram

| Message in the card **Telegram-Bot** or symptom | Cause and action |
| :--- | :--- |
| "Ein anderes Programm fragt diesen Bot ab (Telegram 409) …" | Another program polls the same bot: a PC in Local Mode with the same token, a PC with an older version, or a second server. The server tries again after 1 minute, then less often, up to every 10 minutes, and changes no data. Give the other program another token, update the PC, or select **Move bot to server** on it. |
| "Telegram lehnt den Bot-Token ab …" | BotFather revoked the token, or it is wrong. The bot stops. Paste a new token. |
| "Der verbundene Chat hat den Bot blockiert …" | You blocked the bot or deleted the chat. Unblock the bot in Telegram, or bind a chat again with **Chat verbinden**. The notices wait in the meantime. |
| "Telegram ist nicht erreichbar …" | The server has no connection to Telegram. The notices and the requests wait. |
| The child sees "keine Internetverbindung" on the request page | The PC had no contact with the server in the last 2 minutes, or the server is older than the PC. Check the status of the PC in the Admin app. |

### The clock

The PC never uses its own clock for the order of the revisions or for the expiry of a command. It uses the `Date` header of the server plus a monotonic clock that the child cannot change. A child who changes the clock of the PC thus only breaks the connection, and the PC then keeps the last policy. The server clock must be correct: use NTP on the host.

## 16. Known limits

- Capture, prompt and the live view of the sessions are not in the web admin of the server yet, and the bot answers `/capture` and `/ask` that they are not available for a PC in Server Mode (follow-up `server-live-actions`).
- The AI category of a new program is not on the server yet (follow-up `server-app-classification`).
- Each PC has its own limits. There is no time budget for one child across several PCs.
- A Bonus Grant from the web admin of the server does not show the bonus message (`msg_bonus_granted`) to the child, as a grant in the local web admin does. An approval in the Parent Chat shows it.
- The server checks a new revision with the default protected folders of Windows. A PC with Windows on another drive, or with Parental Control in another folder, can refuse a revision that the server accepted. The card **PCs** then shows "PC hat die neue Revision noch nicht übernommen".
- After a restore of an older backup, pair the PCs again (section 13).
