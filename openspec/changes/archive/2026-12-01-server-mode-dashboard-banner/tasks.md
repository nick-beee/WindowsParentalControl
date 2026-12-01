# Tasks

## 1. Domain

- [x] 1.1 Add `AdminSignInStatus.WebAdminBanner` and the record `DashboardBanner`. Add the optional `serverUrl` to `AdminSignInStatus.Describe`. Verify with xUnit tests for Local Mode and Server Mode (no sign-in, stopped service, program on port 5050, data folder in Lockdown).
  - Done: `AdminSignInStatusTests`.

## 2. Admin app

- [x] 2.1 `DashboardViewModel`: read the mode before the banner and bind the headline, the hint and the style of the banner. `DashboardView.xaml`: the headline is a binding; blue style for the note, amber style for a warning.
- [x] 2.2 `SettingsViewModel`: pass the server address to `Describe`, and compute the line again after a change of the mode.

## 3. Verification

- [x] 3.1 On a Windows test VM in Server Mode without the local sign-in: the dashboard shows the blue note with the server address and no lock text. After "Disconnect from server": the amber lock banner shows again.
  - **Result 3.1 (VM 102, 2026-12-01 CET; throwaway Policy Server in Docker on the Mac): PASS.** Local Mode without the local sign-in: the amber banner "🔒 The web admin is locked.". After the Pairing (both fingerprints equal to the server log, revision 1): the blue note "🖥 This PC is in Server Mode. The Policy Server https://… manages its policy." with "The local web admin is off. …", no lock text; the settings line "Not set up. This PC is in Server Mode, so the local web admin is off. …". After "Disconnect from server": the amber lock banner again; the server listed the device as removed. Details: `docs/test-runs/2026-12-01-vm102-server-mode-banner.md`.
