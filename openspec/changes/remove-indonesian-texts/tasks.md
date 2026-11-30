# Tasks

## 1. Domain: presets and texts

- [x] 1.1 Remove "id" from `LanguagePreset` and `TextCatalog`. Remove the Indonesian column of `MessageCatalog`, `SessionTexts`, `AgentTexts` and `RequestPageTexts`. Remove `LanguagePreset.ParentLanguage`.
- [x] 1.2 Add `RetiredPreset` with the SHA-256 fingerprints of the earlier Indonesian default texts (design D1). `PresetSwitch.IsDefault` accepts them. Verify with xUnit tests that keep the earlier texts: each fingerprint matches its text, and a switch to "de" replaces an earlier Indonesian default.
  - Done: `PresetSwitchTests` with `EarlierIndonesianDefaults` (tests only).
- [x] 1.3 Add `PresetSwitch.PlanStart` (design D2). Verify with xUnit tests: "id" with an Indonesian default gives "de" and the German default; an edited text stays; "en" stays "en".
  - Done: `PresetSwitchTests.StartOfIndonesianInstallSwitchesToGerman`, `StartOfAKnownPresetKeepsIt`, `StartOfEnglishInstallReplacesAnIndonesianDefault`.
- [x] 1.4 `BreakTelegramTexts`: German only, no language parameter. Add `ParentTelegramTexts` with the German notification texts (sign-in, sign-out, administrator sign-in, prompt answer, help, delayed time). Verify with xUnit tests.
  - Done: `BreakTelegramTests`, `ParentTelegramTextsTests`.

## 2. Service, Admin app and Policy Server

- [x] 2.1 `SettingsRepository.SeedChildMessages` uses `PresetSwitch.PlanStart`.
- [x] 2.2 `TelegramBotService`: each text for the parent is German (design D3). Remove `/tanya` and `!mendesak`.
- [x] 2.3 `WebServerHost`, `UsageMonitorWorker`, `UpdateService`: German texts. `AgentRequests` and the prompt events: English event texts.
- [x] 2.3a The English Telegram alerts of the service (`CategoryEnforcer`, `SessionProbeHost`, `ControlTimeService`, `DebugPrivilegeMonitor`) and the test message of the Admin app: German. The English fixed API errors of the PC web server: German, with the words of `ServerTexts`. The Storage Lockdown alert stays English.
- [x] 2.4 The schedule API of the PC and of the Policy Server sends German day names (design D5).
- [x] 2.5 Admin app: the Indonesian texts of `UserDetailView.xaml`, `UserDetailViewModel.cs`, `SettingsView.xaml` and `SettingsViewModel.cs` become English. Remove the Indonesian preset button (design D4).
- [x] 2.6 Update `GLOSSARY.md` (Language Preset) and the comments that name the preset "id".

## 3. Tests and verification

- [x] 3.1 Add the source test `NoIndonesianTextTests` (design D6). Verify that a planted word makes it fail.
  - Done: a planted comment "Jadwal berhasil disimpan." in `LanguagePreset.cs` failed the test with the file, the line and both words.
- [x] 3.2 Update the Windows console tests (`tests/ParentalControl.Tests/Program.cs`): the preset switch to "de" and the start with a stored "id".
- [x] 3.3 On the Mac: `dotnet build -p:EnableWindowsTargeting=true`, `dotnet test tests/ParentalControl.Domain.Tests`, `dotnet test tests/ParentalControl.Server.Tests`, and in `web/admin` `npm run lint`, `npm run typecheck` and `npm test` pass. `openspec validate remove-indonesian-texts --strict` passes.
- [x] 3.4 CI `build-and-test` on `windows-latest` prints `ALL ASSERTIONS PASSED`.
  - Done 2026-11-30: the `build-and-test` job of PR #99 (run 46441741827, head 561668a) printed `ALL ASSERTIONS PASSED`, and the Domain tests passed 1928 of 1928.
- [ ] 3.5 On the child's PC after the next release: the bot answers `/help` in German, and the stored preset "id" (if any) is "de".
