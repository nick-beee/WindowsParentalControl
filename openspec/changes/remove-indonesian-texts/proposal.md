# Proposal

## Why

The fork took Indonesian texts from upstream. The Language Presets ("de", "en", "id") cover only the texts for the child. Many texts for the parent are Indonesian with no preset: the Telegram bot (its `/help` answer, most messages and buttons), some API errors and captions of the PC web server, the clock-change alert, the update service, and parts of the WPF Admin app (the 7-day schedule, the date exceptions, the update dialog). The parent saw them on the child's PC with v1.6.0 (issue #85). On 2026-11-30 the bot answered `/help` in Indonesian, and the user asked to remove the language ("remove Malaysian or whatever language").

Approved by the user's request of 2026-11-30. That request also approves the implementation in the same PR.

## What Changes

- **Telegram texts for the parent are German**, independent of the Language Preset. This covers each message, button, callback answer, caption and the `/help` text of the bot, the sign-in, sign-out and administrator sign-in notifications, the prompt answer notification, the Break texts (`/break`, the Break start notice) and the `/status` answer. The command names (`/ask`, `/capture`, `/status`, `/break`, `/help`, `/start`) stay. The Indonesian command aliases `/tanya` and `!mendesak` are removed; `!urgent` stays.
- **The alerts of the service to the parent are German**: the clock-change alert, the Resume Lock, a sign-out that did not complete, a program that cannot pause, the Session Probe alerts, the Control Time Zone alerts and the SeDebugPrivilege alert. The test message of the Admin app is German too. The Storage Lockdown alert stays English, because the spec `storage-failure` sets its English words; a later change makes it German.
- **The other parent texts of the service are German**: the fixed API errors and success messages of the PC web server (with the words of the Policy Server where both hosts serve the route), the screen capture caption, and the texts of the update service. The day names of the schedule API (`dayName`) of the PC and of the Policy Server are German.
- **The Indonesian texts of the WPF Admin app become English**, because the rest of the Admin app is English: the 7-day schedule, the date exceptions, their validation messages, the update dialog and the comments of `SettingsView.xaml`. The Admin app is not translated as a whole.
- **The Language Preset "id" is removed.** The presets are "de" (the default) and "en". The Indonesian text tables of the child texts, the fixed session texts, the Session Agent texts and the child request page are removed. The Admin app has no Indonesian preset button.
- **An install with the preset "id" switches to "de" at its first start after the update.** The service applies the rule of a preset switch: each unedited text gets the German default, and each text that the parent edited stays. To find an unedited Indonesian text without Indonesian words in the product, the service keeps a SHA-256 fingerprint of each earlier Indonesian default text (design D1).
- The event log texts of prompt answers and sent prompts are English, as the other event texts.
- **A source test** fails if a typical Indonesian word is in a product source file (`.cs`, `.xaml`, `.ts`, `.tsx`, `.iss` below `src/`, `web/admin/src/` and `installer/`).

## Capabilities

### New Capabilities

None.

### Modified Capabilities

- `child-messages`: the presets are "de" and "en"; "id" switches to "de" at the start; the Telegram texts for the parent are German; a new requirement "No Indonesian text in the product".
- `usage-breaks`: the requirement "Break texts follow the Language Preset" lists "de" and "en" only.

## Out of scope

- A German or an English choice for the Telegram texts. The parent reads German.
- A translation of the whole Admin app to German.
- The texts of the web admin. They are German already.
- The log texts for the developer (Serilog), the Windows event log texts and the exception texts (for example a validation message of an App Rule that the API passes on). They stay English.
- The Storage Lockdown alert (see above).

## Impact

- `src/ParentalControl.Domain/Messages`: `LanguagePreset`, `TextSet`/`TextCatalog`, `MessageCatalog`, `SessionTexts`, `AgentTexts`, `RequestPageTexts`, `CategoryNames`, `PresetSwitch`, a new `RetiredPreset` with the fingerprints.
- `src/ParentalControl.Domain/Breaks/BreakTelegramTexts.cs`: German only, no language parameter.
- `src/ParentalControl.Core`: `TelegramBotService`, `UpdateService`, `SettingsRepository.SeedChildMessages`.
- `src/ParentalControl.Service`: `Web/WebServerHost.cs`, `UsageMonitorWorker.cs`, `AgentRequests.cs`, `CategoryEnforcer.cs`, `SessionProbeHost.cs`, `ControlTimeService.cs`, `DebugPrivilegeMonitor.cs`.
- `src/ParentalControl.Server/Web/AdminPolicyApi.cs`: German day names.
- `src/ParentalControl.Admin`: `UserDetailView.xaml`, `UserDetailViewModel.cs`, `SettingsView.xaml`, `SettingsViewModel.cs`.
- Tests: the xUnit tests of the Domain, the Windows console tests, and the new source test.
- `GLOSSARY.md`: the entry Language Preset.
- No new table or column. A stored preset "id" changes to "de" one time.
