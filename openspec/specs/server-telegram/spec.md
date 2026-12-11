# server-telegram Specification

## Purpose
Lets the parent use one Telegram bot on the Policy Server for all paired PCs: it gets the alerts and the Grace Requests of each PC, answers them, and acts on a PC, while the PC keeps enforcing its last applied policy.

## Requirements

### Requirement: One bot token on the server, kept secret
The server SHALL accept a bot token only from an Admin Session, and only after the Telegram Bot API confirms it. The token SHALL be write-only: no response, log line, audit entry, Policy Revision or Server Command SHALL contain it. The web admin SHALL show only that a bot is set, the bot name, and the last error.

#### Scenario: Set the token
- **WHEN** the parent enters a valid bot token in the Telegram card of the server web admin
- **THEN** the server saves it, the card shows the bot name, and no answer of the server contains the token

#### Scenario: Invalid token
- **WHEN** the parent enters a token that the Telegram Bot API refuses
- **THEN** the server saves nothing and the card shows a German error

#### Scenario: Token not in the log
- **WHEN** the server polls Telegram and sends messages for one day
- **THEN** no line of the container log contains the token

### Requirement: One Parent Chat, bound with a one-time code
The server SHALL bind a Parent Chat only through a Chat Binding Code from the web admin: the parent sends `/start <code>` to the bot from a private chat. A code SHALL be valid one time and for 10 minutes. The server SHALL accept at most 20 wrong codes in one hour. A new binding SHALL replace the old one. The server SHALL never bind a group chat or a chat id that a client types.

#### Scenario: Bind the chat
- **WHEN** the parent makes a code in the web admin and sends `/start <code>` to the bot within 10 minutes from a private chat
- **THEN** the server binds this chat, answers in German that the chat is connected, and the card shows the chat

#### Scenario: Group chat
- **WHEN** a member of a group chat sends `/start <code>` with a valid code
- **THEN** the server binds no chat and the code stays valid

#### Scenario: Expired code
- **WHEN** the parent sends a code 11 minutes after the web admin made it
- **THEN** the server binds no chat

### Requirement: Only the Parent Chat controls the bot
The server SHALL act on a command, a text answer or a button tap only from the bound Parent Chat. It SHALL answer a button tap from another chat with "Nicht erlaubt." and SHALL ignore other messages, except a `/start` with a code.

#### Scenario: Tap from another chat
- **WHEN** a Telegram user in another chat sends the callback of an approval button
- **THEN** the server changes nothing and the Grace Request stays open

### Requirement: One poller for the token
The server SHALL poll the Telegram Bot API with long polling and SHALL keep the offset of the last update, so a restart handles no update two times. If Telegram answers 409 because another process polls the same token, the server SHALL show this error in the web admin, SHALL try again after a delay of at least 60 seconds, and SHALL change no data.

#### Scenario: Second poller
- **WHEN** a PC in Local Mode polls the same bot token as the server
- **THEN** the Telegram card of the server shows in German that another program polls this bot

#### Scenario: Restart of the container
- **WHEN** the parent taps an approval button and the container restarts before its next poll
- **THEN** the server applies the approval one time only

### Requirement: Telegram texts of the server are German
Each message, button, callback answer and error of the bot SHALL be German. The bot SHALL offer no language choice. A text for the child that a Request Decision causes SHALL be rendered on the PC in its Language Preset.

#### Scenario: Help
- **WHEN** the parent sends `/help` in the Parent Chat
- **THEN** the bot answers with a German list of its commands

### Requirement: Data from a device is shown only as text
The server SHALL treat each value from a device as untrusted data: user names, the machine name, exe names, window titles, paths and the reason text of the child. It SHALL escape each value in a message, SHALL limit its length, and SHALL never put it in the data of a button. A value SHALL never change which command the server runs.

#### Scenario: Markup in an exe name
- **WHEN** a Parent Alert names an exe whose name contains Telegram markup and a link
- **THEN** the message shows the name as plain text and has no link from it

#### Scenario: Command text in the reason of the child
- **WHEN** the reason of a Grace Request is "/break" or contains the text of a button
- **THEN** the bot shows the text in the card and runs nothing

### Requirement: Each message names its device
Each Parent Alert, each Grace Request card and each answer about a device SHALL name the device with its name in the server web admin.

#### Scenario: Two PCs
- **WHEN** two PCs are paired and the child signs in on the second one
- **THEN** the sign-in notice names the second PC

### Requirement: Parent Alerts from a device
The server SHALL accept a Parent Alert only from a signed device request with a kind from a fixed list. It SHALL send each alert one time only by its alert id, render its German text from the template of its kind, and show the event time and the send time if the send is more than 60 seconds late. It SHALL accept at most 60 alerts from one device in one hour.

#### Scenario: Sign-in notice
- **WHEN** the child signs in on a PC in Server Mode with the sign-in notice on
- **THEN** the Parent Chat gets the German sign-in notice with the name of the PC within 30 seconds while the server and Telegram are reachable

