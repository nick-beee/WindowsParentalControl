# Tasks

## 1. Domain

- [x] 1.1 Add `PolicySettingValues`: the checks of the request limit, the warning intervals and the Language Preset, their stored forms, the values for a missing key, the German errors and the reader of a settings body. Verify with xUnit tests.
  - Done: `PolicySettingValuesTests`.

## 2. Hosts

- [x] 2.1 PC: `GET /api/admin/settings` sends `maxDailyRequests`, `alertIntervals` and `languagePreset`. `POST` checks the three values before the first write, stores them, and switches the preset with `SettingsRepository.ApplyLanguagePreset` after the texts of the body, only if the preset changes.
- [x] 2.2 Server: the same fields on `/api/admin/devices/{id}/settings`. The preset switch uses `PresetSwitch.Plan` over the server settings in the same transaction; each change makes a revision for each device. Verify with server xUnit tests (a revision with the three values and the switched texts; a refused value changes nothing).
  - Done: `AdminPolicyTests.The_request_limit_the_warning_intervals_and_the_Language_Preset_reach_each_device`, `A_bad_value_of_the_three_settings_is_refused_and_changes_nothing`.

## 3. Web admin

- [x] 3.1 `SettingsDialog`: a number field for the request limit, a text field for the warning intervals, a select with "Deutsch" and "Englisch". German texts in `de.ts`. The dialog checks the request limit before the send. Verify with Vitest tests on both hosts.

## 4. Tests and verification

- [x] 4.1 Extend the shared API cases (`tests/shared/AdminApiParity`): the three values in the read and the save, three refusals, a refused save that changes nothing, and the switch back to the defaults.
- [x] 4.2 On the Mac: `dotnet build -p:EnableWindowsTargeting=true`, the Domain and server tests, and `npm run lint`, `npm run typecheck`, `npm test` in `web/admin` pass. `openspec validate server-settings-editor --strict` passes.
- [x] 4.3 `scripts/vm-test.sh` on test VM 102 prints `ALL ASSERTIONS PASSED` (the PC run of the shared API cases).
  - Done 2026-11-30: "The same Admin API on the PC Passed", and the Domain tests (1981) pass on the VM.
- [x] 4.4 On test VM 103 in Server Mode: raise the request limit in the server web admin, and the child can send a second request on the same day.
  - Done 2026-11-30 (`docs/test-runs/2026-11-30-server-settings-editor-vm103.md`): the request limit 1 → 3 on the server (revision 2) let `Kid` send a second request on the same day. The PC applied the warning intervals (revision 3) and the Language Preset en → de (revisions 4 and 5). A bad value gave a German 400 and changed nothing.
