// All texts of the web admin in German. A second language is a second file with the same shape (type Strings).
// The texts of the sign-in are copies of AdminAccessTexts (require-admin-sign-in). The setup and refused views need
// them before any request; after a refused login the page shows the text that the service sends. The xUnit test
// AdminSpaSourceTests checks that each copy equals its constant in AdminAccessTexts.
import type { Category, CategoryMode, RuleException } from '../api/types'

export const de = {
  appTitle: 'Parental Control – Web-Verwaltung',
  loading: 'Lädt …',
  dash: '—',
  confirm: 'Bestätigen',
  cancel: 'Abbrechen',
  close: 'Schließen',
  save: 'Speichern',
  saving: 'Speichert …',

  // ── Save bar of a page (ADR 0018, decision 8) ──
  saveBarLabel: 'Ungespeicherte Änderungen',
  unsavedChanges: (count: number) => (count === 1 ? '1 ungespeicherte Änderung' : `${count} ungespeicherte Änderungen`),
  discard: 'Verwerfen',
  changesSaved: (count: number) => (count === 1 ? 'Die Änderung ist gespeichert.' : `${count} Änderungen sind gespeichert.`),
  changesSavedPartly: (saved: number, total: number) =>
    `${saved} von ${total} Änderungen sind gespeichert. Die anderen stehen in der Leiste unten.`,
  unsavedLeaveConfirm: 'Es gibt ungespeicherte Änderungen. Wenn du die Seite verlässt, gehen sie verloren. Trotzdem verlassen?',
  partBreak: (user: string) => `Pausen: ${user}`,
  partCategoryBreak: (category: string, user: string) => `Pause ${category}: ${user}`,
  partLimit: (category: string) => `Limit: ${category}`,
  partMode: (category: string) => `Modus: ${category}`,
  partRule: (pattern: string) => `Regel: ${pattern}`,
  partSettings: (fields: number) => (fields === 1 ? 'Einstellungen: 1 Feld' : `Einstellungen: ${fields} Felder`),
  delete: 'Löschen',
  networkError: 'Netzwerkfehler. Ist der Dienst erreichbar?',
  errorPrefix: (message: string) => `Fehler: ${message}`,

  // ── Sign-in (copies of AdminAccessTexts, checked by AdminSpaSourceTests) ──
  setupTitle: 'Web-Verwaltung gesperrt',
  setupText: 'Die Web-Verwaltung ist gesperrt. Richte die Anmeldung in Parental Control Admin auf diesem PC ein.',
  setupHint:
    'Öffne Parental Control Admin, gehe zu Settings und wähle "Set up sign-in". Scanne den QR-Code mit deiner Authenticator-App und gib den angezeigten Code ein.',
  loginTitle: 'Anmeldung',
  loginText: 'Gib den 6-stelligen Code aus deiner Authenticator-App ein.',
  loginCodeLabel: 'Authenticator-Code',
  loginButton: 'Anmelden',
  loginBusy: 'Prüft …',
  loginInvalid: 'Ungültiger Code. Bitte versuche es noch einmal.',
  loginRefused:
    'Die Anmeldung aus diesem Windows-Konto ist nicht möglich. Melde dich mit deinem eigenen Windows-Konto auf diesem PC an, oder nutze ein Handy oder einen Laptop im Heimnetz.',
  // Only if the answer has no text of the service. The text of the service names the end of the block.
  loginBlocked: 'Zu viele falsche Codes. Die Anmeldung ist für einige Zeit gesperrt. Versuche es später noch einmal.',
  loginFormat: 'Der Code hat 6 Ziffern.',

  // ── Policy Server: setup and signed-in page (central-policy-server) ──
  serverSetupTitle: 'Server einrichten',
  serverSetupTokenText:
    'Gib das Setup-Token aus dem Protokoll des Containers ein (docker logs). Es gilt einmal und 24 Stunden.',
  serverSetupTokenLabel: 'Setup-Token',
  serverSetupTokenMissing: 'Gib das Setup-Token ein.',
  serverSetupTokenInvalid:
    'Das Setup-Token ist falsch, schon benutzt oder älter als 24 Stunden. Ein neues Setup-Token zeigt das Protokoll des Containers nach einem Neustart oder nach "pcserver reset-admin".',
  serverSetupNext: 'Weiter',
  serverSetupScanText:
    'Scanne den QR-Code mit deiner Authenticator-App und gib den angezeigten Code ein. Erst dann speichert der Server den Schlüssel.',
  serverSetupQrAlt: 'QR-Code für die Authenticator-App',
  serverSetupSecretLabel: 'Schlüssel zur Eingabe von Hand:',
  serverSetupFinish: 'Einrichten und anmelden',
  serverSetupAlreadyDone: 'Die Anmeldung ist schon eingerichtet. Melde dich mit deiner Authenticator-App an.',
  serverSetupRestart: 'Die Einrichtung ist abgelaufen. Bitte beginne noch einmal.',
  serverHomeTitle: 'Parental Control – Server',

  // ── Policy Server: devices (central-policy-server, spec "Device list") ──
  addPc: 'PC hinzufügen',
  devicesTitle: 'PCs',
  devicesHint: 'Die gekoppelten PCs. Der Server schickt jedem PC seine Regeln als signierte Revision.',
  devicesEmpty: 'Noch kein PC ist gekoppelt. Wähle „PC hinzufügen“.',
  devicesLoadFailed: (message: string) => `Die Liste der PCs ist nicht geladen. ${message}`,
  colPc: 'PC',
  colLastContact: 'Letzter Kontakt',
  colRevision: 'Revision (angewendet / neueste)',
  colDeviceState: 'Zustand',
  neverContact: 'noch nie',
  revisionText: (applied: number | null, newest: number | null) => `${applied ?? '–'} / ${newest ?? '–'}`,
  revisionBehind: 'PC hat die neue Revision noch nicht übernommen',
  deviceCurrent: 'aktuell',
  deviceRemovedBadge: 'entfernt',
  deviceUnconfirmedBadge: 'nicht bestätigt',
  deviceUnconfirmedHint:
    'Der PC hat die Kopplung noch nicht bestätigt. Wenn die Kopplung in Parental Control Admin abgebrochen ist, entferne den PC hier.',
  selectDevice: 'Auswählen',
  selectedBadge: 'ausgewählt',
  removeDevice: 'PC entfernen',
  confirmRemoveDevice: (name: string) =>
    `PC „${name}“ entfernen? Der PC behält seine letzten Regeln, aber er bekommt keine neuen mehr. Für eine neue Kopplung brauchst du einen neuen Pairing-Code.`,
  deviceRemoved: (name: string) => `Der PC „${name}“ ist entfernt.`,
  devicePickerLabel: 'PC auswählen',
  noDeviceSelected: 'Wähle einen PC, dann zeigt die Seite seine Regeln und seine Nutzung.',
  deviceSectionTitle: (name: string) => `Regeln und Nutzung von „${name}“`,

  // ── Policy Server: "PC hinzufügen" (design D7) ──
  pairingTitle: 'PC hinzufügen',
  pairingCreating: 'Der Server erzeugt einen Pairing-Code …',
  pairingFailed: (message: string) => `Der Server hat keinen Pairing-Code erzeugt. ${message}`,
  pairingCodeLabel: 'Pairing-Code',
  pairingExpiresIn: (time: string) => `Gültig noch ${time} und nur für einen PC.`,
  pairingExpired: 'Der Pairing-Code ist abgelaufen.',
  pairingNewCode: 'Neuen Code erzeugen',
  pairingServerUrl: 'Adresse des Servers',
  pairingSigningKey: 'Fingerabdruck des Server-Signaturschlüssels',
  pairingTls: 'Fingerabdruck des Zertifikats (TLS)',
  pairingSteps: [
    'Öffne auf dem PC Parental Control Admin und wähle „Connect to server“.',
    'Gib die Adresse des Servers und den Pairing-Code ein.',
    'Wenn Parental Control Admin den Fingerabdruck des Zertifikats zeigt, vergleiche ihn mit dem TLS-Fingerabdruck hier. Hinter einem Proxy mit einem vertrauenswürdigen Zertifikat (zum Beispiel Tailscale serve) fragt Parental Control Admin nicht danach.',
    'Vergleiche dann den Fingerabdruck des Server-Signaturschlüssels. Bestätige nur, wenn alle Zeichen gleich sind. Sonst brich ab und entferne den PC hier.',
  ],
  pairingAfter: 'Nach der Kopplung steht der PC in der Liste.',

  // ── Policy Server: users and Server Commands (design D18) ──
  deviceUsersTitle: 'Benutzer des PCs',
  deviceUsersHint:
    'Ein Befehl geht sofort an den PC, wenn er verbunden ist. Er gilt 2 Minuten. Danach verfällt er, und der PC führt ihn nie aus.',
  deviceUsersEmpty: 'Der PC hat keine Benutzer gemeldet.',
  commandKind: (kind: string) =>
    ({ lock: 'Sperren', sign_out: 'Abmelden', end_break: 'Pause beenden', end_category_break: 'Kategorie-Pause beenden' } as Record<string, string>)[
      kind
    ] ?? kind,
  commandLockSeconds: (seconds: number) => `Sperren (${seconds} s)`,
  commandUserLabel: (command: string, user: string) => `${command}: ${user}`,
  grantUserLabel: (minutes: number, user: string) => `+${minutes} Min. für ${user}`,
  confirmSignOut: (user: string) =>
    `${user} abmelden? Die angehaltenen Programme laufen zuerst weiter, dann endet die Sitzung. Nicht gespeicherte Arbeit kann verloren gehen.`,
  commandQueued: (command: string, user: string) => `„${command}“ für ${user} ist gesendet. Das Ergebnis steht in der Liste der Befehle.`,
  commandNotSent: (message: string) => `Der Befehl ist nicht gesendet. ${message}`,
  grantSaved: (minutes: number, user: string) =>
    `${minutes} Bonusminuten für ${user} sind gespeichert. Der PC bekommt sie mit der nächsten Revision.`,
  serverLockText: (user: string) =>
    `Der PC zeigt ${user} einen Countdown und sperrt dann die Sitzung. Kein Programm wird beendet.`,
  lockSecondsLabel: 'Countdown in Sekunden (5 bis 60)',
  lockSecondsInvalid: 'Der Countdown muss eine ganze Zahl von 5 bis 60 Sekunden sein.',
  lockMessageLabel: 'Nachricht an das Kind (freiwillig)',
  commandsTitle: 'Befehle',
  commandsEmpty: 'Noch keine Befehle.',
  commandsLoadFailed: (message: string) => `Die Befehle sind nicht geladen. ${message}`,
  colTime: 'Zeit',
  colCommand: 'Befehl',
  colCommandState: 'Status',
  colResult: 'Ergebnis',
  commandState: (state: string) =>
    (
      {
        waiting: 'wartet',
        delivered: 'zugestellt',
        done: 'erledigt',
        failed: 'fehlgeschlagen',
        expired: 'abgelaufen',
      } as Record<string, string>
    )[state] ?? state,
  commandResult: (result: string) =>
    (
      {
        done: 'erledigt',
        not_signed_in: 'nicht angemeldet',
        no_break: 'keine Pause',
        failed: 'Fehler',
      } as Record<string, string>
    )[result] ?? result,

  // ── Policy Server: usage summaries (design D14; text only) ──
  usageTitle: 'Nutzung (Tageswerte des PCs)',
  usageHint: 'Die Tageswerte, die der PC hochlädt. Programmnamen und Pfade kommen vom PC und erscheinen nur als Text.',
  usageFrom: 'Von',
  usageTo: 'Bis',
  usageRangeInvalid: (maxDays: number) => `Das Startdatum muss vor dem Enddatum liegen, mit höchstens ${maxDays} Tagen.`,
  usageEmpty: 'Keine Tageswerte in diesem Zeitraum.',
  usageLoadFailed: (message: string) => `Die Nutzung ist nicht geladen. ${message}`,
  usageDayTitle: (date: string, user: string) => `${date} – ${user}`,
  usageMinutes: (used: string, bonus: string) => `Genutzt: ${used} • Bonus: ${bonus}`,
  usageCategories: 'Kategorien',
  usageApps: 'Programme',
  usageBlocked: 'Gesperrte Programme',
  usageRequests: 'Anfragen',
  usageNone: 'keine',
  usageBlockedCounts: (closed: number, suspended: number) => `${closed}× beendet, ${suspended}× angehalten`,
  usageRequestKind: (kind: string) =>
    ({ extension: 'Mehr Zeit', schedule_change: 'Zeitplan-Änderung' } as Record<string, string>)[kind] ?? kind,
  usageReceived: (time: string) => `Vom PC empfangen: ${time}`,

  // ── Policy Server: the cards ──
  serverSettingsHint:
    'Diese Einstellungen gelten für alle PCs. Bot-Token und Chat-ID von Telegram richtest du auf jedem PC in Parental Control Admin ein.',
  serverCategoriesHint: 'Kategorie-Limits und Regeln ohne „nur für diesen PC“ gelten für alle PCs.',
  deviceScopeOption: 'nur für diesen PC',
  deviceScopeHint: 'Die Regel gilt nur für den ausgewählten PC, zum Beispiel für einen Ordner auf diesem PC.',
  deviceScopeBadge: 'nur dieser PC',
  breakOnBadge: 'An',

  // ── PC in Server Mode (design D12). managedText is a copy of ServerModeTexts.Managed (AdminSpaSourceTests). ──
  managedTitle: 'Parental Control',
  managedText: (server: string) => `Dieser PC wird vom Server ${server} verwaltet.`,
  managedTextNoAddress: 'Dieser PC wird von einem Policy-Server verwaltet.',
  managedLink: 'Zur Web-Verwaltung des Servers',

  // ── Header ──
  headerTitle: 'Parental Control – Fernverwaltung',
  settings: 'Einstellungen',
  checkUpdate: 'Update suchen',
  refresh: 'Aktualisieren',
  logout: 'Abmelden',
  updateAvailableBadge: (version: string) => `Update ${version} verfügbar`,

  // ── Sessions ──
  sessionsTitle: 'Aktive Sitzungen',
  sessionsEmpty: 'Gerade ist keine Sitzung aktiv.',
  colUser: 'Benutzer',
  colActivity: 'Aktuelle Aktivität',
  colRemaining: 'Restzeit',
  colCurfew: 'Erlaubte Zeit',
  colActions: 'Aktionen',
  sessionLabel: (id: number) => `Sitzung ${id}`,
  adminBadge: 'Admin',
  lockedBadge: 'Gesperrt (pausiert)',
  idle: 'Inaktiv',
  noCurfew: 'Keine',
  liveTitle: 'Programm im Vordergrund',
  idleTitle: 'Inaktiv',
  remaining: (left: number, total: number) => `${left} / ${total} Min.`,
  actionPrompt: 'Nachricht',
  actionScreen: 'Bildschirm',
  actionSchedule: 'Zeitplan',
  actionLock: 'Sperren',
  actionGrant: (minutes: number) => `+${minutes} Min.`,
  actionLogoff: 'Sitzung beenden',
  confirmGrant: (minutes: number, user: string) => `${user} ${minutes} Bonusminuten geben?`,
  confirmLogoff: (id: number) => `Sitzung ${id} abmelden? Ungespeicherte Arbeit geht verloren.`,

  // ── Grace Requests ──
  requestsTitle: 'Anfragen für mehr Zeit',
  requestsEmpty: 'Heute gibt es keine Anfragen.',
  colRequest: 'Anfrage',
  colReason: 'Grund',
  colAction: 'Aktion',
  requestMinutes: (minutes: number) => `+${minutes} Min.`,
  approve: 'Annehmen',
  decline: 'Ablehnen',
  requestStatus: (status: string) =>
    ({ PENDING: 'Offen', APPROVED: 'Angenommen', DECLINED: 'Abgelehnt' } as Record<string, string>)[status] ?? status,

  // ── Managed users ──
  usersTitle: 'Kinderkonten und Wochenpläne',
  usersHint: 'Tageslimit, erlaubte Zeit und abweichende Tage für jedes Kinderkonto.',
  usersEmpty: 'Es gibt noch kein eingeschränktes Kinderkonto.',
  colQuota: 'Tageslimit',
  colWindow: 'Erlaubte Zeit',
  colCustom: 'Abweichende Tage',
  minutesShort: (minutes: number) => `${minutes} Min.`,
  customDays: (count: number) => (count === 1 ? '1 abweichender Tag' : `${count} abweichende Tage`),
  allStandard: 'Alle Tage Standard',
  manageSchedule: 'Zeitplan bearbeiten',

  // ── Breaks (usage-breaks) ──
  breaksTitle: 'Pausen',
  breaksHint: (useMin: number, useMax: number, breakMin: number, breakMax: number) =>
    `Nach höchstens N Minuten Nutzung am Stück sperrt der PC für M Minuten. Die Programme bleiben offen. ` +
    `Mit einem Tageslimit teilt der PC die Zeit in gleich lange Blöcke. ` +
    `N: ${useMin} bis ${useMax} Min., M: ${breakMin} bis ${breakMax} Min.`,
  breaksEmpty: 'Es gibt noch kein eingeschränktes Kinderkonto.',
  breaksLoadFailed: 'Die Pausen sind nicht geladen.',
  colBreakOn: 'Aktiv',
  colUseMinutes: 'Nutzung N (Min.)',
  colBreakMinutes: 'Pause M (Min.)',
  colBreakState: 'Stand',
  breakOnLabel: (user: string) => `Pausen für ${user} aktiv`,
  useMinutesLabel: (user: string) => `Nutzung N in Minuten für ${user}`,
  breakMinutesLabel: (user: string) => `Pause M in Minuten für ${user}`,
  breakEnd: 'Pause beenden',
  breakEndLabel: (user: string) => `Pause von ${user} beenden`,
  breakRunning: (time: string) => `Pause bis ${time} Uhr`,
  breakUse: (used: number, total: number) => `${used} / ${total} Min. am Stück`,
  breakOff: 'Aus',
  // even-break-pacing (design D8): the Break Plan of today, e.g. "Heute: 3 × 40 Min., 2 Pausen". bonus-into-current-block
  // (design D5): the Bonus Minutes add no block, e.g. "Heute: 2 × 60 Min. + 15 Min. Bonus, 1 Pause".
  breakPlan: (blocks: number, shortest: number, longest: number, breaks: number, bonus = 0) =>
    `Heute: ${blocks} × ${shortest === longest ? longest : `${shortest}–${longest}`} Min.` +
    (bonus > 0 ? ` + ${bonus} Min. Bonus, ` : ', ') +
    (breaks === 0 ? 'keine Pause' : breaks === 1 ? '1 Pause' : `${breaks} Pausen`),
  breakRangeError: (useMin: number, useMax: number, breakMin: number, breakMax: number) =>
    `N muss zwischen ${useMin} und ${useMax} liegen, M zwischen ${breakMin} und ${breakMax}.`,
  confirmEndBreak: (user: string) =>
    `Die Pause von ${user} jetzt beenden? Der PC bleibt gesperrt, bis ${user} ihn entsperrt.`,
  breakEnded: (user: string) => `Die Pause von ${user} ist beendet.`,
  breakNotRunning: 'Es läuft keine Pause mehr.',

  // ── Category Breaks (category-breaks, design D11) ──
  categoryBreaksTitle: 'Pausen pro Kategorie',
  categoryBreaksHint: (useMin: number, useMax: number, breakMin: number, breakMax: number) =>
    `Nach höchstens N Minuten Spielzeit einer Kategorie pausiert der PC nur die Programme dieser Kategorie für M Minuten. ` +
    `Die Programme bleiben offen, andere Programme laufen weiter. Mit einem Kategorie-Limit teilt der PC die Spielzeit in gleich lange Blöcke. ` +
    `N: ${useMin} bis ${useMax} Min., M: ${breakMin} bis ${breakMax} Min.`,
  categoryBreaksLoadFailed: 'Die Pausen pro Kategorie sind nicht geladen.',
  categoryBreakUnsupported: 'Dieser PC kennt Kategorie-Pausen noch nicht. Aktualisiere zuerst Parental Control auf diesem PC.',
  categoryBreakUserTitle: (user: string) => `Pausen pro Kategorie für ${user}`,
  categoryBreakOnLabel: (category: string, user: string) => `Pause für ${category} von ${user} aktiv`,
  categoryBreakUseLabel: (category: string, user: string) => `Spielzeit N in Minuten für ${category} von ${user}`,
  categoryBreakMinutesLabel: (category: string, user: string) => `Pause M in Minuten für ${category} von ${user}`,
  // The visible text differs from the end button of the session Break (issue #136).
  categoryBreakEnd: (category: string) => `Pause für ${category} beenden`,
  categoryBreakEndLabel: (category: string, user: string) => `Pause für ${category} von ${user} beenden`,
  categoryBreakRunning: (time: string) => `Pause bis ${time} Uhr`,
  categoryBreakPlay: (used: number, total: number) => `${used} / ${total} Min. genutzt`,
  confirmEndCategoryBreak: (category: string, user: string) =>
    `Die Pause für ${category} von ${user} jetzt beenden? Die Programme laufen dann weiter.`,
  categoryBreakEnded: (category: string, user: string) => `Die Pause für ${category} von ${user} ist beendet.`,
  categoryBreakNotRunning: 'Für diese Kategorie läuft keine Pause mehr.',
  categoryBreakLockedOn: 'An, aber der PC kennt die Regel nicht. Schalte sie aus und speichere.',
  colPlayMinutes: 'Spielzeit N (Min.)',

  // ── Screen captures ──
  capturesTitle: 'Bildschirm',
  watchActive: 'Beobachtung aktiv (alle 10 s)',
  captureNow: 'Jetzt aufnehmen',
  captureBusy: 'Nimmt auf …',
  watchStart: 'Beobachten (10 s)',
  watchStop: 'Beobachtung beenden',
  sendTelegram: 'An Telegram senden',
  sendingTelegram: 'Sendet …',
  capturePlaceholder: 'Noch keine Aufnahme. Wähle „Jetzt aufnehmen“ oder „Beobachten“.',
  captureAlt: 'Bildschirmaufnahme',
  recentCaptures: 'Letzte Aufnahmen',
  captureCount: (count: number) => (count === 0 ? 'keine' : count === 1 ? '1 Aufnahme' : `${count} Aufnahmen`),
  noCaptures: 'Noch keine Aufnahmen',
  captureMeta: (width: number, height: number, kb: number) => `${width}×${height} • ${kb} KB`,
  captureTrigger: (trigger: string) =>
    (
      ({ MANUAL: 'manuell', WATCH: 'Beobachtung', TELEGRAM: 'Telegram' }) as Record<string, string>
    )[trigger] ?? trigger,
  noActiveChild: 'Kein aktives Kinderkonto für eine Aufnahme gefunden.',
  noCaptureLoaded: 'Keine Aufnahme geladen.',
  telegramSent: 'Die Aufnahme ist an Telegram gesendet.',
  telegramFailed: 'Senden an Telegram fehlgeschlagen. Sind Bot-Token und Chat-ID eingerichtet?',
  captureFailed: 'Die Aufnahme ist fehlgeschlagen.',
  enlarge: 'Vergrößern',

  // ── App Categories ──
  categoriesTitle: 'App-Kategorien und Limits',
  categoriesHint:
    'Wenn eine Kategorie keine Zeit mehr hat, pausiert der Dienst ihre Programme. Er schließt sie nicht. Sie laufen morgen oder nach Bonusminuten weiter. Leeres Feld = kein Limit. Wochenende = Samstag und Sonntag. Werte von 0 bis 1440 Minuten.',
  colCategory: 'Kategorie',
  colWeekday: 'Werktag (Min.)',
  colWeekend: 'Wochenende (Min.)',
  colUsedToday: 'Heute genutzt',
  noLimit: 'kein Limit',
  systemNeverLimited: 'System hat nie ein Limit',
  colMode: 'Modus',
  modeName: (mode: CategoryMode): string => (({ allowed: 'Erlaubt', blocked: 'Gesperrt' }) as const)[mode],
  modeHint:
    'Modus „Gesperrt“: Das Kind kann kein Programm dieser Kategorie starten. Ein Programm, das schon läuft, pausiert. Eine App-Regel mit der Ausnahme „Immer erlauben“ bleibt erlaubt.',
  modeLockedHint: 'System und Unbekannt kann man nicht sperren.',
  categoryName: (category: Category): string =>
    (
      {
        Games: 'Spiele',
        Video: 'Video',
        Social: 'Soziale Medien',
        Study: 'Lernen',
        Creative: 'Kreativ',
        System: 'System',
        Unknown: 'Unbekannt',
        Browser: 'Browser',
      } as const
    )[category],
  categoriesLoadFailed: (message: string) => `Kategorien nicht geladen: ${message}`,

  // ── App Rules ──
  rulesTitle: 'App-Regeln',
  rulesHint:
    'Eine Regel ordnet eine exe einer Kategorie zu: über den Dateinamen (zum Beispiel RobloxPlayerBeta.exe), über einen Ordner (zum Beispiel C:\\Games\\) oder als Store-App über den Paketfamiliennamen (zum Beispiel Microsoft.WindowsNotepad_8wekyb3d8bbwe). Eine Dateinamen-Regel gewinnt gegen eine Store-App-Regel, eine Store-App-Regel gegen jede Ordner-Regel, und der längste Ordner gewinnt. Eine exe ohne Regel ist in „Unbekannt“.',
  appLimitHint:
    'App-Limit: Es teilt die Zeit seiner Kategorie. Die App stoppt, wenn alle Programme der Kategorie zusammen das App-Limit erreichen. Beispiel: Spiele 120, Minecraft 180 → die anderen Spiele stoppen bei 120 Minuten Spiele, Minecraft bei 180. Ein App-Limit unter dem Kategorie-Limit stoppt die App früher.',
  rulesEmpty: 'Keine Regeln. Jedes Programm ist in „Unbekannt“.',
  colType: 'Typ',
  colPattern: 'Dateiname / Ordner / Store-App',
  colAppLimitWeekday: 'App-Limit Werktag',
  colAppLimitWeekend: 'App-Limit Wochenende',
  matchFile: 'Dateiname',
  matchFolder: 'Ordner',
  matchPackage: 'Store-App',
  defaultRule: 'Standard',
  categoryPlaceholder: 'Kategorie',
  patternPlaceholder: 'spiel.exe oder C:\\Games\\',
  packagePlaceholder: 'Microsoft.WindowsNotepad_8wekyb3d8bbwe',
  appLimitWeekdayPlaceholder: 'App-Limit Werktag',
  appLimitWeekendPlaceholder: 'App-Limit Wochenende',
  addRule: 'Regel hinzufügen',
  deleteRule: (pattern: string) => `Regel für ${pattern} löschen`,
  confirmDeleteRule: (pattern: string) => `Die Regel für ${pattern} löschen?`,
  notAdded: (message: string) => `Nicht hinzugefügt: ${message}`,
  notDeleted: (message: string) => `Nicht gelöscht: ${message}`,
  notAssigned: (message: string) => `Nicht zugeordnet: ${message}`,

  // ── Blocked programs ──
  colException: 'Ausnahme',
  exceptionName: (exception: RuleException): string =>
    (({ inherit: 'Wie Kategorie', allow: 'Immer erlauben', block: 'Immer sperren' }) as const)[exception],
  effectiveBlocked: 'gesperrt',
  defaultBrowserBadge: 'Standard-Browser',
  blockHint:
    'Gesperrt: Parental Control schließt das Programm sofort beim Start, und das Kind bekommt eine Nachricht. Ein Programm, das schon läuft, pausiert. Die 15 Standard-Browser sind in der Kategorie „Browser“, die gesperrt ist. System-Regeln und Programme von Windows und Parental Control kann man nicht sperren.',
  edgePdfHint:
    'Hinweis: Wenn Edge (msedge.exe) gesperrt ist, öffnet Windows PDF-Dateien nicht mehr in Edge. Installiere ein anderes PDF-Programm und mache es zum Standard für PDF-Dateien.',
  blockedStartsTitle: 'Gesperrte Starts',
  blockedStartsHint: 'Versuche des Kindes, ein gesperrtes Programm zu starten: pro Programm und Tag die Anzahl und die Zeit des ersten und letzten Versuchs.',
  blockedStartsDate: 'Datum der gesperrten Starts',
  blockedStartsEmpty: 'An diesem Tag gibt es keine gesperrten Starts.',
  blockedStartsLoadFailed: (message: string) => `Gesperrte Starts nicht geladen: ${message}`,
  colClosed: 'Geschlossen',
  colSuspended: 'Pausiert',
  colFirstTry: 'Erster Versuch',
  colLastTry: 'Letzter Versuch',
  colPath: 'Pfad',

  // ── Activity ──
  activityTitle: 'App-Nutzung und Bildschirmzeit',
  activityHint: 'Programme im Vordergrund und ihre Zeit über den Tag.',
  totalTime: (text: string) => `Gesamt: ${text}`,
  allUsers: 'Alle Benutzer',
  today: 'Heute',
  yesterday: 'Gestern',
  pastWeek: 'Letzte 7 Tage',
  dateInputLabel: 'Datum',
  timelineTitle: '24-Stunden-Verlauf (00:00 – 23:00)',
  timelineDay: (date: string) => `Datum: ${date}`,
  timelineWeek: (date: string) => `Letzte 7 Tage (bis ${date})`,
  timelineHour: (hour: number, minutes: number) =>
    `${String(hour).padStart(2, '0')}:00 – ${String(hour + 1).padStart(2, '0')}:00: ${minutes} Min. aktiv`,
  topApps: 'Anteil der Programme',
  appsLogged: (count: number) => `${count} Programme`,
  activityEmpty: 'Im gewählten Zeitraum ist keine Nutzung erfasst.',
  colProcess: 'Programm',
  colWindowTitle: 'Fenstertitel',
  colShare: 'Anteil',
  colDuration: 'Dauer',
  noFileRule: '(keine eigene Regel)',
  assignCategory: (app: string) => `Kategorie für ${app}`,
  // app-identity: the App Name first, the exe name next to it, the path as a tooltip.
  appLabel: (appName: string | null | undefined, processName: string) => (appName ? `${appName} (${processName})` : processName),
  exePathTooltip: (path: string | null | undefined) => (path ? `Pfad: ${path}` : 'Pfad unbekannt'),
  footer: 'Parental Control Fernverwaltung • Nutzungsanzeige nach dem Vorbild von ActivityWatch',

  // ── Lock dialog ──
  lockTitle: 'Sitzung sperren',
  lockText: (user: string) =>
    `Die Sitzung von ${user} sperren. Der Bildschirm wird gesperrt und die Zeit zählt nicht weiter.`,
  lockDelayLabel: 'Warnung vor der Sperre',
  lockDelay: (seconds: number) => (seconds === 60 ? '1 Minute' : `${seconds} Sekunden`),
  lockConfirm: 'Jetzt sperren',

  // ── Prompt dialog ──
  promptTitle: (user: string) => `Nachricht an ${user}`,
  promptText: 'Die Nachricht erscheint auf dem Bildschirm des Benutzers. Er kann innerhalb von 120 Sekunden antworten.',
  promptMessageLabel: 'Nachricht',
  promptMessagePlaceholder: 'Zum Beispiel: Kommst du zum Mittagessen?',
  promptMonitorLabel: 'Bildschirm',
  monitorAuto: 'Automatisch (aktiver Bildschirm)',
  monitorPrimary: 'Monitor 1 (Hauptbildschirm)',
  monitorSecondary: 'Monitor 2',
  promptUrgencyLabel: 'Dringlichkeit',
  urgencyNormal: 'Normal',
  urgencyUrgent: 'Dringend (mit Ton)',
  promptOptionsLabel: 'Eigene Antworten (optional, mit | trennen)',
  promptOptionsPlaceholder: 'Zum Beispiel: Jetzt|In 10 Min. (leer = Standardantworten)',
  promptSend: 'Senden',
  promptEmpty: 'Die Nachricht darf nicht leer sein.',
  promptSent: (user: string) => `Die Nachricht ist an ${user} gesendet.`,
  promptFailed: (message: string) => `Nachricht nicht gesendet: ${message}`,

  // ── Schedule dialog ──
  scheduleTitle: (user: string) => `Zeitplan: ${user}`,
  scheduleLoadFailed: 'Der Zeitplan ist nicht geladen.',
  baseTitle: 'Standard (gilt für alle Tage ohne Haken)',
  baseMinutes: 'Minuten pro Tag',
  baseStart: 'Erlaubt ab',
  baseEnd: 'Erlaubt bis',
  presetSchool: 'Schultage (Mo–Fr 90 Min., 15:00–20:00)',
  presetWeekend: 'Wochenende (Sa–So 240 Min., 08:00–22:00)',
  presetReset: 'Alle Tage auf Standard',
  colDay: 'Tag',
  colCustomDay: 'Abweichend?',
  colMinutes: 'Minuten',
  customDayLabel: (day: string) => `${day} abweichend`,
  dayMinutesLabel: (day: string) => `Minuten am ${day}`,
  dayStartLabel: (day: string) => `${day} erlaubt ab`,
  dayEndLabel: (day: string) => `${day} erlaubt bis`,
  dayName: (dayOfWeek: number) =>
    ['Sonntag', 'Montag', 'Dienstag', 'Mittwoch', 'Donnerstag', 'Freitag', 'Samstag'][dayOfWeek] ?? String(dayOfWeek),
  exceptionsTitle: 'Kommende Ausnahmen (einzelne Tage)',
  colDate: 'Datum',
  exceptionsEmpty: 'Keine kommenden Ausnahmen',
  exceptionDate: 'Datum der Ausnahme',
  exceptionMinutes: 'Minuten der Ausnahme',
  exceptionStart: 'Ausnahme erlaubt ab',
  exceptionEnd: 'Ausnahme erlaubt bis',
  addException: 'Ausnahme hinzufügen',
  confirmDeleteException: (date: string) => `Die Ausnahme für ${date} löschen?`,
  selectDate: 'Bitte wähle ein Datum.',
  exceptionAddFailed: 'Die Ausnahme ist nicht gespeichert.',
  exceptionDeleteFailed: 'Die Ausnahme ist nicht gelöscht.',
  invalidBaseMinutes: 'Die Minuten pro Tag müssen zwischen 1 und 1440 liegen.',
  invalidBaseWindow: 'Die erlaubte Zeit ist ungültig: der Beginn muss vor dem Ende liegen.',
  saveSchedule: 'Zeitplan speichern',
  scheduleSaveFailed: 'Der Zeitplan ist nicht gespeichert.',

  // ── Update dialog ──
  updateTitle: 'Software-Update',
  updateChecking: 'Sucht nach Updates …',
  updateFailed: (message: string) => `Die Suche nach Updates ist fehlgeschlagen: ${message}`,
  updateNew: 'Neue Version verfügbar',
  updateVersions: (current: string, latest: string) => `Aktuelle Version: ${current} • Neue Version: ${latest}`,
  updateNotesFallback: 'Verbesserungen und neue Funktionen.',
  updateWarning: 'Das Update lädt das Installationsprogramm und startet den Dienst und den Agent neu.',
  updateCurrent: (current: string) => `Die neueste Version ist installiert (${current}).`,
  updateApply: 'Herunterladen und installieren',
  updateApplying: 'Lädt und installiert …',
  updateStarted: 'Das Update läuft.',
  updateApplyFailed: (message: string) => `Das Update ist fehlgeschlagen: ${message}`,

  // ── Settings dialog ──
  settingsTitle: 'Einstellungen',
  settingsText: 'Telegram-Nachrichten bei Anmeldungen und Pausen, Anfragen und Warnungen, und Texte für das Kind.',
  maxDailyRequestsLabel: 'Anfragen pro Tag, die das Kind senden darf (0 = keine Anfragen)',
  maxDailyRequestsInvalid: 'Die Zahl der Anfragen pro Tag muss eine ganze Zahl von 0 bis 100 sein.',
  alertIntervalsLabel:
    'Warnungen an das Kind vor dem Ende der Bildschirmzeit oder des Zeitfensters, in Minuten mit Komma getrennt (zum Beispiel 15,5,1; leer = keine Warnung)',
  languagePresetLabel: 'Sprache der Texte für das Kind',
  languagePresetNames: { de: 'Deutsch', en: 'Englisch' },
  languagePresetHint: 'Ein Wechsel der Sprache ersetzt nur die Texte, die du nicht geändert hast.',
  telegramMissing:
    'Bot-Token oder Chat-ID von Telegram sind noch nicht eingerichtet. Richte sie in Parental Control Admin auf diesem PC ein.',
  notifySignIn: 'Nachricht bei Anmeldung eines Kinderkontos',
  notifySignOut: 'Nachricht bei Abmeldung eines Kinderkontos',
  notifyAdminLogon: 'Sicherheitswarnung bei Anmeldung eines Administrators',
  promptPresetsLabel: 'Vorgefertigte Antworten auf Nachrichten (eine pro Zeile)',
  msgCategoryWarnLabel: 'Warnung an das Kind vor dem Kategorie-Limit. Platzhalter: {name}, {minutes}',
  msgCategorySuspendedLabel: 'Nachricht, wenn die Programme einer Kategorie pausieren. Platzhalter: {name}',
  notifyBreak: 'Nachricht bei Beginn einer Pause',
  msgBreakWarnLabel: 'Warnung an das Kind vor einer Pause. Platzhalter: {minutes}',
  msgBreakStartLabel: 'Nachricht beim Beginn einer Pause. Platzhalter: {minutes}, {break_end}',
  msgBreakRunningLabel: 'Nachricht, wenn das Kind den PC während der Pause entsperrt. Platzhalter: {minutes}, {break_end}',
  notifyBlockedTelegram: 'Nachricht, wenn das Kind ein gesperrtes Programm starten will (einmal pro Programm und Tag)',
  msgProgramBlockedLabel: 'Nachricht an das Kind, wenn ein gesperrtes Programm startet. Platzhalter: {name}',
  probeLocksEnforced:
    'Sperren der Fensterprüfung einschalten: Der PC sperrt, wenn der Dienst nicht sehen kann, welches Programm vorne ist. Aus: Der Dienst meldet nur, wann er sperren würde.',
  probeWouldLockEvents: (count: number) => `Meldungen „würde sperren“ in den letzten 7 Tagen: ${count}`,
  // server-telegram (design D2, D3, D11): the Telegram card of the Policy Server.
  telegramTitle: 'Telegram-Bot',
  telegramHint:
    'Ein Bot für alle PCs: Die PCs schicken ihre Meldungen und die Anfragen der Kinder an den Server, und der Server schickt sie in den verbundenen Chat. Nur dieser Chat kann antworten.',
  telegramLoadFailed: (message: string) => `Der Stand des Bots ist nicht geladen. ${message}`,
  telegramNoBot: 'Es ist noch kein Bot eingerichtet. Erzeuge bei @BotFather einen Bot und trage hier seinen Token ein.',
  telegramBot: (name: string) => `Bot: @${name}`,
  telegramTokenLabel: 'Bot-Token (von @BotFather)',
  telegramTokenHint: 'Der Token wird nur gespeichert, nie angezeigt.',
  telegramSaveToken: 'Token speichern',
  telegramReplaceToken: 'Token ersetzen',
  telegramTokenSaved: 'Der Bot-Token ist gespeichert.',
  telegramRemoveToken: 'Bot entfernen',
  telegramConfirmRemove: 'Den Bot vom Server entfernen? Der verbundene Chat wird auch getrennt.',
  telegramTokenRemoved: 'Der Bot ist entfernt.',
  telegramLastError: (text: string) => `Letzter Fehler: ${text}`,
  telegramLastOk: (time: string) => `Zuletzt erreichbar: ${time}`,
  telegramChatNone: 'Es ist noch kein Chat verbunden.',
  telegramChatBound: (title: string) => `Verbundener Chat: ${title}`,
  telegramChatUnknownTitle: 'ohne Namen',
  telegramNewCode: 'Chat verbinden',
  telegramCodeSteps: 'Sende diesen Befehl innerhalb von 10 Minuten in einem privaten Chat an den Bot, oder öffne den Link auf dem Handy:',
  telegramOpenLink: 'In Telegram öffnen',
  telegramUnbind: 'Chat trennen',
  telegramConfirmUnbind: 'Den Chat trennen? Danach bekommt kein Chat mehr Meldungen, bis du einen neuen verbindest.',
  telegramUnbound: 'Der Chat ist getrennt.',
  telegramTest: 'Testnachricht senden',
  telegramTestSent: 'Die Testnachricht ist gesendet.',
  telegramOfferTitle: 'Ein PC bietet seinen Bot an',
  telegramOffer: (pc: string, bot: string, until: string) =>
    `Der PC „${pc}“ bietet den Bot @${bot} an (gültig bis ${until}). Übernimm ihn nur, wenn du das in der Admin-App dieses PCs gewählt hast.`,
  telegramAcceptOffer: 'Übernehmen',
  telegramRejectOffer: 'Ablehnen',
  telegramOfferAccepted: 'Der Bot ist übernommen. Verbinde jetzt den Chat.',
  telegramOfferRejected: 'Das Angebot ist abgelehnt.',
  settingsLoadFailed: 'Die Einstellungen sind nicht geladen.',

  // ── The frame of the page: sidebar, top bar, theme (web-admin-ui-kit, ADR 0018) ──
  navLabel: 'Bereiche',
  navOpen: 'Menü öffnen',
  navClose: 'Menü schließen',
  navOverview: 'Übersicht',
  navPcs: 'PCs',
  navTimes: 'Zeiten & Pausen',
  navApps: 'Kategorien & Apps',
  navUsage: 'Nutzung',
  navTelegram: 'Telegram',
  navScreen: 'Bildschirm',
  shellServer: 'Server',
  shellPc: 'Dieser PC',
  themeToDark: 'Dunkles Design',
  themeToLight: 'Helles Design',
  deviceLastContact: (time: string) => `Letzter Kontakt: ${time}`,
  navSettings: 'Einstellungen',
  navUpdate: 'Update',
  updateAvailableLink: 'Zum Update',

  // ── The page "Übersicht": one tile for each child (ADR 0018) ──
  overviewChildren: 'Kinder heute',
  overviewUsed: (used: number) => `${used} Min. genutzt`,
  overviewOf: (allowed: number) => `von ${allowed} Min.`,
  overviewLeft: (left: number) => `noch ${left} Min.`,
  overviewNoLimit: 'Ohne Zeitlimit',
  overviewNoTime: 'Heute keine Zeit',
  overviewMeter: (used: number, allowed: number) => `${used} von ${allowed} Minuten genutzt`,
  stateActive: 'Aktiv',
  stateLocked: 'Gesperrt',
  stateBreak: (time: string) => `Pause bis ${time} Uhr`,
  stateSignedOut: 'Nicht angemeldet',
  stateTimeUp: 'Zeit aufgebraucht',
  nextBreakIn: (minutes: number) => `Nächste Pause in ${minutes} Min. Nutzung`,
  nextBreakRule: (use: number, pause: number) => `Pause nach ${use} Min. für ${pause} Min.`,
  nextBreakNone: 'Keine Pausen-Regel',
  overviewReported: (time: string) => `Stand vom PC: ${time} Uhr`,
  overviewNotReported: 'Der PC hat heute noch keine Nutzung gesendet.',
  overviewServerHint: 'Der Server sieht keine Live-Sitzungen. Die Minuten sendet der PC alle 5 Minuten; Befehle gehen beim nächsten Kontakt an den PC.',
  overviewNoChildren: 'Dieser PC hat kein Kinderkonto.',
  overviewNoDevices: 'Noch kein PC verbunden. Füge den PC des Kindes hinzu.',
  overviewDevicePage: 'PCs verwalten',
  pcOnline: 'Online',
  pcOffline: 'Offline',
  childActionsLabel: (user: string) => `Schnellaktionen für ${user}`,
  overviewRefreshFailed: 'Die Übersicht ist nicht geladen.',

  // Heute (bedtime-extension): Befehle, die sofort wirken.
  todayTitle: 'Heute',
  todayCardTitle: 'Nur für heute',
  todayHint: 'Diese Knöpfe wirken sofort und nur für heute. Morgen gilt wieder der normale Plan.',
  todayEnd: (end: string) => `Heute bis ${end} Uhr`,
  todayExtended: 'verlängert',
  todayNormalEnd: (end: string) => `sonst ${end} Uhr`,
  todayNoSchedule: 'Heute kein Zeitplan',
  todayPlus: (minutes: number) => `+${minutes} Min.`,
  todayPlusLabel: (minutes: number, user: string) => `Heute ${minutes} Minuten länger für ${user}`,
  todayNoEnd: 'Kein Ende heute',
  todayNoEndLabel: (user: string) => `Kein Ende heute für ${user}`,
  todayBreaksOff: 'Pausen heute aus',
  todayBreaksOn: 'Pausen wieder an',
  todayBreaksOffBadge: 'Pausen heute aus',
  todayBreaksOffLabel: (user: string) => `Pausen heute aus für ${user}`,
  todayBreaksOnLabel: (user: string) => `Pausen wieder an für ${user}`,
  todayBreaksFeatureMissing: 'Dieser PC kennt „Pausen heute aus“ noch nicht. Bitte aktualisiere Parental Control auf dem PC.',
  todayMoved: (user: string, end: string) => `${user} darf heute bis ${end} Uhr.`,
  todayBreaksOffDone: (user: string) => `Pausen für ${user} heute aus. Morgen gelten sie wieder.`,
  todayBreaksOnDone: (user: string) => `Die Pausen für ${user} gelten heute wieder.`,
  todayLoadFailed: 'Der Stand von heute ist nicht geladen.',
  todayGroupLabel: (user: string) => `Heute für ${user}`,
  approveUntil: (end: string) => `Annehmen (bis ${end})`,
  approveUntilHint: (end: string) => `Das Ende von heute geht auf ${end} Uhr, damit die Zeit reicht.`,
  offTodayBadge: 'Heute aus',
}

export type Strings = typeof de
