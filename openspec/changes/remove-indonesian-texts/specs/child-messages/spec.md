# Spec Delta

## MODIFIED Requirements

### Requirement: Language Presets
The system SHALL have the Language Presets "de" (German) and "en" (English). Each preset SHALL have a text for each child message key, for each fixed session message, for each text of the Session Agent and for each text of the child request page. The text of a key SHALL have the same placeholders in each preset, for example `{minutes}`, `{curfew_end}` and `{name}`. The system SHALL NOT have an Indonesian preset.

#### Scenario: Same placeholders
- **WHEN** the "en" text of `msg_curfew_warn` has the placeholders `{curfew_end}` and `{minutes}`
- **THEN** the "de" text of `msg_curfew_warn` has the same two placeholders and no other placeholder

#### Scenario: German warning
- **WHEN** the preset is "de" and 5 minutes of the daily Allowance Time remain
- **THEN** the child gets the message "Deine Bildschirmzeit für heute ist in 5 Minuten um. Speichere jetzt, was du gerade machst."

#### Scenario: Unknown preset value
- **WHEN** the stored preset is "id"
- **THEN** the service, the Session Agent and the child request page use the texts of "de"

### Requirement: Word forms for a number
A text SHALL use the correct word form for a number of minutes, seconds, hours or requests. A placeholder of the form `{name|one|other}` SHALL give the text `one` when the value of `name` is 1, and the text `other` for each other value. The placeholder `{name}` SHALL give the number.

#### Scenario: One minute in German
- **WHEN** the preset is "de" and 1 minute of the daily Allowance Time remains
- **THEN** the child gets the message "Deine Bildschirmzeit für heute ist in 1 Minute um. Speichere jetzt, was du gerade machst."

#### Scenario: One minute in English
- **WHEN** the preset is "en" and 1 minute of the daily Allowance Time remains
- **THEN** the child gets the message "You have 1 minute of daily screen time remaining. Please save your work."

#### Scenario: Indonesian
- **WHEN** the stored preset is the removed preset "id" and 1 minute of the daily Allowance Time remains
- **THEN** the child gets the German message with "1 Minute", not an Indonesian text

### Requirement: An update keeps the preset and the edited texts
When the database has the Language Preset "de" or "en", an update of the program SHALL NOT change the preset and SHALL NOT change a text that the parent edited. A stored text that is equal to a default text of an earlier program version, also an earlier Indonesian default text, SHALL get the current default text of the stored preset. When the database has another preset value, for example the removed preset "id", the system SHALL store "de" at the start and SHALL apply the rule of a preset switch to "de": each unedited text, also an earlier Indonesian default text, SHALL get the German default text, and each text that the parent edited SHALL stay.

#### Scenario: Indonesian install after the update
- **WHEN** an install with the preset "id" and the earlier Indonesian default text of `msg_limit_reached` gets this version
- **THEN** the stored preset is "de"
- **AND** `msg_limit_reached` has the German default text

#### Scenario: Edited text of an Indonesian install
- **WHEN** an install with the preset "id" has an edited `msg_remote_lock` "Abendessen!" and gets this version
- **THEN** the stored preset is "de"
- **AND** `msg_remote_lock` stays "Abendessen!"

#### Scenario: English install with an earlier default text
- **WHEN** an install with the preset "en" has the earlier default text "You have {minutes} minutes of daily screen time remaining. Please save your work." and gets this version
- **THEN** the preset stays "en"
- **AND** `msg_limit_warn` has the current "en" default text with the word forms of `{minutes}`

#### Scenario: Edited English text after the update
- **WHEN** an install with the preset "en" has an edited `msg_remote_lock` and gets this version
- **THEN** `msg_remote_lock` stays the same

### Requirement: A preset switch keeps the edited texts
When the parent applies a Language Preset, the system SHALL store the preset. For each child message key, it SHALL write the text of the new preset only if the stored text is empty, is equal to the default text of a preset, is equal to a default text of an earlier program version, or is equal to an earlier Indonesian default text. It SHALL keep each other text. The same rule SHALL apply to the list of prompt reasons. The product SHALL recognize an earlier Indonesian default text by a fingerprint, not by the text.

#### Scenario: Unedited text
- **WHEN** the preset is "en", the stored `msg_limit_reached` is the English default, and the parent applies "de"
- **THEN** `msg_limit_reached` has the German default text

#### Scenario: Earlier Indonesian default text
- **WHEN** the stored list of prompt reasons is the earlier Indonesian default list with Windows line breaks, and the parent applies "de"
- **THEN** the list of prompt reasons has the German default list

#### Scenario: Edited text
- **WHEN** the parent changed `msg_remote_lock` to "Abendessen!" and then applies "de"
- **THEN** `msg_remote_lock` stays "Abendessen!"