#### Scenario: Same alert two times
- **WHEN** the PC sends the same alert id a second time after a lost answer
- **THEN** the Parent Chat gets the alert one time

#### Scenario: Too many alerts
- **WHEN** a device sends 61 alerts in one hour
- **THEN** the server sends 60 of them and one German notice that it holds back the alerts of this PC

### Requirement: Alerts wait while Telegram is not available
The server SHALL keep an alert that it could not send, because no bot or no Parent Chat is set or Telegram is not reachable, and SHALL send it later. It SHALL delete an alert that it could not send in 7 days.

#### Scenario: Bot set up later
- **WHEN** a paired PC sends alerts before the parent sets up the bot, and the parent binds the chat 2 hours later
- **THEN** the Parent Chat gets these alerts with their event times

### Requirement: Grace Request cards
For each Grace Request from a device, the server SHALL send one card to the Parent Chat with the user, the device, the request and the reason of the child, and the buttons of the PC bot: minutes to approve or "only this day" and "each week" for a schedule change, and "Ablehnen" with the reason presets and a custom reason.

#### Scenario: Request for more time
- **WHEN** the child asks for 30 more minutes on a PC in Server Mode
- **THEN** the Parent Chat gets a card with the buttons "+30", "+15" and "Ablehnen"

### Requirement: An approval of minutes becomes a Bonus Grant
If the parent approves minutes, the server SHALL add a Bonus Grant with these minutes for the user and the day of the request, make a new Policy Revision, and make a Request Decision for the device. It SHALL do this one time only for each request.

#### Scenario: Approve 30 minutes
- **WHEN** the parent taps "+30" on the card of a pending request and the PC is connected
- **THEN** the PC enforces 30 more minutes within 60 seconds, and the card shows the approval

#### Scenario: Second tap
- **WHEN** the parent taps an approval button of a request that is already answered
- **THEN** the server adds no Bonus Grant and the bot answers that the request is already answered

### Requirement: An approval of a schedule change goes into the policy
If the parent approves a schedule change, the server SHALL write a schedule exception for the day ("only this day") or a day schedule for the weekday ("each week") for that user and device, with the checks of the web admin, make a new revision, and make a Request Decision. It SHALL refuse a day that is past in the Control Time Zone of the device.

#### Scenario: Approve for this day
- **WHEN** the parent taps "only this day" on a schedule-change card for tomorrow
- **THEN** the policy of that device has a schedule exception for tomorrow, and the PC enforces it after the apply

#### Scenario: Day already past
- **WHEN** the parent taps "only this day" for a day that is past on the device
- **THEN** the policy does not change, the request stays open, and the bot answers in German that the day is past

### Requirement: A decline sends the reason to the PC
If the parent declines, the server SHALL make a Request Decision with the number of the reason preset or the custom reason text of the parent, at most 200 characters. It SHALL change no policy.

#### Scenario: Decline with a preset
- **WHEN** the parent selects "Ablehnen" and "Erst Hausaufgaben"
- **THEN** the PC gets a decline with the preset number, and the child sees the reason in the Language Preset of the PC

### Requirement: Request Decisions wait for the device
The server SHALL sign each Request Decision with the Server Signing Key, with an id, the Device ID and the id of the request on the PC. It SHALL deliver it on the poll connection until the device confirms it, but at most 7 days.

#### Scenario: PC offline at the answer
- **WHEN** the PC is offline, the parent approves 30 minutes, and the PC comes back 1 hour later on the same day
- **THEN** the PC applies the Bonus Grant and the decision, and the child sees the bonus message

### Requirement: Device selection with more than one device
If more than one device is paired and a command concerns a device, the bot SHALL first show one button for each device that is not removed, and SHALL run the command for the selected device. With one device it SHALL run the command at once.

#### Scenario: Status with two PCs
- **WHEN** two PCs are paired and the parent sends `/status`
- **THEN** the bot shows a button for each PC and a button "Alle", and answers for the selected PC

### Requirement: Status from the server data
`/status` SHALL show for each selected device: online or the time of its last contact, the applied and the newest revision, and for each Restricted User today's minutes, the limit and the Bonus Minutes from the last day summary, and the open Grace Requests.

#### Scenario: Offline PC
- **WHEN** a PC made no contact for 3 hours and the parent sends `/status` for it
- **THEN** the bot shows the time of the last contact and the summary that the server has

### Requirement: Break buttons end only their Break
The Break start notice of a device SHALL have a button that sends `end_break` with the start time of that Break. `/break` SHALL list the Breaks that the server knows from the start notices with a planned end in the future. The PC SHALL end only a Break with the same start time.

#### Scenario: Old button
- **WHEN** the parent taps the button of a Break that already ended while a later Break of the same user runs
- **THEN** the later Break continues and the bot answers that this Break already ended

### Requirement: The lock button of the administrator sign-in alert
The administrator sign-in alert SHALL have the buttons "Das bin ich" and "Nicht ich — PC sperren". "Nicht ich — PC sperren" SHALL send the Server Command `security_lock` for the session of the alert.

