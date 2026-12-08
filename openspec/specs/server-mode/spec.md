# server-mode Specification

## Purpose
Lets the Windows service take its policy from a paired Policy Server and keep enforcing it on the PC, also when the server is down, while a PC that never paired keeps working as before.

## Requirements

### Requirement: Local Mode is the default
A PC that never paired, or that unpaired, SHALL be in Local Mode. In Local Mode the service SHALL behave as without this change: it SHALL make no connection to a Policy Server, and the Admin app and the local web admin SHALL edit the policy as before.

#### Scenario: Upgrade without a Pairing
- **WHEN** the service starts after an upgrade on a PC that never paired
- **THEN** the PC is in Local Mode, the policy and the usage stay as they were, and the service sends no request to a Policy Server

#### Scenario: Local edit in Local Mode
- **WHEN** the parent changes a Category Limit in the local web admin in Local Mode
- **THEN** the service saves the change as before

### Requirement: Pairing only in the elevated Admin app
The system SHALL start a Pairing only in the Parental Control Admin app, which runs with administrator rights. The parent SHALL enter the server address and a Pairing Code. The app SHALL show the fingerprint of the Server Signing Key and SHALL save the Pairing only after the parent confirms that it is equal to the fingerprint in the server web admin.

#### Scenario: Successful Pairing
- **WHEN** the parent enters a valid address and a valid Pairing Code and confirms the fingerprint
- **THEN** the PC is in Server Mode and the server web admin lists the PC

#### Scenario: Fingerprint not confirmed
- **WHEN** the parent selects "Cancel" at the fingerprint
- **THEN** the PC stays in Local Mode and saves no server data

#### Scenario: No Pairing from the child
- **WHEN** a process of a Restricted User sends a request to a route of the service or to the Agent Channel to start a Pairing
- **THEN** no route and no message of the Agent Channel starts a Pairing, and the PC mode does not change

### Requirement: The Device Key stays on the PC
The Device Key SHALL be a key pair that the Pairing makes on the PC. The private key SHALL not be exportable, and only SYSTEM and the Administrators group SHALL be able to use it. The PC SHALL sign each request to the Policy Server with it. A Restricted User SHALL not be able to read or use the key.

#### Scenario: Child cannot use the key
- **WHEN** a process of a Restricted User tries to open the Device Key
- **THEN** Windows refuses the access

### Requirement: Only outbound connections
In Server Mode the service SHALL open only outbound HTTPS connections to the Policy Server. It SHALL open no new inbound port and SHALL add no firewall rule for the server.

#### Scenario: No new listener
- **WHEN** the PC is in Server Mode
- **THEN** the service listens on the same ports as in Local Mode and on no other port

### Requirement: Only a valid and newer Policy Revision applies
The service SHALL apply a Policy Revision only if its signature is valid for the Server Signing Key saved at the Pairing, it names the Device ID of this PC, and its revision number is higher than the applied one. It SHALL apply all policy data of the revision in one transaction, or none. It SHALL ignore the clock of the PC for the order.

#### Scenario: Valid newer revision
- **WHEN** the server sends revision 8 with a valid signature for this PC and the PC applied revision 7
- **THEN** the PC enforces the policy of revision 8 within 60 seconds of the server change while the server is reachable

#### Scenario: Replay of an older revision
- **WHEN** a host on the network sends the PC a valid signed revision 5 and the PC applied revision 7
- **THEN** the PC refuses it, keeps revision 7 and writes an event

#### Scenario: Bad signature
- **WHEN** a revision has a signature that is not valid for the saved Server Signing Key
- **THEN** the PC refuses it, keeps the applied policy and writes an event

#### Scenario: Revision for another PC
- **WHEN** a valid signed revision names the Device ID of another PC
- **THEN** the PC refuses it and keeps the applied policy

#### Scenario: Interrupted apply
- **WHEN** the service stops in the middle of an apply
- **THEN** after the restart the PC enforces either the complete old or the complete new revision

### Requirement: The sync writes only policy data
An apply SHALL change only the policy: users and their restricted flag, the daily limits and windows, the day schedules, the schedule exceptions, the break rules, the Category Break Rules, the App Categories, the App Rules for all PCs and for this PC, and the policy keys of the settings. It SHALL never change usage, Category Usage, events, captures or the runtime state of the enforcement.

#### Scenario: Usage survives an apply
- **WHEN** the child used 50 minutes of Games today and a new revision applies
- **THEN** the Category Usage of Games today is still 50 minutes

### Requirement: The sync never writes local secrets
An apply SHALL never change the TOTP data, the Admin Sessions, the Telegram token, the Control Time Zone or the data folder settings.

