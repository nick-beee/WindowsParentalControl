# child-messages Specification

## Purpose
Sets the language of the texts that the Restricted User sees from the service, the Session Agent and the child request page, keeps the texts that the parent edited, and makes German the default of a new install.

## Requirements

### Requirement: Language Presets
The system SHALL have the Language Presets "de" (German), "en" (English) and "id" (Indonesian). Each preset SHALL have a text for each child message key, for each fixed session message, for each text of the Session Agent and for each text of the child request page. The text of a key SHALL have the same placeholders in each preset, for example `{minutes}`, `{curfew_end}` and `{name}`.

#### Scenario: Same placeholders
- **WHEN** the "en" text of `msg_curfew_warn` has the placeholders `{curfew_end}` and `{minutes}`
- **THEN** the "de" and the "id" texts of `msg_curfew_warn` have the same two placeholders and no other placeholder

#### Scenario: German warning
- **WHEN** the preset is "de" and 5 minutes of the daily Allowance Time remain
- **THEN** the child gets the message "Deine Bildschirmzeit für heute ist in 5 Minuten um. Speichere jetzt, was du gerade machst."

### Requirement: Word forms for a number
A text SHALL use the correct word form for a number of minutes, seconds, hours or requests. A placeholder of the form `{name|one|other}` SHALL give the text `one` when the value of `name` is 1, and the text `other` for each other value. The placeholder `{name}` SHALL give the number. The Indonesian texts SHALL use one word form, because Indonesian has no plural form after a number.

#### Scenario: One minute in German
- **WHEN** the preset is "de" and 1 minute of the daily Allowance Time remains
- **THEN** the child gets the message "Deine Bildschirmzeit für heute ist in 1 Minute um. Speichere jetzt, was du gerade machst."

#### Scenario: One minute in English
- **WHEN** the preset is "en" and 1 minute of the daily Allowance Time remains
- **THEN** the child gets the message "You have 1 minute of daily screen time remaining. Please save your work."

#### Scenario: Indonesian
- **WHEN** the preset is "id" and 1 or 5 minutes of the daily Allowance Time remain
- **THEN** the message says "1 menit" or "5 menit"

### Requirement: German is the default of a new install
When the database has no Language Preset, the system SHALL apply the preset "de" with the rule of a preset switch: it SHALL store "de" and write the German text of each child message key whose stored text is missing, empty or equal to a default text. The WPF Admin SHALL NOT ask for a language at its first start.

#### Scenario: New install
- **WHEN** the service starts with a new, empty database
- **THEN** the stored Language Preset is "de"
- **AND** each child message key has its German text

#### Scenario: Install without a preset row
- **WHEN** an earlier install has no Language Preset but has the Indonesian default text of `msg_category_warn`
- **THEN** the system sets the preset "de" and replaces that text with the German default text

#### Scenario: First start of the WPF Admin
- **WHEN** the parent starts the WPF Admin for the first time
- **THEN** the WPF Admin shows no language question

### Requirement: An update keeps the preset and the edited texts
When the database already has a Language Preset, an update of the program SHALL NOT change the preset and SHALL NOT change a text that the parent edited. A stored text that is equal to a default text of an earlier program version SHALL get the current default text of the stored preset.

#### Scenario: Indonesian install after the update
- **WHEN** an install with the preset "id" gets this version
- **THEN** the preset stays "id" and each stored text stays the same

#### Scenario: English install with an earlier default text
- **WHEN** an install with the preset "en" has the earlier default text "You have {minutes} minutes of daily screen time remaining. Please save your work." and gets this version
- **THEN** the preset stays "en"
- **AND** `msg_limit_warn` has the current "en" default text with the word forms of `{minutes}`

#### Scenario: Edited English text after the update
- **WHEN** an install with the preset "en" has an edited `msg_remote_lock` and gets this version
- **THEN** `msg_remote_lock` stays the same

### Requirement: A preset switch keeps the edited texts
When the parent applies a Language Preset, the system SHALL store the preset. For each child message key, it SHALL write the text of the new preset only if the stored text is empty, is equal to the default text of a preset, or is equal to a default text of an earlier program version. It SHALL keep each other text. The same rule SHALL apply to the list of prompt reasons.

#### Scenario: Unedited text
- **WHEN** the preset is "id", the stored `msg_limit_reached` is the Indonesian default, and the parent applies "de"
- **THEN** `msg_limit_reached` has the German default text

#### Scenario: Edited text
- **WHEN** the parent changed `msg_remote_lock` to "Abendessen!" and then applies "de"
- **THEN** `msg_remote_lock` stays "Abendessen!"

### Requirement: A missing text uses the default of the current preset
When the stored text of a child message key is empty or missing, the system SHALL use the default text of the current Language Preset for that key only. It SHALL NOT change the text of another key.

