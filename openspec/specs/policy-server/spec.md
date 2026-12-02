# policy-server Specification

## Purpose
Gives the parent one place, on the home server or on a remote host, that holds the policy of the paired PCs, serves the web admin from any device, and hands each PC a signed Policy Revision to enforce.

## Requirements

### Requirement: One container with one data volume
The Policy Server SHALL run as one Docker container. It SHALL keep all its data (policy, revisions, devices, usage summaries, admin data and its keys) in one folder that is a volume of the container. A new container with the same volume SHALL continue with the same data.

#### Scenario: Container update
- **WHEN** the parent replaces the container with a newer image and the same volume
- **THEN** the server keeps its devices, the policy, the revision numbers and the sign-in

### Requirement: HTTPS only
The server SHALL serve the web admin and the device routes only over HTTPS. It SHALL accept plain HTTP only from a TLS proxy that the configuration names, and it SHALL then take the client address only from that proxy. Without a certificate in the configuration it SHALL make a self-signed certificate at the first start and keep it.

#### Scenario: Plain HTTP from the network
- **WHEN** a browser on the LAN opens the server over plain HTTP and no TLS proxy is configured
- **THEN** the server does not serve the web admin

### Requirement: Admin setup with a one-time Setup Token
At the first start the server SHALL write a one-time Setup Token to the container log. The web admin SHALL set up the TOTP secret only with this token and a valid current code of the new secret. The token SHALL be valid one time and for 24 hours. A command in the container SHALL make a new token and SHALL end all Admin Sessions.

#### Scenario: First setup
- **WHEN** the parent enters the Setup Token from the log and a valid code of the new secret
- **THEN** the server saves the secret, the token is no longer valid, and the parent is signed in

#### Scenario: Setup without the token
- **WHEN** a client sends a setup request with a wrong or used token
- **THEN** the server refuses it and saves no secret

### Requirement: Admin sign-in with TOTP
The server SHALL issue an Admin Session only for a valid current TOTP code. It SHALL accept a code one time only. It SHALL allow at most 10 failed logins from one source and 30 from all sources in 24 hours. An Admin Session SHALL end after 12 hours or at a logout. The cookie SHALL be Secure, HttpOnly and SameSite=Strict.

#### Scenario: Too many failed codes
- **WHEN** one source sends 10 wrong codes in 24 hours
- **THEN** the server refuses each further code from that source without a check, also a valid one

### Requirement: Admin routes need an Admin Session
The server SHALL refuse each request to an admin route without a valid Admin Session with status 401 and with no change of data. It SHALL refuse a state-changing admin request with an `Origin` header that is not the origin of the server.

#### Scenario: No session
- **WHEN** a client sends a change of a limit without an Admin Session
- **THEN** the server answers 401 and the policy does not change

### Requirement: One-time Pairing Codes
The web admin SHALL make a Pairing Code on request of the parent. A code SHALL be valid one time and for 10 minutes. The server SHALL refuse a code after 5 wrong tries in its time, and at most 20 wrong Pairing Codes from all sources in one hour. The web admin SHALL show the fingerprint of the Server Signing Key with the code.

#### Scenario: Code used two times
- **WHEN** a second PC sends a Pairing Code that a first PC used
- **THEN** the server refuses the Pairing

#### Scenario: Expired code
- **WHEN** a PC sends a Pairing Code 11 minutes after the parent made it
- **THEN** the server refuses the Pairing

### Requirement: The first policy comes from the PC
At a Pairing the PC SHALL send its current policy. The server SHALL keep the App Rules of that PC as rules for that PC only. If the server has no App Categories yet, it SHALL take the App Categories and the settings of the PC; otherwise it SHALL keep its own. The per-user policy SHALL be per PC and per Windows user.

#### Scenario: First PC
- **WHEN** the first PC pairs with limits, breaks and App Rules
- **THEN** the first Policy Revision for that PC contains the same policy, and the enforcement on the PC does not change

