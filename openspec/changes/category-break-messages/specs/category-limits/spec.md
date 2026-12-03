# Spec Delta

## MODIFIED Requirements

### Requirement: Messages, event and alert of a Resume Lock
The system SHALL send the child a session message before each lock of a Resume Lock, at most one time in 10 seconds per session. At the start of each Resume Lock it SHALL write an event. It SHALL send the parent an alert through the Alert Channel that names the resumed exes, at most one alert per Restricted User per day. The Resume Lock SHALL NOT close, kill or suspend a program; the system SHALL still suspend the resumed processes again as "Keep a suspended process suspended" states.

If each exe of the Resume Lock that still has a reason to stay suspended has only a Category Break as its reason (it has time left and is not a Blocked Program), the message and the alert SHALL say that the session stays locked until the end of that Category Break, with the name of its category and its end time in the Control Time Zone; with more than one Category Break, the latest end. Else they SHALL say that the session stays locked for the rest of the day. The alert SHALL say that Bonus Minutes end the lock. The system SHALL decide the text at each message and at the alert.

#### Scenario: Second Resume Lock on the same day
- **WHEN** a Resume Lock ended because of Bonus Minutes and the child starts a new Resume Lock on the same day
- **THEN** the system writes an event
- **AND** the parent gets no second alert today

#### Scenario: Unsaved work stays
- **WHEN** Notepad has unsaved text and a Resume Lock locks the session
- **THEN** Notepad still runs with its unsaved text after the next unlock

#### Scenario: Resume Lock during a Category Break
- **WHEN** the preset is "de", a Games Category Break runs until 14:05 while Games has time left, and the child starts a Resume Lock by the resume of a suspended game again and again
- **THEN** the child gets the message "Du hast pausierte Programme immer wieder fortgesetzt. Darum bleibt der Computer bis zum Ende der Pause für Spiele um 14:05 Uhr gesperrt."
- **AND** the parent alert says "Die Sitzung bleibt bis zum Ende der Pause für Spiele um 14:05 Uhr gesperrt. Bonusminuten beenden die Sperre früher."

#### Scenario: English text during a Category Break
- **WHEN** the preset is "en" and the same Resume Lock locks the session
- **THEN** the child gets the message "You resumed paused programs again and again. So the computer stays locked until the break for Games ends at 14:05."

#### Scenario: Resume Lock because of a limit
- **WHEN** the Games Category Limit of today is exhausted and the child starts a Resume Lock by the resume of a suspended game again and again
- **THEN** the child gets the message that the computer stays locked today
- **AND** the parent alert says "Die Sitzung bleibt für den Rest des Tages gesperrt. Bonusminuten beenden die Sperre."

#### Scenario: Limit ends during the Category Break
- **WHEN** a Resume Lock started during a Games Category Break, and the Games Category Limit ends before the next unlock
- **THEN** the message after the next unlock says that the computer stays locked today