#### Scenario: Lock after an unknown administrator sign-in
- **WHEN** the PC is connected and the parent taps "Nicht ich — PC sperren" within 2 minutes of the alert
- **THEN** the PC locks the session and the console session at once, and the bot shows that the PC is locked

### Requirement: Actions on an offline device
For a button or a command that sends a Server Command, the bot SHALL show the result of the PC. If the command expires before the PC gets it, the bot SHALL answer in German that the PC was not reachable and nothing happened.

#### Scenario: Lock of an offline PC
- **WHEN** the PC is offline and the parent taps "Nicht ich — PC sperren"
- **THEN** after 2 minutes the bot answers that the PC was not reachable and was not locked

### Requirement: Live functions are not available in Server Mode
The bot SHALL answer `/capture` and `/ask` with a German text that these functions are not available for a PC in Server Mode yet. It SHALL send no request to a device for them.

#### Scenario: Capture
- **WHEN** the parent sends `/capture` in the Parent Chat
- **THEN** the bot answers with the German text and no PC makes a screen capture

### Requirement: A device offers its bot token
The server SHALL accept a Bot Offer only in a signed device request, only while it has no bot token and no open offer, and only after the Telegram Bot API confirms the token. It SHALL use the offered token only after the parent confirms the offer in the web admin. It SHALL delete an offer that the parent rejects or does not confirm in 24 hours.

#### Scenario: Offer and confirm
- **WHEN** a paired PC offers its bot token, and the parent selects "Übernehmen" in the web admin
- **THEN** the server uses the bot, and the card asks the parent to bind the Parent Chat

#### Scenario: Server already has a bot
- **WHEN** a paired PC offers a bot token and the server has a bot token
- **THEN** the server refuses the offer and keeps its bot

### Requirement: Telegram never changes a limit by itself
A failure of Telegram, of the server or of a device SHALL never approve a request, add a Bonus Grant or change the policy. No answer through the bot SHALL close or kill a program of the child.

#### Scenario: Telegram not reachable
- **WHEN** Telegram is not reachable for one hour while a Grace Request is open
- **THEN** the request stays open and the limits of the PC do not change

### Requirement: Approval with a later end on the server card
Each approval of minutes on a Grace Request card of the server SHALL apply the requirement "Each grant of today moves today's end when the time does not fit" of `today-overrides`: for a request of today, the tap makes the Bonus Grant, the schedule exception of today with the Fitting End of the tap if it is later than today's end, one Policy Revision and the Request Decision `approved_minutes`, in one transaction. The card SHALL have no extra row.

#### Scenario: Values of the server
- **WHEN** the server makes the card or handles a tap
- **THEN** it computes the Fitting End from the policy of the device, the Control Time Zone of the PC and the last usage day that the PC sent, before it adds the Bonus Grant

#### Scenario: Tap
- **WHEN** the parent taps "✅ +30 Min. (bis 20:30)"
- **THEN** one Policy Revision has the Bonus Grant and the exception with the end 20:30, the PC gets an `approved_minutes` decision, and the card says "✅ Erlaubt: +30 Min. und heute bis 20:30 Uhr"

#### Scenario: Old card
- **WHEN** the parent taps the extra row of a card from before the update
- **THEN** the server approves the requested minutes with the rule of a plain tap

#### Scenario: Refused policy
- **WHEN** the change gives a policy that the PC refuses
- **THEN** nothing changes and the request stays open

### Requirement: The server card shows the end of each approval
Each approval button whose time does not fit before today's end SHALL show the end at the time of the card, and the card SHALL then have the line about today's end.

#### Scenario: Server card
- **WHEN** the PC sends a request for 30 minutes at 19:30, today's end is 20:00, 30 minutes are left and the Break Rule is off
- **THEN** the card shows "✅ +30 Min. (bis 20:30)", "✅ +15 Min. (bis 20:15)" and "❌ Ablehnen", each in its own row, and the line about today's end

#### Scenario: Time fits
- **WHEN** the time of an option fits before today's end
- **THEN** its button is "✅ +30 Min. erlauben" and a tap makes no exception

### Requirement: The command /heute of the server bot
The bot of the Policy Server SHALL answer `/heute` from the Parent Chat with one message for each Restricted User of the chosen device (the device selection of `/status` applies): today's end, the breaks state, and the buttons "🌙 +30 Min.", "🌙 +60 Min.", "🌙 Kein Ende heute", and "☕ Pausen heute aus" or "☕ Pausen wieder an". A tap changes the policy, makes a Policy Revision and edits the message with the result.

#### Scenario: Bedtime button
- **WHEN** the parent taps "🌙 +60 Min." for a child with today's end 20:00
- **THEN** the policy has the exception of today with the end 21:00 and the message says "Heute bis 21:00 Uhr"

#### Scenario: PC without the feature
- **WHEN** the PC does not report `breaks_off_today`
- **THEN** the message has no breaks button and says that the PC needs an update

#### Scenario: Offline PC
- **WHEN** the PC was not seen in the last 2 minutes
- **THEN** the message says that the PC gets the change at its next contact