### Requirement: Category names follow the preset
In a child message, the `{name}` and `{category}` placeholders of an App Category SHALL show the name of the category in the language of the preset. With "de", the names SHALL be Spiele, Videos, Soziale Medien, Lernen, Kreativ, System and Sonstiges. With "en", the names SHALL be Games, Video, Social, Study, Creative, System and Unknown. The name of an app SHALL stay as it is.

#### Scenario: German category name
- **WHEN** the preset is "de" and the Games programs are suspended
- **THEN** the message names "Spiele", not "Games"

#### Scenario: App name
- **WHEN** the preset is "de" and 5 minutes of the App Limit of Minecraft remain
- **THEN** the warning names "Minecraft"

### Requirement: The Session Agent follows the preset
The service SHALL send the Language Preset in the status answer of the Agent Channel. The Session Agent SHALL show each of its texts (widget, tray menu, prompt dialog, full-screen settings) in that preset, and "de" before the first response, without a preset or with an unknown preset. A text that the parent or the child typed SHALL stay as it is.

#### Scenario: German widget
- **WHEN** the preset is "de" and the Restricted User signs in
- **THEN** the widget shows "RESTZEIT HEUTE" and the button "🎮 Mehr Zeit wünschen"

#### Scenario: German prompt dialog
- **WHEN** the preset is "de" and the parent sends an urgent prompt
- **THEN** the dialog shows the title "🚨 WICHTIGE NACHRICHT VON DEINEN ELTERN" and the buttons "✅ Ja / Okay" and "❌ Nein"
- **AND** the message of the parent stays as the parent typed it

#### Scenario: Preset switch while the agent runs
- **WHEN** the agent shows German texts and the parent applies "en"
- **THEN** the widget shows "TIME LEFT TODAY" after the next status poll

### Requirement: Telegram texts for the parent
Each Telegram text for the parent SHALL be German, independent of the Language Preset. This includes each message, button, callback answer and caption of the bot, the `/help` text, the sign-in, sign-out and administrator sign-in notifications, the prompt answer notification, the `/status` answer, the Break texts, the alerts of the service (for example the Resume Lock, a sign-out that did not complete, the Session Probe, the Control Time Zone and the clock-change alert) and the test message of the Admin app. The Storage Lockdown alert SHALL stay English in this change, because the spec `storage-failure` sets its English words; a later change makes it German. A technical detail in an alert, for example an exception text, a path or a time zone id, SHALL stay as it is. The command names `/ask`, `/capture`, `/status`, `/break`, `/help` and `/start` SHALL stay. A text that the child or the parent typed SHALL stay as it is. A text that the child sees, for example a decline reason, SHALL follow the Language Preset.

#### Scenario: German preset
- **WHEN** the preset is "de" and the child signs in
- **THEN** the parent gets the sign-in notification in German, with the title "👤 *Anmeldung*"

#### Scenario: English preset
- **WHEN** the preset is "en" and the child signs in
- **THEN** the parent gets the sign-in notification in German

#### Scenario: Help
- **WHEN** the parent sends `/help` to the bot
- **THEN** the bot answers in German and lists `/ask`, `/capture`, `/status`, `/break` and `/help`

## ADDED Requirements

### Requirement: No Indonesian text in the product
The product SHALL NOT show an Indonesian text to a user. A source test SHALL fail if a typical Indonesian word is in a `.cs`, `.xaml`, `.ts`, `.tsx` or `.iss` file below `src/`, `web/admin/src/` or `installer/`.

#### Scenario: A new Indonesian word
- **WHEN** a developer adds the text "Jadwal berhasil disimpan." to a file below `src/`
- **THEN** the source test fails and names the file, the line and the word

### Requirement: Parent texts outside Telegram
The fixed texts for the parent outside Telegram SHALL be German in the service: the API errors and success messages of the PC web server, the texts of the update service and the day names of the schedule API. Where the PC and the Policy Server serve the same route, the PC SHALL use the words of the server. The former Indonesian texts of the WPF Admin app SHALL be English, as the rest of the Admin app.

#### Scenario: Weekly schedule in the Admin app
- **WHEN** the parent opens the 7-day schedule of a user in the WPF Admin
- **THEN** the save button says "Save 7-day schedule" and the column says "Minutes / day"

#### Scenario: Schedule error of the PC web server
- **WHEN** the web admin sends a daily limit of 2000 minutes for a schedule exception
- **THEN** the error is "Die Minuten pro Tag müssen zwischen 1 und 1440 liegen."

#### Scenario: Day names of the schedule API
- **WHEN** the web admin reads the schedule of a user from the PC or from the Policy Server
- **THEN** the day with `dayOfWeek` 1 has the `dayName` "Montag"