#### Scenario: Secrets are not in the policy
- **WHEN** a revision contains a key for the TOTP secret or the Telegram token
- **THEN** the PC refuses the revision and keeps the applied policy

### Requirement: An apply keeps the Category Play Time
An apply SHALL change the Category Play Time and a running Category Break only as the requirement "Change of a Category Break Rule" of `category-breaks` states.

#### Scenario: Category Play Time survives an apply
- **WHEN** the Category Play Time of Games is 40 minutes and a new revision with the same Games Category Break Rule applies
- **THEN** the Category Play Time of Games is still 40 minutes

### Requirement: A Bonus Grant applies one time
The service SHALL add the minutes of a Bonus Grant from the server to the Bonus Minutes of the user and day of the grant one time only, by the server id of the grant. Bonus Minutes that the parent grants on the PC SHALL stay and SHALL add to the grants of the server.

#### Scenario: Same grant in two revisions
- **WHEN** revision 9 and revision 10 both contain the Bonus Grant with id G1 of 30 minutes
- **THEN** the Bonus Minutes of that day grow by 30 minutes, not by 60

#### Scenario: Local and server bonus
- **WHEN** the parent grants 15 minutes in the Admin app and the server grants 30 minutes for the same day
- **THEN** the Bonus Minutes of that day are 45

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
The service SHALL run each Server Command as the matching action of Local Mode: `lock` as the lock of the parent from the web admin, `sign_out` as the Forced Logoff from the web admin (with the resume of the Suspended Apps first), `end_break` as the end of a Break from the web admin, and `security_lock` as the lock button of the administrator sign-in alert. It SHALL send the result (done, not signed in, no break, failed) to the server.

#### Scenario: Sign-out with a suspended game
- **WHEN** the parent sends `sign_out` for the child and a game of the child is a Suspended App
- **THEN** the service resumes the game before Windows ends the session, as with the local Forced Logoff

#### Scenario: User not signed in
- **WHEN** the parent sends `lock` for a user without a session
- **THEN** the service locks nothing and the web admin shows "not signed in"

#### Scenario: Security lock
- **WHEN** an administrator account signed in and the PC gets `security_lock` for it
- **THEN** the service locks the session of that account and the console session at once, with no countdown, and closes no program

### Requirement: end_break ends only the Break of its start time
If `end_break` has the start time of a Break, the service SHALL end only a Break with that start time.

#### Scenario: End of a later Break
- **WHEN** the PC gets `end_break` with the start time of a Break that ended, while a later Break of the same user runs
- **THEN** the later Break continues and the result is "no break"

### Requirement: Fail closed when the server is not available
In Server Mode the service SHALL enforce the last applied policy while the server is not reachable, the TLS check fails, the server refuses the device, or a revision is not valid. It SHALL never use a policy with fewer limits, and never Local Mode, because of such a failure. It SHALL try the connection again at least every 5 minutes.

#### Scenario: Child disconnects the network
- **WHEN** the child pulls the network cable for one day
- **THEN** the PC enforces the last applied limits, schedules and breaks for that day

#### Scenario: Server removes the PC
- **WHEN** the parent removes the PC in the server web admin
- **THEN** the PC keeps the last applied policy, stays in Server Mode, and the Admin app shows that the server removed the PC

### Requirement: The local web admin is off in Server Mode
In Server Mode the service SHALL not serve the web admin. `/admin` SHALL show only a German text that names the server address. Each admin route, also the login, SHALL refuse the request with status 403, with no change of data, and SHALL issue no Admin Session. The child request page, its routes and the Agent Channel SHALL work as in Local Mode.

#### Scenario: Local policy change refused
- **WHEN** a client sends a change of a Category Limit to the local web admin in Server Mode
- **THEN** the service answers 403 with the German text and the limit does not change

#### Scenario: No local login
- **WHEN** a client sends a valid TOTP code to the local login in Server Mode
- **THEN** the service answers 403 and issues no Admin Session

#### Scenario: Request page still works
- **WHEN** the child opens the Request Window in Server Mode
- **THEN** the request page loads and the child can send a Grace Request as in Local Mode

#### Scenario: Back to Local Mode
- **WHEN** the parent unpairs the PC in the Admin app
- **THEN** the local web admin works again with the existing TOTP sign-in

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

### Requirement: Usage summaries go to the server
In Server Mode the service SHALL upload a summary of each day for each Restricted User: the daily minutes, the Bonus Minutes, the Category Usage, the App Activity per hour, the Blocked Starts and the Grace Requests. Each App Activity row SHALL carry the exe name, the App Name if there is one, and the last exe path. It SHALL upload each day again until the server confirms it, also after a time offline. It SHALL never upload screen captures. It SHALL never upload a window title.

