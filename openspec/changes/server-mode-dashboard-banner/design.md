# Design

## Context

`DashboardViewModel` set the banner from `AdminSignInStatus.IsWebAdminUsable(credentialSetUp, folder, serviceRunning)` and read the mode of the PC (`server_link`) only later, in `RefreshUsers`. The XAML had the headline "🔒 The web admin is locked." as a fixed text.

## Decisions

### D1: One pure function for the banner

`AdminSignInStatus.WebAdminBanner(credentialSetUp, folder, serviceRunning, serverUrl, zone)` in `ParentalControl.Domain` returns a `DashboardBanner` (headline, hint, warning style) or null. `serverUrl` is the address of the Policy Server in Server Mode and null in Local Mode, because the Domain does not know `ServerLink` (Core). In Local Mode the function gives the old texts. xUnit tests on the Mac cover both modes.

### D2: The banner always shows in Server Mode

The dashboard is the first view of the Admin app. In Server Mode a blue note there tells the parent where the policy lives. This also explains why the editors are read-only. The order of the hint is the order of the Local Mode banner: a stopped service, then a program on port 5050, then a problem of the data folder, then the normal note. A warning gives the amber style.

### D3: The mode is read before the banner

`LoadAll` reads `ServerMode.Refresh()` (with `ServerMode.Link` as the fallback after a failed read, as in `RefreshUsers`) before it computes the banner.

### D4: The settings line follows the mode

`AdminSignInStatus.Describe` takes an optional `serverUrl`. The checks of the service and the data folder still come first. Then, in Server Mode, the line says "Not set up." or "Set up on …" and that the local web admin is off. `SettingsViewModel` computes the line again when `RefreshServerStatus` sees a change of the mode, so a Pairing or an unpair changes the line at once.

## Risks

- The Admin app is English, but the managed text of the read-only editors is German (`ServerModeTexts`). The new texts are English. A later change can make the editor text English too.
