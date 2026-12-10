# Spec Delta

## MODIFIED Requirements

### Requirement: The actions of the sub-menus
The sub-menus SHALL run the existing actions with their rules: "➕ Zeit geben" gives +15, +30 or +60 Bonus Minutes for today (server: a Bonus Grant with a new revision) and moves today's end by the requirement "Each grant of today moves today's end when the time does not fit" of `today-overrides` (server: in the same revision), "🌙 Schlafenszeit" runs the Bedtime Extension, "⏸ Pausen heute aus" sets Breaks Off Today on or off, "🔒 PC sperren" runs the lock of the parent, and "⏹ Pause beenden" shows the end buttons of the running Breaks. After an action the message SHALL show the result and a button "Zurück". The result of a grant SHALL name today's new end when the grant moved it.

#### Scenario: Grant
- **WHEN** the parent taps "➕ Zeit geben" and then "+30 Min." for a child whose time fits before today's end
- **THEN** the child gets 30 Bonus Minutes for today and the message shows "✅ +30 Min. für heute gegeben." and "Zurück"

#### Scenario: Grant that moves the end
- **WHEN** it is 19:30, 30 minutes are left, today's end is 20:00, the Break Rule is off and the parent taps "+30 Min." in "➕ Zeit geben"
- **THEN** today's end is 20:30 and the message shows "✅ +30 Min. für heute gegeben. Heute bis 20:30 Uhr."

#### Scenario: No message to the child for a grant
- **WHEN** the parent gives +30 minutes in the menu
- **THEN** the child gets no bonus message, as for a grant from the server web admin; if the grant moved today's end, the child gets the message of the later end

#### Scenario: Bedtime
- **WHEN** today's end of the child is 20:00 and the parent taps "+30 Min." in "🌙 Schlafenszeit"
- **THEN** today's end is 20:30 and the message shows "Heute bis 20:30 Uhr"

#### Scenario: Refused bedtime
- **WHEN** today's end of the child is 23:59 and the parent taps "+30 Min."
- **THEN** nothing changes and the message shows the German refusal
