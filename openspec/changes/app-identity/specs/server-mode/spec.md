# Spec Delta

## MODIFIED Requirements

### Requirement: Usage summaries go to the server
In Server Mode the service SHALL upload a summary of each day for each Restricted User: the daily minutes, the Bonus Minutes, the Category Usage, the App Activity per hour, the Blocked Starts and the Grace Requests. Each App Activity row SHALL carry the exe name, the App Name if there is one, and the last exe path. It SHALL upload each day again until the server confirms it, also after a time offline. It SHALL never upload screen captures. It SHALL never upload a window title.

#### Scenario: Upload after a time offline
- **WHEN** the PC was offline for two days and the server is reachable again
- **THEN** the server shows the summaries of both days within 5 minutes

#### Scenario: No captures
- **WHEN** the PC has screen captures of today
- **THEN** no upload contains a capture or its file

#### Scenario: App Name without the window title
- **WHEN** the child played `Game_x64.exe` with the App Name "Beach Buggy Racing 2" and the window title "Beach Buggy Racing 2: Island Adventure" today
- **THEN** the upload of today contains the App Name "Beach Buggy Racing 2" and the exe path for that row
- **AND** it contains no window title
