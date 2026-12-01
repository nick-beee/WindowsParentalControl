# Tasks

## 1. Domain

- [x] 1.1 Add `AdminSignInStatus.WebAdminBanner` and the record `DashboardBanner`. Add the optional `serverUrl` to `AdminSignInStatus.Describe`. Verify with xUnit tests for Local Mode and Server Mode (no sign-in, stopped service, program on port 5050, data folder in Lockdown).
  - Done: `AdminSignInStatusTests`.

## 2. Admin app

- [x] 2.1 `DashboardViewModel`: read the mode before the banner and bind the headline, the hint and the style of the banner. `DashboardView.xaml`: the headline is a binding; blue style for the note, amber style for a warning.
- [x] 2.2 `SettingsViewModel`: pass the server address to `Describe`, and compute the line again after a change of the mode.

## 3. Verification

- [ ] 3.1 On a Windows test VM in Server Mode without the local sign-in: the dashboard shows the blue note with the server address and no lock text. After "Disconnect from server": the amber lock banner shows again.
