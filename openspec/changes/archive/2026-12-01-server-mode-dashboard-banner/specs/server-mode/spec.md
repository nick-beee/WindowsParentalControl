# Spec Delta

## ADDED Requirements

### Requirement: The Admin app dashboard names the Policy Server in Server Mode
In Server Mode the dashboard of the Admin app SHALL show a note that names the Policy Server and says that the local web admin is off. It SHALL not say that the web admin is locked, and SHALL not tell the parent to set up the local sign-in. The line about the web admin sign-in in the settings of the Admin app SHALL follow the same rule. In Local Mode the dashboard SHALL show the lock banner as before.

#### Scenario: Server Mode without the local sign-in
- **WHEN** the PC is in Server Mode, the local TOTP sign-in is not set up, and the parent opens the dashboard of the Admin app
- **THEN** the dashboard names the Policy Server and says that the parent changes the policy in its web admin
- **AND** the dashboard does not show "The web admin is locked" and does not tell the parent to set up the sign-in

#### Scenario: Local Mode without the local sign-in
- **WHEN** the PC is in Local Mode and the local TOTP sign-in is not set up
- **THEN** the dashboard shows "The web admin is locked" and tells the parent to set up the sign-in in the settings

### Requirement: The dashboard keeps the service warnings in Server Mode
In Server Mode the dashboard of the Admin app SHALL still show the warnings about a stopped service, a program on the port of the web server and a problem of the data folder, because the request page of the child and the Agent Channel still use the service.

#### Scenario: Server Mode with a stopped service
- **WHEN** the PC is in Server Mode and the service does not run
- **THEN** the dashboard names the Policy Server and shows the warning that another program can answer on the port of the web server