#### Scenario: One empty text
- **WHEN** `msg_bonus_granted` is empty, the parent edited `msg_remote_lock`, and the parent grants 15 Bonus Minutes
- **THEN** the child gets the default bonus text of the current preset with 15 minutes
- **AND** `msg_remote_lock` keeps the text of the parent

### Requirement: Category names follow the preset
In a child message, the `{name}` and `{category}` placeholders of an App Category SHALL show the name of the category in the language of the preset. With "de", the names SHALL be Spiele, Videos, Soziale Medien, Lernen, Kreativ, System and Sonstiges. With "en" and "id", the names SHALL be Games, Video, Social, Study, Creative, System and Unknown. The name of an app SHALL stay as it is.

#### Scenario: German category name
- **WHEN** the preset is "de" and the Games programs are suspended
- **THEN** the message names "Spiele", not "Games"

#### Scenario: App name
- **WHEN** the preset is "de" and 5 minutes of the App Limit of Minecraft remain
- **THEN** the warning names "Minecraft"

### Requirement: Fixed session messages follow the preset
The session messages that the service sends with a fixed text SHALL use the Language Preset. These are the logon banner, the titles of the warnings, the countdown text of a remote lock, the text when the parent ends the session, the text of an approved Bonus Minutes request, of an approved schedule exception, of an approved weekly schedule, of a declined request, the title of a parent message, and the decline reasons that the parent picks in Telegram, because the child sees these reasons.

#### Scenario: Remote lock in German
- **WHEN** the preset is "de" and the parent locks the session with a countdown of 15 seconds
- **THEN** the popup ends with "(Der Computer wird in 15 Sekunden gesperrt.)"

#### Scenario: Declined request in German
- **WHEN** the preset is "de" and the parent declines a request with the reason "Erst Hausaufgaben"
- **THEN** the child gets the message "Deine Eltern haben deine Anfrage abgelehnt: „Erst Hausaufgaben“"

#### Scenario: Decline reason from Telegram
- **WHEN** the preset is "de" and the parent declines a request with the first decline reason in Telegram
- **THEN** the child gets the message "Deine Eltern haben deine Anfrage abgelehnt: „Mach zuerst deine Hausaufgaben.“"

### Requirement: The Session Agent follows the preset
The service SHALL send the Language Preset in the status answer of the Agent Channel. The Session Agent SHALL show each of its texts (widget, tray menu, prompt dialog, full-screen settings) in that preset, and "de" before the first response or without a preset. A text that the parent or the child typed SHALL stay as it is.

#### Scenario: German widget
- **WHEN** the preset is "de" and the Restricted User signs in
- **THEN** the widget shows "RESTZEIT HEUTE" and the button "🎮 Mehr Zeit wünschen"

#### Scenario: German prompt dialog
- **WHEN** the preset is "de" and the parent sends an urgent prompt
- **THEN** the dialog shows the title "🚨 WICHTIGE NACHRICHT VON DEINEN ELTERN" and the buttons "✅ Ja / Okay" and "❌ Nein"
- **AND** the message of the parent stays as the parent typed it

#### Scenario: Preset switch while the agent runs
- **WHEN** the agent shows German texts and the parent applies "id"
- **THEN** the widget shows "SISA WAKTU HARI INI" after the next status poll

### Requirement: The child request page follows the preset
The child request page (`/request`) SHALL show each of its texts in the language of the Language Preset, with the `lang` attribute of the preset. This includes the day names of the schedule strip, the status of the last request, and the error and success messages of `/api/request`. The page SHALL read the preset on the server and SHALL NOT take a language from the request. A text that the child or the parent typed SHALL stay as it is and SHALL stay escaped.

#### Scenario: German request page
- **WHEN** the preset is "de" and the child opens `/request` on a Monday
- **THEN** the page shows "Deine Restzeit heute", the day "Montag (heute)" and the option "+15 Minuten"

#### Scenario: German success message
- **WHEN** the preset is "de" and the child asks for 15 more minutes
- **THEN** the page shows "Deine Anfrage für +15 Minuten ist bei deinen Eltern."

### Requirement: Telegram texts for the parent
A Telegram text for the parent that has an Indonesian and an English version SHALL be Indonesian when the Language Preset is "id", and English for each other preset. This change adds no German Telegram text.

#### Scenario: German preset
- **WHEN** the preset is "de" and the child signs in
- **THEN** the parent gets the sign-in notification in English

### Requirement: The widget shows the Lock Reason
While the session of the Restricted User is locked, the widget and the tray tooltip of the Session Agent SHALL show the text of the Lock Reason in the Language Preset. Only the text of a Break SHALL say "Pause". A locked session without a known reason in the status answer SHALL show the text of another lock.

