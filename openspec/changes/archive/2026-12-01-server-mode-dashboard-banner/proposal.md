# Proposal

## Why

In Server Mode the dashboard of the Admin app shows the banner "🔒 The web admin is locked." with the hint to set up the local sign-in (issue #107). In Server Mode the local web admin is off: `/admin` shows only the managed text, and each admin route answers 403. A setup of the local sign-in opens nothing. The parent changes the policy in the web admin of the Policy Server. So the banner gives a wrong instruction. The line "Web admin sign-in" in the settings of the Admin app has the same wrong text ("The web admin is locked until you set up the sign-in").

The spec of `server-mode` says that the Admin app is read-only for the policy and names the server address, but it says nothing about this banner. Decided by the orchestrator under the user's delegation (2026-12-01). The implementation is in the same PR.

## What Changes

- **The dashboard banner names the Policy Server in Server Mode.** In Server Mode the dashboard always shows a blue note: "This PC is in Server Mode. The Policy Server <address> manages its policy." The second line says that the local web admin is off and that the parent changes the policy in the web admin of the Policy Server. The banner never tells the parent to set up the local sign-in.
- **The warnings stay.** A stopped service, a program on port 5050 and a problem of the data folder still show in Server Mode, in the amber warning style, because the request page of the child and the Agent Channel still use the service.
- **The line "Web admin sign-in" in the settings** says in Server Mode that the local web admin is off and names the Policy Server, instead of "locked until you set up the sign-in".
- Local Mode does not change.
- The texts are English, as all texts of the Admin app. The pure logic is in `AdminSignInStatus` (Domain) with xUnit tests.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `server-mode`: two new requirements "The Admin app dashboard names the Policy Server in Server Mode" and "The dashboard keeps the service warnings in Server Mode".

## Out of scope

- The German managed text of the read-only editors (`ServerModeTexts.ReadOnlyEditors`) in the settings and the user detail of the Admin app. It stays as it is.
