# Design

## Context

See proposal.md for the motivation and the spec deltas for the required behaviour.

The current code has these properties:

- `LanguagePreset.All` is `de`, `en`, `id`. `Normalize` gives "de" for each unknown value.
- `TextCatalog.Build` takes rows with one text for each of the three presets. `MessageCatalog`, `SessionTexts`, `AgentTexts` and `RequestPageTexts` use it.
- `PresetSwitch.IsDefault` treats a stored text as unedited if it is equal to the default text of a preset in `LanguagePreset.All`, or to an earlier default text.
- `SettingsRepository.SeedChildMessages` runs at each start. Without a stored preset it applies "de" with the switch rule. With a stored preset it keeps the preset and replaces only missing texts and earlier default texts.
- `LanguagePreset.ParentLanguage` gives "id" for the preset "id" and "en" for each other preset. The Telegram texts use it. Many Telegram texts have no English version and are always Indonesian.

Each decision below follows the user's request of 2026-11-30.

## Decisions

### D1. Fingerprints of the earlier Indonesian defaults

When "id" leaves `LanguagePreset.All`, `IsDefault` no longer knows the Indonesian default texts. An Indonesian default then counts as edited and stays Indonesian. That is the install of the child's PC.

The new class `RetiredPreset` keeps one SHA-256 fingerprint of each earlier Indonesian default text, for each child message key (15 keys, `prompt_response_presets` included). The fingerprint is the lowercase hex SHA-256 of the UTF-8 bytes of the normalized text (`\r\n` to `\n`, trimmed), the same normalization as `PresetSwitch`. `PresetSwitch.IsDefault` also returns true for a text with such a fingerprint.

So the product keeps no Indonesian word. The xUnit tests keep the earlier Indonesian texts (they are below `tests/`, which the source test does not scan) and check each fingerprint against its text.

Rejected: keep the Indonesian texts in one file that the source test excludes. The user asked that no Indonesian word stays in the product.

### D2. "id" switches to "de" at the start

The new pure function `PresetSwitch.PlanStart(storedPreset, texts)` decides the start:

- No stored preset, or a stored value that is not "de" or "en" (for example "id"): store "de" and apply the switch rule (`Plan` to "de"). Each unedited text, also an Indonesian default (D1), gets the German default. Each edited text stays.
- "de" or "en": keep the preset and apply `PlanUpdate`, as before. `PlanUpdate` also replaces an earlier Indonesian default text (D1) with the default of the stored preset, because it is a default text of an earlier program version.

`SeedChildMessages` calls it. The spec said "an update keeps the preset". The requirement now says that an update keeps "de" and "en", and that a retired preset changes to "de" with the switch rule. "Only the preset value changes" means: the parent's edited texts stay; an unedited text follows the new preset, as in each preset switch.

`Normalize("id")` gives "de". So before the seed, and for a value from another source, the service, the Session Agent and the request page use "de".

### D3. German Telegram texts, no language parameter

`LanguagePreset.ParentLanguage` is removed. `BreakTelegramTexts` and the builders of `TelegramBotService` (`BuildSignInNotificationText`, `BuildSignOutNotificationText`, `BuildAdminSignInAlert`, `FormatTimeWithDelay`) lose their language parameter and give German. Each old caller then fails to compile, so the build finds each of them. The texts use the words of the web admin (`web/admin/src/i18n/de.ts`): "Bildschirmzeit", "Computerzeit", "Pause", "Anfrage", "Extra-Minuten". The parent gets the neutral form, without "du" or "Sie", where a sentence permits it.

The command names stay. The aliases `/tanya` and `!mendesak` are Indonesian words, so they are removed. The option syntax of `/ask` stays: the text in `[...]` gives the answer buttons of the child, split at `|`. Only the examples in the help texts change (`[Ja|Später 15m]`).

### D4. The Admin app: English

The Admin app is English except the Indonesian parts. These parts become English: the 7-day schedule and the date exceptions of `UserDetailView.xaml`, the day names and the validation messages of `UserDetailViewModel.cs`, the update dialog of `SettingsViewModel.cs`, the XAML comments and one hint of `SettingsView.xaml`. The preset button "Bahasa Indonesia Preset" and its command are removed.

The texts of `UpdateService` go to the Admin app dialog and to the API of the web admin. The scope says "the update service texts become German", so they are German. The English dialog shows them as the status of the update.

### D5. Day names of the schedule API

`GET /api/admin/schedules` of the PC and the Policy Server sent Indonesian day names in `dayName`. The web admin shows its own German names. Both hosts now send the German names of `SessionTexts.For("de")`, so the PC and the server stay equal (`admin-api-cases.json`).

### D6. Source test

`NoIndonesianTextTests` (Domain xUnit) reads each `.cs`, `.xaml`, `.ts`, `.tsx` and `.iss` file below `src/`, `web/admin/src/` and `installer/`. It skips `bin/`, `obj/`, `node_modules/` and `dist/`. It fails on a word of a fixed list of typical Indonesian words (case-insensitive, whole words only). An allowlist of a file and a word permits a false positive. The test also checks that it scans at least 300 files, so a wrong root does not give a green test.

## Risks

- A Policy Server that stored the preset "id" sends "id" in a Policy Revision. The PC then uses "de" (`Normalize`), and the next start of the service switches the stored value to "de". The texts of the revision stay as the server sends them. No Policy Server runs with "id" today.
- A text that the parent edited and then set back to the Indonesian default letter for letter counts as unedited and gets the German default. That is the same rule as for each other default text.
