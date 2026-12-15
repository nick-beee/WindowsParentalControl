# telegram-menu Specification

## Purpose
The Telegram bots give the parent a command list in the Telegram menu and a Parent Menu with inline buttons for the frequent actions: the status, a grant of minutes, the Bedtime Extension, Breaks Off Today, the lock of the parent and the end of a Break. It applies to the bot of the Policy Server and to the PC bot in Local Mode.

## Requirements

### Requirement: The bot sets its command list for the Parent Chat
At its start, and after each new token or new binding of the chat, the bot SHALL set its command list with German descriptions for the scope of the Parent Chat only (server: the bound Parent Chat; PC bot in Local Mode: the configured chat), and SHALL set the menu button of that chat to the command list. The bot SHALL NOT set a list for other chats. In Server Mode the PC SHALL make no such call.

#### Scenario: Binding of the Parent Chat
- **WHEN** the parent binds a private chat with a valid Chat Binding Code
- **THEN** the server sets the command list for the scope of that chat and the menu button of that chat to the commands

#### Scenario: New binding
- **WHEN** a new chat replaces the bound Parent Chat
- **THEN** the server sets the list for the new chat and removes the list of the old chat

#### Scenario: Server Mode
- **WHEN** the PC is in Server Mode
- **THEN** the PC sends no command list to Telegram

### Requirement: The commands of the list
The list SHALL be `/menu`, `/status`, `/zeit`, `/schlafenszeit`, `/pausen`, `/sperren`, `/break` and `/help`, in this order. The PC bot SHALL add `/ask` and `/capture`. Each description SHALL be German.

#### Scenario: Server list
- **WHEN** the server sets its list
- **THEN** the list has the eight commands and no `/ask` and no `/capture`

### Requirement: A failed list call does not stop the bot
A failure of the calls of the command list SHALL NOT stop the poll of updates. The bot SHALL try the calls again later.

#### Scenario: Telegram refuses the list
- **WHEN** Telegram answers the call of the command list with an error
- **THEN** the bot handles the updates as before and tries the call again later

### Requirement: The Parent Menu
`/menu`, and `/start` without a code from the Parent Chat, SHALL show one message with the buttons "📊 Status", "➕ Zeit geben", "🌙 Schlafenszeit", "⏸ Pausen heute aus" and "🔒 PC sperren". While a Break runs (server: a Break of a not removed PC that the server knows from its start notice; PC bot: a Break or a Category Break), the menu SHALL also show "⏹ Pause beenden". All texts and buttons SHALL be German.

#### Scenario: Menu
- **WHEN** the parent sends `/menu` in the Parent Chat and no Break runs
- **THEN** the bot sends one message with the five buttons and no "⏹ Pause beenden"

#### Scenario: Start of a bound chat
- **WHEN** the parent sends `/start` without a code in the bound Parent Chat
- **THEN** the bot shows the Parent Menu

#### Scenario: Running Break
- **WHEN** a Break of the child runs and the parent sends `/menu`
- **THEN** the menu also shows "⏹ Pause beenden"

### Requirement: A tap edits the menu message
A tap on a button of the Parent Menu SHALL change the same message (its text and its buttons) and SHALL NOT send a new message. Each sub-menu SHALL have a button "Zurück" that shows the main menu again in the same message. The bot SHALL answer each tap.

#### Scenario: Sub-menu
- **WHEN** the parent taps "🌙 Schlafenszeit" for a PC with one child
- **THEN** the same message shows today's end of the child and the buttons "+30 Min.", "+60 Min.", "Kein Ende heute" and "Zurück"

#### Scenario: Back
- **WHEN** the parent taps "Zurück" in a sub-menu
- **THEN** the same message shows the main menu

### Requirement: The menu asks for the PC and for the child
If a menu action concerns one PC and more than one PC is paired and not removed, the server bot SHALL first show one button for each PC. If an action concerns one child and the PC has more than one Restricted User, the bot SHALL then show one button for each Restricted User. With one PC or one child it SHALL skip the choice. For "📊 Status" with more than one PC the choice SHALL also have "Alle".

#### Scenario: Two children
- **WHEN** the PC has two Restricted Users and the parent taps "➕ Zeit geben"
- **THEN** the message shows one button for each child and "Zurück"

#### Scenario: Two PCs
- **WHEN** two PCs are paired and the parent taps "🔒 PC sperren"
- **THEN** the message shows one button for each PC and "Zurück", and then the children of the chosen PC

### Requirement: The actions of the sub-menus
The sub-menus SHALL run the existing actions with their rules: "🌙 Schlafenszeit" runs the Bedtime Extension, "⏸ Pausen heute aus" sets Breaks Off Today on or off, "🔒 PC sperren" runs the lock of the parent, and "⏹ Pause beenden" shows the end buttons of the running Breaks.

#### Scenario: Bedtime
- **WHEN** today's end of the child is 20:00 and the parent taps "+30 Min." in "🌙 Schlafenszeit"
- **THEN** today's end is 20:30 and the message shows "Heute bis 20:30 Uhr"

#### Scenario: Refused bedtime
- **WHEN** today's end of the child is 23:59 and the parent taps "+30 Min."
- **THEN** nothing changes and the message shows the German refusal

### Requirement: The grant of the sub-menu "➕ Zeit geben"
The sub-menu "➕ Zeit geben" SHALL give +15, +30 or +60 Bonus Minutes for today (server: a Bonus Grant with a new revision) and SHALL move today's end by the requirement "Each grant of today moves today's end when the time does not fit" of `today-overrides` (server: in the same revision).