#### Scenario: Upload after a time offline
- **WHEN** the PC was offline for two days and the server is reachable again
- **THEN** the server shows the summaries of both days within 5 minutes

#### Scenario: No captures
- **WHEN** the PC has screen captures of today
- **THEN** no upload contains a capture or its file

#### Scenario: App Name without the window title
- **WHEN** the child played `Game_x64.exe` with the App Name "Beach Buggy Racing 2" and the window title "Beach Buggy Racing 2: Island Adventure" today
- **THEN** the upload of today contains the App Name "Beach Buggy Racing 2" and the exe path for that row
- **AND** it contains no window title

### Requirement: Unpair only in the elevated Admin app
The system SHALL unpair only in the Admin app. After an unpair the PC SHALL be in Local Mode, SHALL keep the last applied policy as its local policy, and SHALL delete the Device Key and the saved server data. The bot of the PC SHALL start again only with a local bot token. Before the unpair, the Admin app SHALL warn that the PC must not use the bot token of the server.

#### Scenario: Unpair
- **WHEN** the parent selects "Disconnect from server" in the Admin app
- **THEN** the PC is in Local Mode with the same limits as before, and the local editors work again

#### Scenario: Unpair after the move of the bot
- **WHEN** the PC moved its bot token to the server and the parent unpairs it
- **THEN** the PC sends no request to Telegram until the parent enters a bot token in the Admin app

### Requirement: Server Mode keeps the enforcement rules
In Server Mode the service SHALL enforce on the PC with the same rules as in Local Mode. A limit, a break or a schedule end SHALL never close or kill a program of the child. A limit SHALL never depend on data that the Session Agent sends without authentication. Data from the server SHALL change the policy only through a valid Policy Revision.

#### Scenario: Limit reached in Server Mode
- **WHEN** the child reaches the Games limit that a Policy Revision set
- **THEN** the service suspends the Games processes or locks the session as in Local Mode, and closes no program

### Requirement: Server status in the Admin app
In Server Mode the Admin app SHALL show the server address, the time of the last successful contact, the applied revision number, and the last error of the connection.

#### Scenario: Server down
- **WHEN** the server was not reachable for 2 hours
- **THEN** the Admin app shows the time of the last contact, which is 2 hours ago, and the error

### Requirement: The Admin app dashboard names the Policy Server in Server Mode
In Server Mode the dashboard of the Admin app SHALL show a note that names the Policy Server and says that the local web admin is off. It SHALL not say that the web admin is locked, and SHALL not tell the parent to set up the local sign-in. The line about the web admin sign-in in the settings of the Admin app SHALL follow the same rule. In Local Mode the dashboard SHALL show the lock banner as before.

#### Scenario: Server Mode without the local sign-in
- **WHEN** the PC is in Server Mode, the local TOTP sign-in is not set up, and the parent opens the dashboard of the Admin app
- **THEN** the dashboard names the Policy Server and says that the parent changes the policy in its web admin
- **AND** the dashboard does not show "The web admin is locked" and does not tell the parent to set up the sign-in

#### Scenario: Local Mode without the local sign-in
- **WHEN** the PC is in Local Mode and the local TOTP sign-in is not set up
- **THEN** the dashboard shows "The web admin is locked" and tells the parent to set up the sign-in in the settings

### Requirement: The dashboard keeps the service warnings in Server Mode
In Server Mode the dashboard of the Admin app SHALL still show the warnings about a stopped service, a program on the port of the web server and a problem of the data folder, because the request page of the child and the Agent Channel still use the service.

#### Scenario: Server Mode with a stopped service
- **WHEN** the PC is in Server Mode and the service does not run
- **THEN** the dashboard names the Policy Server and shows the warning that another program can answer on the port of the web server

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

### Requirement: Category Break Rules in a Policy Revision
The service SHALL apply the Category Break Rules of each user of a Policy Revision (the field `categoryBreakRules`) in the same transaction as the rest of the policy. A list SHALL replace the stored rules of that user; an empty list SHALL remove them. A user without the field SHALL keep its stored rules. The service SHALL refuse the whole revision if a rule names System or an unknown category, names a category two times for one user, or has N or M out of range, and SHALL keep the applied policy.

#### Scenario: Games rule from the server
- **WHEN** revision 12 sets the Games Category Break Rule of `Kid` to "on, 60, 15" and applies
- **THEN** the PC starts a Games Category Break after 60 minutes of Category Play Time of Games

#### Scenario: Rule out of range
- **WHEN** a valid signed revision has a Category Break Rule with M = 2
- **THEN** the PC refuses the revision, keeps the applied policy and writes an event

#### Scenario: Revision of an older server
- **WHEN** the PC has a Games Category Break Rule and applies a revision without the field `categoryBreakRules`
- **THEN** the PC keeps the Games Category Break Rule