### Requirement: Each device request is signed
The server SHALL accept a device request only with a valid signature of the Device Key of a paired, not removed device, over the method, the path, the time and the hash of the body. It SHALL refuse a request with a time more than 5 minutes from the server time, and the same signature a second time.

#### Scenario: Replayed request
- **WHEN** a host on the network sends a recorded device request a second time
- **THEN** the server refuses it

#### Scenario: Removed device
- **WHEN** a removed device sends a signed request
- **THEN** the server answers that the device is removed and gives it no policy

### Requirement: Each policy change makes a signed Policy Revision
Each change of the policy of a PC SHALL make a new Policy Revision for that PC, with a number that is higher than each earlier number of that PC. The revision SHALL contain the complete policy of that PC and its open Bonus Grants, the Device ID, and a signature of the Server Signing Key. A change of a global setting SHALL make a new revision for each PC.

#### Scenario: Change of a Category Limit
- **WHEN** the parent changes the Games limit
- **THEN** each paired PC gets a new revision with the new limit and a higher number

### Requirement: Server Commands from the web admin
The web admin SHALL let the parent send `lock` (countdown 5 to 60 seconds, optional message), `sign_out` and `end_break` for a user of a device. The server SHALL sign each command with an id, the Device ID and an expiry 2 minutes after the send. It SHALL deliver it on the open connection of the device at once, never after its expiry, and SHALL show it as waiting, delivered, done, failed or expired.

#### Scenario: Command to a connected PC
- **WHEN** the PC has an open connection and the parent sends `end_break`
- **THEN** the server delivers the command within 3 seconds and shows the result of the PC

#### Scenario: Command to an offline PC
- **WHEN** the PC makes no contact for 2 minutes after the parent sent `lock`
- **THEN** the server never delivers the command and shows it as expired

#### Scenario: Bonus reaches the PC at once
- **WHEN** the PC has an open connection and the parent grants 30 minutes
- **THEN** the server makes a new revision with the Bonus Grant and answers the open connection at once

### Requirement: Device Policy Edits
The server SHALL accept from a paired device only these Device Policy Edits: a schedule exception and a permanent day schedule for a user of that device, from an approved request. It SHALL apply an accepted edit to the policy and make a new revision. It SHALL refuse each other kind of edit.

#### Scenario: Edit of another kind
- **WHEN** a device sends an edit that removes a Category Limit
- **THEN** the server refuses it and the policy does not change

### Requirement: Dates in the time zone of the PC
The server SHALL compute the day of a Bonus Grant, of a schedule exception and of a usage summary in the Control Time Zone of the PC that the PC sent last, not in the time zone of the server. Without a value from the PC, it SHALL use UTC and the web admin SHALL show a warning.

#### Scenario: Grant after midnight
- **WHEN** the Control Time Zone of the PC is "W. Europe Standard Time", the server runs in UTC, and the parent grants 30 minutes at 00:30 local time on 2 December
- **THEN** the Bonus Grant is for 2 December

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

### Requirement: Device list
The web admin SHALL list each paired device with its name, the time of its last contact, the applied revision number and the newest revision number. The parent SHALL be able to remove a device. A removed device SHALL get no further revision.

#### Scenario: PC offline
- **WHEN** a PC made no contact for 2 hours
- **THEN** the device list shows the time of its last contact and that its applied revision can be older than the newest

### Requirement: The same Admin API as the PC
For each device, the server SHALL offer the policy routes of the local web admin with the same request and response shapes, below a path that names the device. So the same web admin works on both hosts, and a PC can move from Local Mode to the server without a change of the cards.

#### Scenario: Same card on both hosts
- **WHEN** the categories card saves a Category Limit on the server and on a PC in Local Mode
- **THEN** both hosts accept the same request body and give the same response shape

### Requirement: German web admin on the server
The server SHALL serve the same German web admin as the PC. It SHALL let the parent select a device. It SHALL offer the Server Commands per user and SHALL hide the functions that need data back from the live PC (the live sessions, capture, prompt).

#### Scenario: Select a device
- **WHEN** two PCs are paired and the parent selects the second one
- **THEN** the web admin shows the policy and the usage of the second PC