#### Scenario: Break ends at the Schedule Window end
- **WHEN** the preset is "de", the Schedule Window ends at 20:00, a Break of 10 minutes starts at 19:55, and the session stays locked after 20:00
- **THEN** after 20:00 the widget shows "🌙 Gesperrt (keine Computerzeit)" and not "⏸ Gesperrt (Pause)"

#### Scenario: Running Break
- **WHEN** the preset is "de" and a Break runs inside the Schedule Window with Allowance Time left
- **THEN** the widget shows "⏸ Gesperrt (Pause)"

#### Scenario: Allowance Time ends during a Break
- **WHEN** the preset is "de", a Break runs, and the parent lowers the daily limit below the used minutes
- **THEN** the widget shows "⏸ Gesperrt (Zeit für heute um)"

#### Scenario: Other lock
- **WHEN** the preset is "de" and the child locks the session inside the Schedule Window with Allowance Time left and no Break
- **THEN** the widget shows "⏸ Gesperrt (Zeit läuft nicht)"

### Requirement: The service decides the Lock Reason live
The status answer of the Agent Channel SHALL give the Lock Reason of a locked session. The service SHALL decide it from its own state at the time of each status answer, never from the state at the time of the lock and never from data of the Session Agent. The priority SHALL be: outside the Schedule Window, then no Allowance Time left, then a running Break, then another lock.

#### Scenario: Reason after the end of a Break
- **WHEN** a Break locked the session at 19:55 and the Schedule Window ended at 20:00
- **THEN** a status answer at 20:01 gives the Lock Reason of the Schedule Window, not of the Break

#### Scenario: Unlocked session
- **WHEN** the session is unlocked outside the Schedule Window during a Lock Deferral
- **THEN** the status answer gives no Lock Reason

### Requirement: The web admin edits the request limit, the warning intervals and the Language Preset
The settings dialog of the web admin SHALL show and change the request limit (`max_daily_requests`), the warning intervals (`alert_intervals`) and the Language Preset (`language_preset`), on the PC in Local Mode and on the Policy Server, with the same fields and the same rules. On the Policy Server a change of these values SHALL make a new Policy Revision for each device that is not removed, and the revision SHALL carry the new values.

#### Scenario: Raise the request limit on the server
- **WHEN** a PC is in Server Mode, the request limit is 1, and the parent sets it to 3 in the server web admin
- **THEN** the server makes a new Policy Revision with `max_daily_requests` "3"
- **AND** after the PC applies it, the child can send a second request on the same day

### Requirement: Values of the request limit, the warning intervals and the Language Preset
Both hosts SHALL accept these values and SHALL store them in the forms of the Admin app. The request limit SHALL be a whole number from 0 to 100; 0 SHALL mean no request. The warning intervals SHALL be whole minutes from 1 to 1440, separated by commas, at most 10 values, stored without spaces and empty entries; an empty list SHALL mean no warning. The Language Preset SHALL be "de" or "en".

#### Scenario: Warning intervals with spaces
- **WHEN** the parent saves the warning intervals " 10, 5 ,1,"
- **THEN** the host stores "10,5,1"

#### Scenario: No warnings
- **WHEN** the parent saves an empty list of warning intervals
- **THEN** the host stores an empty value and the child gets no warning before the end of the time

#### Scenario: No Indonesian preset
- **WHEN** a request sets the Language Preset "id"
- **THEN** the host answers 400 and the preset does not change

### Requirement: The dialog shows the values that the service uses
Without a stored value, the dialog SHALL show the value that the service uses: 1 request, "15,5,1" and "de". For a stored value that does not follow the rules, the dialog SHALL show the part that the service uses, so that a save without a change is accepted.

#### Scenario: Older stored value
- **WHEN** the stored warning intervals are "abc,10,0,5"
- **THEN** the dialog shows "10,5", and a save of the dialog without a change is accepted

### Requirement: A refused settings save changes nothing
A host SHALL refuse a settings save with a value outside the rules with status 400 and a German error. It SHALL then change no setting of that save, and the Policy Server SHALL make no Policy Revision.

#### Scenario: Bad value
- **WHEN** the parent saves the request limit -1 and a changed Telegram setting in one save
- **THEN** the host answers 400 with a German error
- **AND** the Telegram setting and the request limit do not change

### Requirement: A preset switch in the web admin keeps the edited texts
A switch of the Language Preset in the web admin SHALL follow the requirement "A preset switch keeps the edited texts", after the host stores the texts of the same save. On the Policy Server the next Policy Revision SHALL carry the preset and the switched texts.

#### Scenario: Preset switch on the server
- **WHEN** the preset is "de", the parent edited `msg_break_warn`, and the parent selects "en" in the server web admin
- **THEN** the next Policy Revision has the preset "en", the English default of each unedited child text, and the edited `msg_break_warn`