### Requirement: Refuse a revision that needs an unknown feature
The settings key `policy_requires` of a Policy Revision SHALL name the policy features that the PC must know to enforce the revision, as a list separated by commas. The service SHALL refuse the whole revision if it does not know one of these features, SHALL keep the applied policy, and SHALL write an event. It SHALL NOT store the key in its settings. A PC before this change refuses the key because it is not in its allowlist.

#### Scenario: Older PC and a Category Break Rule
- **WHEN** a PC of the version before this change gets a revision with a Category Break Rule that is on and the key `policy_requires` = "category_breaks"
- **THEN** the PC refuses the whole revision and keeps the applied policy, also its limits
- **AND** the PC does not apply the other parts of the revision without the Category Break Rule

### Requirement: Show a revision that needs a newer version
When the service refuses a revision because of `policy_requires`, the Admin app SHALL show that the revision needs a newer version of Parental Control on this PC.

#### Scenario: Unknown feature
- **WHEN** a valid signed revision has `policy_requires` = "category_breaks,later_feature" and the PC knows only `category_breaks`
- **THEN** the PC refuses the revision and keeps the applied policy
- **AND** the Admin app shows that the revision needs a newer version

### Requirement: The PC reports its policy features
In Server Mode the service SHALL send the list of its policy features in each poll, as the query parameter `features` of the signed request target (for example `/api/device/poll?after=7&features=category_breaks`). With this change the list SHALL be `category_breaks`.

#### Scenario: Poll after the update
- **WHEN** a PC with this version polls the server
- **THEN** the signed request target names `features=category_breaks`

### Requirement: The Server Command end_category_break
In Server Mode the service SHALL run the Server Command `end_category_break` with the checks of the other Server Commands: a valid signature, the Device ID of this PC, an expiry that is not past in server time, and an id that the PC did not run. It SHALL send the result done, no break or failed.

#### Scenario: End a Games break from the server
- **WHEN** a Games Category Break of `Kid` runs and the PC gets `end_category_break` for `Kid`, Games and the start of that break
- **THEN** the PC ends the Games Category Break and sends the result done

### Requirement: What end_category_break ends
The command `end_category_break` SHALL end only the running Category Break of its user and App Category, and, if the command carries a start, only the Category Break with that start. It SHALL NOT end a session Break. A PC before this change refuses the unknown kind and sends no result, so the server shows the command as expired after its expiry.

#### Scenario: Break already over
- **WHEN** the PC gets `end_category_break` with the start of a Games Category Break that already ended
- **THEN** the PC changes nothing and sends the result no break

#### Scenario: The session Break stays
- **WHEN** a session Break and a Games Category Break of `Kid` run and the PC gets `end_category_break` for Games
- **THEN** only the Games Category Break ends and the session stays locked

### Requirement: The PC keeps its Category Break Rules with an older server
If the server does not report the feature `category_breaks`, the service SHALL keep its stored Category Break Rules and enforce them, SHALL send no Parent Alert of a Category Break, and the Admin app SHALL show "The server does not know category breaks. Update the server. This PC keeps its category breaks."

#### Scenario: Pairing with an older server
- **WHEN** a PC with a Games Category Break Rule pairs with a server that does not report `category_breaks`
- **THEN** the PC keeps the Games Category Break Rule and enforces it
- **AND** the Admin app shows the text about the server

### Requirement: Breaks Off Today in a Policy Revision
A user of a Policy Revision SHALL have the optional field `breaksOffDate` ("yyyy-MM-dd"). The PC stores it at the apply and has Breaks Off Today on the day of the Control Time Zone that equals it. A revision without the field clears it. The PC reports the Policy Feature `breaks_off_today`. The field restricts nothing, so a revision with it gets no guard key.

#### Scenario: Apply
- **WHEN** the PC applies a revision with `breaksOffDate` of today for the child
- **THEN** the Break Rule and the Category Break Rules of the child do not apply today, and a running Break ends

#### Scenario: Older PC
- **WHEN** a PC without the feature gets a revision with the field
- **THEN** it applies the revision and keeps its Breaks

#### Scenario: Old date
- **WHEN** the field names the day before today
- **THEN** the Breaks apply

### Requirement: The child hears of a later end in Server Mode
After the apply of a Policy Revision that moves today's end of a Restricted User later, the PC SHALL show the message of a later end (change `bedtime-extension`). With an `approved_minutes` decision of the same round, the child gets one message with the minutes and the end.

#### Scenario: Approval with a later end
- **WHEN** the PC applies the revision and the `approved_minutes` decision of an approval with a later end
- **THEN** the child sees one message with +30 minutes and the new end
