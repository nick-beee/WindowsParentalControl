# Spec Delta

## MODIFIED Requirements

### Requirement: Count Category Usage from the Foreground Window
The system SHALL count Category Usage per Restricted User, App Category and day from the samples of the Session Probe, never from data of the Session Agent. For each sample it SHALL add the time since the previous sample of the session, measured with the time of the probe and limited by the gap rule, to the category of each counted process, at most once per category, and store whole minutes. It SHALL NOT count System, a locked session, or an exe that it suspended for this user.

#### Scenario: Three samples of a game
- **WHEN** the Session Probe reports a Games exe as Foreground Window in three samples, each 5 seconds after the previous sample of the unlocked session
- **THEN** the system adds 15 seconds to Games for the three samples
- **AND** after 60 seconds of such samples, Category Usage for Games increases by 1 minute

#### Scenario: Locked session
- **WHEN** the session is locked
- **THEN** no Category Usage increases

#### Scenario: System program
- **WHEN** the Session Probe sees `C:\Windows\explorer.exe` as Foreground Window
- **THEN** no Category Usage increases

#### Scenario: Suspended game in front
- **WHEN** the system suspended a game and its frozen window stays the Foreground Window
- **THEN** no Category Usage increases

#### Scenario: Store app
- **WHEN** the Windows Calculator from the Microsoft Store is the Foreground Window and the default Package Rule for Calculator exists
- **THEN** the only process of the sample is `CalculatorApp.exe` in `C:\Program Files\WindowsApps`, and it is in System
- **AND** no Category Usage increases

#### Scenario: Store app without a rule
- **WHEN** the parent deleted the default Package Rule for Calculator and the Windows Calculator is the Foreground Window
- **THEN** the only counted process is `CalculatorApp.exe` in `C:\Program Files\WindowsApps`, and its time counts in Unknown

#### Scenario: False Study samples from the child
- **WHEN** a game is the Foreground Window and a process of the child sends Study exe samples to the service, also through its Session Agent
- **THEN** Category Usage for Games increases
- **AND** Category Usage for Study does not increase

#### Scenario: CPU load of the child
- **WHEN** the child plays a game in front for 3 minutes while its programs load each CPU core at the highest priority that a standard user can set
- **THEN** Category Usage for Games increases by 3 minutes, with a tolerance of 1 minute

#### Scenario: Gap between samples
- **WHEN** a Study program is the Foreground Window, the Session Probe gives no sample for 2 minutes, and then sends a Games sample
- **THEN** Category Usage for Games increases by at most 12 seconds for that sample
- **AND** the gap is one budget item
