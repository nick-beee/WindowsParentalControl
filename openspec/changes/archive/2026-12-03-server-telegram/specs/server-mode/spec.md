# Spec Delta

## ADDED Requirements

### Requirement: No Telegram bot on the PC in Server Mode
In Server Mode the service SHALL not poll the Telegram Bot API and SHALL send no request to Telegram. It SHALL stop at once when the PC enters Server Mode, also at the first start after an update of a paired PC. In Local Mode the bot of the PC SHALL work as before.

#### Scenario: Paired PC after the update
- **WHEN** a PC in Server Mode with a bot token in its settings starts after the update
- **THEN** the service sends no request to `api.telegram.org`

#### Scenario: Local Mode
- **WHEN** a PC in Local Mode has a bot token and a chat
- **THEN** the bot of the PC answers `/status` as before

### Requirement: Parent Alerts go through the server
In Server Mode each alert for the parent that the PC sends to Telegram in Local Mode SHALL go to the Policy Server as a Parent Alert with an alert id, the event time and typed data. The PC SHALL apply the Telegram notification settings of the policy before it sends. It SHALL send each alert again until the server confirms it.

#### Scenario: Server down at the sign-in
- **WHEN** the server is not reachable when the child signs in and is reachable again 30 minutes later
- **THEN** the server gets the sign-in alert with its event time within 5 minutes after the server is reachable again

#### Scenario: Notice switched off
- **WHEN** the policy has the sign-out notice off and the child signs out
- **THEN** the PC sends no sign-out alert

### Requirement: Alerts without a database write stay in memory
An alert that the service sends without a database write in Local Mode (the Storage Lockdown, the time zone alerts) SHALL also in Server Mode wait only in memory and SHALL be sent to the server again each minute while the service runs.

#### Scenario: Storage Lockdown in Server Mode
- **WHEN** the disk of a PC in Server Mode is full and the service starts the Storage Lockdown
- **THEN** the service writes no database row for the alert and the server gets the Storage Lockdown alert while the server is reachable

### Requirement: Grace Requests go through the server
In Server Mode the request page SHALL save a Grace Request on the PC with the same checks as in Local Mode and SHALL send it to the Policy Server. It SHALL accept a request only if the PC had a successful contact with the server in the last 2 minutes, else it SHALL answer as without internet. The PC SHALL send a saved request again until the server confirms it.

#### Scenario: Request in Server Mode
- **WHEN** the child sends a request for 30 minutes on a connected PC in Server Mode
- **THEN** the request is pending on the PC and the server sends the card to the Parent Chat

#### Scenario: Server not reachable
- **WHEN** the PC had no contact with the server for 10 minutes and the child sends a request
- **THEN** the request page shows the text for a missing internet connection and the PC saves no request

### Requirement: Request Decisions apply one time
The service SHALL apply a Request Decision only if its signature is valid for the saved Server Signing Key, it names the Device ID of this PC, and the PC did not apply a decision with the same id. It SHALL mark the local request as approved or declined only while it is pending, and it SHALL confirm each valid decision to the server.

#### Scenario: Same decision two times
- **WHEN** the PC gets the same signed decision a second time
- **THEN** the PC does not apply it again and does not show the child message again

#### Scenario: Decision with a bad signature
- **WHEN** a host on the network sends the PC a decision that the saved key did not sign
- **THEN** the PC refuses it and the request stays pending

### Requirement: The child sees the answer in Server Mode
After the PC applies a Request Decision, it SHALL show the child the same message as an answer from the bot in Local Mode, in the Language Preset of the PC: the bonus, the schedule exception, the day schedule, or the decline with its reason. For an approval it SHALL show the message only after it applied the revision with the change. For a request of an earlier day it SHALL only mark the request and show no message.

#### Scenario: Approval with a new revision
- **WHEN** the parent approves 30 minutes and the PC applies the revision with the Bonus Grant and then the decision
- **THEN** the child sees the bonus message for 30 minutes and has 30 more minutes

#### Scenario: Decline with a preset in English
- **WHEN** the Language Preset of the PC is "en" and the parent declines with the preset "Erst Hausaufgaben"
- **THEN** the child sees the English text of this reason

### Requirement: The bot token moves to the server
In Server Mode the Admin app SHALL offer "Move bot to server" while the PC has a local bot token, also right after a Pairing. The PC SHALL send the token only in a signed device request. It SHALL delete the local token after the server accepted the offer. If the server refuses the offer, the local token SHALL stay unused.

#### Scenario: Move after the Pairing
- **WHEN** the parent pairs a PC with a bot token to a server without a bot and selects "Move bot to server"
- **THEN** the server shows the offer for confirmation and the PC has no local token

#### Scenario: Server has a bot
- **WHEN** the parent selects "Move bot to server" and the server has a bot
- **THEN** the Admin app says that the server uses its own bot, and the PC keeps the token unused

