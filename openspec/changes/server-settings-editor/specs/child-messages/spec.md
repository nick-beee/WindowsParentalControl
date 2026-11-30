# Spec Delta

## ADDED Requirements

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
