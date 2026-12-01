# Spec Delta

## MODIFIED Requirements

### Requirement: Usage summaries are shown as text
The server SHALL save the day summaries of each device and show them in the web admin. It SHALL replace the summary of a day when the device sends that day again. It SHALL show exe names, App Names, window titles and paths only as text, never as HTML. It SHALL accept a summary without App Names from an older PC and show its rows with the exe name only. It SHALL refuse an upload with an App Name longer than 128 characters or an exe path longer than 1024 characters.

#### Scenario: Exe name with markup
- **WHEN** a summary contains an exe name with HTML markup
- **THEN** the web admin shows the markup as plain text

#### Scenario: Summary of an older PC
- **WHEN** an older PC uploads App Activity rows without an App Name and without an exe path
- **THEN** the server saves the summary and the web admin shows the rows with the exe name only

#### Scenario: App Name too long
- **WHEN** an upload has an App Activity row with an App Name of 500 characters
- **THEN** the server refuses the upload and saves nothing of it
