# Spec Delta

## ADDED Requirements

### Requirement: The Resume Lock texts name the end of a Category Break
If a Category Break is the only reason of each exe of a Resume Lock that still has a reason (the exe has time left and is not a Blocked Program), the message and the alert SHALL say that the session stays locked until the end of that Category Break, with its category and its end time in the Control Time Zone (the latest end of more than one). Else they SHALL say "for the rest of the day". It SHALL decide the text again at each message. The alert SHALL say that Bonus Minutes end the lock.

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