#### Scenario: No message to the child for a grant
- **WHEN** the parent gives +30 minutes in the menu
- **THEN** the child gets no bonus message, as for a grant from the server web admin; if the grant moved today's end, the child gets the message of the later end

### Requirement: The result of a sub-menu action
After an action the message SHALL show the result and a button "Zurück". The result of a grant SHALL name today's new end when the grant moved it.

#### Scenario: Grant
- **WHEN** the parent taps "➕ Zeit geben" and then "+30 Min." for a child whose time fits before today's end
- **THEN** the child gets 30 Bonus Minutes for today and the message shows "✅ +30 Min. für heute gegeben." and "Zurück"

#### Scenario: Grant that moves the end
- **WHEN** it is 19:30, 30 minutes are left, today's end is 20:00, the Break Rule is off and the parent taps "+30 Min." in "➕ Zeit geben"
- **THEN** today's end is 20:30 and the message shows "✅ +30 Min. für heute gegeben. Heute bis 20:30 Uhr."

### Requirement: The breaks sub-menu needs the feature
The breaks sub-menu SHALL show "Pausen wieder an" if Breaks Off Today is on today, else "Pausen heute aus". For a PC without the Policy Feature `breaks_off_today` it SHALL show no button and a German hint that the PC needs an update.

#### Scenario: Old PC
- **WHEN** the PC does not report `breaks_off_today` and the parent taps "⏸ Pausen heute aus"
- **THEN** the message shows the hint and only "Zurück"

### Requirement: The lock of the menu is the lock of the parent
"🔒 PC sperren" SHALL lock each session of the chosen child with the countdown of 15 seconds and the default lock text (server: the Server Command `lock`). It SHALL NOT lock the console session of another user and SHALL NOT close a program.

#### Scenario: Lock
- **WHEN** the child is signed in and the parent confirms "🔒 PC sperren"
- **THEN** the child sees the countdown of 15 seconds, the session locks after it, and no program of the child closes

#### Scenario: Lock of a child that is not signed in
- **WHEN** the child has no session and the parent confirms "🔒 PC sperren"
- **THEN** nothing locks and the message says in German that the child is not signed in

#### Scenario: Lock of an offline PC
- **WHEN** the PC is offline and the parent confirms "🔒 PC sperren" in the server menu
- **THEN** after the expiry of the command the message says that the PC was not reachable and nothing happened

### Requirement: Strong actions ask for a confirmation
"🔒 PC sperren" and "Kein Ende heute" in the Parent Menu SHALL first show a German question with "Ja" and "Zurück". Only "Ja" SHALL run the action. A second tap on the same "Ja" SHALL run nothing.

#### Scenario: Kein Ende heute
- **WHEN** the parent taps "Kein Ende heute"
- **THEN** today's end does not change and the message asks for a confirmation

#### Scenario: Double tap
- **WHEN** Telegram delivers two taps on the same "Ja" of the lock
- **THEN** the bot sends one lock only

### Requirement: Direct commands open a sub-menu
`/zeit`, `/schlafenszeit`, `/pausen` and `/sperren` from the Parent Chat SHALL send a new menu message at the first step of "➕ Zeit geben", "🌙 Schlafenszeit", "⏸ Pausen heute aus" or "🔒 PC sperren" (the choice of the PC or the child if one is necessary). `/heute`, `/break`, `/status` and `/help` SHALL keep their behaviour.

#### Scenario: /sperren
- **WHEN** the parent sends `/sperren` for a PC with one child
- **THEN** the bot sends the confirmation question of the lock

#### Scenario: Old command
- **WHEN** the parent sends `/heute`
- **THEN** the bot answers as before with one message for each Restricted User

### Requirement: Only the Parent Chat uses the menu
The bot SHALL show the Parent Menu and SHALL run a menu tap only for the Parent Chat (server: the bound Parent Chat; PC bot: the configured chat), with the same check as the approval buttons. A tap from another chat SHALL get "Nicht erlaubt." and SHALL change nothing. A `/menu` from another chat SHALL get no answer.

#### Scenario: Tap from another chat
- **WHEN** a user in another chat sends the callback data of a menu button
- **THEN** the bot answers "Nicht erlaubt." and changes nothing

### Requirement: Callback data of the menu
The callback data of each menu button SHALL be at most 64 bytes. It SHALL contain no name of a child, a PC or an administrator. The server bot SHALL keep the state of a menu on the server and SHALL accept only the options of the current state.

#### Scenario: Long names
- **WHEN** a PC and a child have names of 64 characters
- **THEN** the callback data of each menu button is at most 64 bytes

### Requirement: Old menus expire
A menu message SHALL be valid for 1 hour after its last change. Each change of a menu message SHALL make the buttons of its earlier state invalid. A tap on an invalid or expired menu SHALL run no action, SHALL answer with a short German note, and SHALL show a fresh main menu in the same message.

#### Scenario: Stale menu
- **WHEN** the parent taps a button of a menu message that the bot last changed 2 hours ago
- **THEN** nothing changes, the bot answers "Das Menü war veraltet. Hier ist es neu." and the message shows the main menu

#### Scenario: Earlier state
- **WHEN** the bot already changed a menu message to its result and a delayed tap on a button of its earlier state arrives
- **THEN** the bot runs no action and shows the main menu