## MODIFIED Requirements

### Requirement: Server Commands run one time and only in time
In Server Mode the service SHALL run a Server Command (`lock`, `sign_out` or `end_break` for a user of this PC, or `security_lock` for a session of this PC) only if its signature is valid for the saved Server Signing Key, it names the Device ID of this PC, its expiry is not past in server time, and the PC did not run a command with the same id. It SHALL never use the clock of the PC for the expiry.

#### Scenario: Lock from the server
- **WHEN** the PC is connected and the parent sends `lock` with a countdown of 15 seconds for the child in the server web admin
- **THEN** the child sees the countdown within 10 seconds and the session locks at its end, as with a lock of the parent from the web admin in Local Mode

#### Scenario: Same command two times
- **WHEN** the PC gets the same signed command a second time
- **THEN** the PC does not run it again

#### Scenario: Expired command
- **WHEN** the PC was offline for 10 minutes and the parent sent `lock` 5 minutes before the PC came back
- **THEN** the PC does not get or run the command, and the web admin shows it as expired

#### Scenario: Child changes the clock
- **WHEN** a host on the network sends the PC a recorded `lock` command after its expiry and the child set the clock of the PC back by one hour
- **THEN** the PC does not run the command

### Requirement: Server Commands use the rules of the local actions
The service SHALL run `lock` as the lock of the parent from the web admin in Local Mode, `sign_out` as the Forced Logoff from the web admin in Local Mode (with the resume of the Suspended Apps first), `end_break` as the end of a Break from the web admin in Local Mode, and `security_lock` as the lock button of the administrator sign-in alert in Local Mode. If `end_break` has the start time of a Break, the service SHALL end only a Break with that start time. It SHALL send the result (done, not signed in, no break, failed) to the server.

#### Scenario: Sign-out with a suspended game
- **WHEN** the parent sends `sign_out` for the child and a game of the child is a Suspended App
- **THEN** the service resumes the game before Windows ends the session, as with the local Forced Logoff

#### Scenario: User not signed in
- **WHEN** the parent sends `lock` for a user without a session
- **THEN** the service locks nothing and the web admin shows "not signed in"

#### Scenario: Security lock
- **WHEN** an administrator account signed in and the PC gets `security_lock` for it
- **THEN** the service locks the session of that account and the console session at once, with no countdown, and closes no program

#### Scenario: End of a later Break
- **WHEN** the PC gets `end_break` with the start time of a Break that ended, while a later Break of the same user runs
- **THEN** the later Break continues and the result is "no break"

### Requirement: The Admin app is read-only for the policy in Server Mode
In Server Mode the Admin app SHALL show the policy but SHALL not change it, and SHALL name the server address. The Control Time Zone, the TOTP setup and the data folder SHALL stay editable, because they are local settings of the PC. The Telegram section SHALL say that the bot runs on the server and SHALL offer only "Move bot to server". Bonus Minutes that the parent gives in the Admin app SHALL work as in Local Mode; a Telegram approval SHALL come as a Bonus Grant.

#### Scenario: Limit editor read-only
- **WHEN** the parent opens the limits of the child in the Admin app in Server Mode
- **THEN** the fields cannot be changed and the app names the server address

#### Scenario: Telegram setting still local
- **WHEN** the parent changes the Telegram chat in the Admin app in Local Mode
- **THEN** the service uses the new chat

#### Scenario: Telegram section in Server Mode
- **WHEN** the parent opens the Telegram settings in the Admin app in Server Mode
- **THEN** the token and chat fields cannot be changed and the app says that the bot runs on the server

### Requirement: Unpair only in the elevated Admin app
The system SHALL unpair only in the Admin app. After an unpair the PC SHALL be in Local Mode, SHALL keep the last applied policy as its local policy, and SHALL delete the Device Key and the saved server data. The bot of the PC SHALL start again only with a local bot token. Before the unpair, the Admin app SHALL warn that the PC must not use the bot token of the server.

#### Scenario: Unpair
- **WHEN** the parent selects "Disconnect from server" in the Admin app
- **THEN** the PC is in Local Mode with the same limits as before, and the local editors work again

#### Scenario: Unpair after the move of the bot
- **WHEN** the PC moved its bot token to the server and the parent unpairs it
- **THEN** the PC sends no request to Telegram until the parent enters a bot token in the Admin app

## REMOVED Requirements

### Requirement: Telegram schedule changes go through the server
**Reason**: In Server Mode the PC runs no Telegram bot. The server gets the approval in its own bot and writes the schedule change into the policy itself (spec `server-telegram`, "An approval of a schedule change goes into the policy").
**Migration**: None for the parent. The PC no longer sends Device Policy Edits; the approval comes to the PC as a Policy Revision and a Request Decision.
