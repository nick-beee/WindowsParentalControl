# Proposal

## Why

The policy of a PC has the settings `max_daily_requests` (the request limit), `alert_intervals` (the warning intervals) and `language_preset` (the Language Preset). They are on the allowlist of a Policy Revision (central-policy-server, design D8). The Admin app edits them only in Local Mode; in Server Mode it shows them read-only. The web admin has no field for them on either host: `GET` and `POST /api/admin/settings` and `/api/admin/devices/{id}/settings` do not read or write them. So in Server Mode the parent cannot change them anywhere (issue #100).

The integration run on test VM 103 (2026-11-30) showed the effect: the child sent one schedule request, and the Request Window said that no more requests are possible today. The parent could not raise the limit. The run raised it with a direct database write on the PC.

Decided by the orchestrator under the user's delegation (2026-11-30). The implementation is in the same PR.

## What Changes

- **The settings dialog of the web admin edits the three values** on both hosts, with the same fields: the request limit (a whole number from 0 to 100; 0 means no requests), the warning intervals (whole minutes from 1 to 1440, separated by commas, at most 10 values; an empty list means no warning), and the Language Preset ("de" or "en" only; the preset "id" is removed and stays removed).
- **The settings routes of both hosts read and write the three values** (`maxDailyRequests`, `alertIntervals`, `languagePreset`) in the stored forms of the Admin app. A bad value gives 400 with a German error, and the route changes nothing. A missing key shows the value that the service uses: 1 request, "15,5,1", "de".
- **A switch of the Language Preset in the web admin follows the rule of a preset switch** (child-messages): each unedited child text gets the default of the new preset, and each edited text stays. On the server the switch writes the texts into the settings, so the next Policy Revision carries them.
- **On the server each change makes a new Policy Revision for each device**, as the other settings do.
- The shared API test set (`tests/shared/AdminApiParity`) covers the three values, the refusals and the switch back to the defaults.

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `child-messages`: a new requirement "The web admin edits the request limit, the warning intervals and the Language Preset". The capability has the Language Preset and the warning texts for the child; the request limit is a setting of the same dialog and of the same child-facing behaviour.

## Out of scope

- A check of the three values in a Policy Revision on the PC. The PC keeps its own fallbacks for a stored value that it cannot read, and an older stored value (for example "15, 5, 1") must not stop a Pairing or the sync.
- The Admin app. It keeps its fields in Local Mode and the read-only view in Server Mode.

## Impact

- `src/ParentalControl.Domain/PolicySync/PolicySettingValues.cs` (new): the checks, the stored forms, the values for a missing key and the German errors, for both hosts.
- `src/ParentalControl.Service/Web/WebServerHost.cs`: `GET` and `POST /api/admin/settings`.
- `src/ParentalControl.Server/Web/AdminPolicyApi.cs`: `GET` and `POST /api/admin/devices/{id}/settings`, with the preset switch through `PresetSwitch.Plan`.
- `src/ParentalControl.Core/Data/SettingsRepository.cs`: `GetOrNull`.
- `web/admin`: `SettingsDialog.tsx`, `api/types.ts`, `i18n/de.ts`, Vitest tests.
- Tests: Domain xUnit tests, server xUnit tests, the shared API cases.
- No new table, column or route.
