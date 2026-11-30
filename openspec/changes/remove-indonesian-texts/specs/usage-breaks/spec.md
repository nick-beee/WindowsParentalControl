# Spec Delta

## MODIFIED Requirements

### Requirement: Break texts follow the Language Preset
The child message keys `msg_break_warn`, `msg_break_start` and `msg_break_running` SHALL have a default text in each Language Preset ("de" and "en") with the same placeholders. The parent SHALL be able to edit them like the other child message keys. `{break_end}` SHALL be the end of the Break in the Control Time Zone in the format `HH:mm`. The title of the three messages SHALL be the fixed session text `break_title` of the Language Preset.

#### Scenario: German warning
- **WHEN** the preset is "de" and 5 minutes remain before a Break
- **THEN** the child gets the message "In 5 Minuten ist Pause. Speichere jetzt, was du gerade machst. Deine Programme bleiben offen."

#### Scenario: German Break start
- **WHEN** the preset is "de" and a Break of 10 minutes starts at 15:00
- **THEN** the child gets the message "Zeit für eine Pause! Der Computer wird jetzt für 10 Minuten gesperrt, bis 15:10 Uhr. Deine Programme bleiben offen."

#### Scenario: German unlock during a Break
- **WHEN** the preset is "de", a Break runs until 15:10, and the child unlocks the session at 15:09
- **THEN** the child gets the message "Die Pause dauert noch bis 15:10 Uhr (1 Minute). Der Computer wird wieder gesperrt."

### Requirement: Telegram notice at a Break start
When the setting `telegram_notify_break` is on and Telegram is configured, the system SHALL send a notice to the parent at each Break start. The notice SHALL name the user and the end time in the Control Time Zone and SHALL have a button that ends this Break. The notice SHALL be German, independent of the Language Preset. The setting SHALL be off by default.

#### Scenario: Notice on
- **WHEN** `telegram_notify_break` is on and a Break of `Kid` starts at 15:00
- **THEN** the parent gets a Telegram notice that the Break of `Kid` lasts until 15:10, with a button to end it
- **AND** the notice says "⏸️ *Pause gestartet*" and "Kid hat 10 Minuten Pause, bis 15:10 Uhr."

#### Scenario: Default
- **WHEN** the parent did not change `telegram_notify_break` and a Break starts
- **THEN** the parent gets no Telegram notice
