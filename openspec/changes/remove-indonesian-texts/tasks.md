# Tasks

## 1. Domain: presets and texts

- [ ] 1.1 Remove "id" from `LanguagePreset` and `TextCatalog`. Remove the Indonesian column of `MessageCatalog`, `SessionTexts`, `AgentTexts` and `RequestPageTexts`. Remove `LanguagePreset.ParentLanguage`.
- [ ] 1.2 Add `RetiredPreset` with the SHA-256 fingerprints of the earlier Indonesian default texts (design D1). `PresetSwitch.IsDefault` accepts them. Verify with xUnit tests that keep the earlier texts: each fingerprint matches its text, and a switch to "de" replaces an earlier Indonesian default.
- [ ] 1.3 Add `PresetSwitch.PlanStart` (design D2). Verify with xUnit tests: "id" with an Indonesian default gives "de" and the German default; an edited text stays; "en" stays "en".
- [ ] 1.4 `BreakTelegramTexts`: German only, no language parameter. Add `ParentTelegramTexts` with the German notification texts (sign-in, sign-out, administrator sign-in, prompt answer, help, delayed time). Verify with xUnit tests.

## 2. Service, Admin app and Policy Server

- [ ] 2.1 `SettingsRepository.SeedChildMessages` uses `PresetSwitch.PlanStart`.
- [ ] 2.2 `TelegramBotService`: each text for the parent is German (design D3). Remove `/tanya` and `!mendesak`.
- [ ] 2.3 `WebServerHost`, `UsageMonitorWorker`, `UpdateService`: German texts. `AgentRequests` and the prompt events: English event texts.
- [ ] 2.4 The schedule API of the PC and of the Policy Server sends German day names (design D5).
- [ ] 2.5 Admin app: the Indonesian texts of `UserDetailView.xaml`, `UserDetailViewModel.cs`, `SettingsView.xaml` and `SettingsViewModel.cs` become English. Remove the Indonesian preset button (design D4).
- [ ] 2.6 Update `GLOSSARY.md` (Language Preset) and the comments that name the preset "id".

## 3. Tests and verification

- [ ] 3.1 Add the source test `NoIndonesianTextTests` (design D6). Verify that a planted word makes it fail.
- [ ] 3.2 Update the Windows console tests (`tests/ParentalControl.Tests/Program.cs`): the preset switch to "de" and the start with a stored "id".
- [ ] 3.3 On the Mac: `dotnet build -p:EnableWindowsTargeting=true`, `dotnet test tests/ParentalControl.Domain.Tests`, `dotnet test tests/ParentalControl.Server.Tests`, and in `web/admin` `npm run lint`, `npm run typecheck` and `npm test` pass. `openspec validate remove-indonesian-texts --strict` passes.
- [ ] 3.4 CI `build-and-test` on `windows-latest` prints `ALL ASSERTIONS PASSED`.
- [ ] 3.5 On the child's PC after the next release: the bot answers `/help` in German, and the stored preset "id" (if any) is "de".
