// The JSON of the admin routes in src/ParentalControl.Service/Web/WebServerHost.cs.
// Text fields can come from the child's PC (exe names, window titles, user names, reasons).
// React renders them as text; never render them as HTML.

/** The App Categories of the service (AppCategories.All). The API uses these English names. */
export const CATEGORIES = ['Games', 'Video', 'Social', 'Study', 'Creative', 'System', 'Unknown', 'Browser'] as const
export type Category = (typeof CATEGORIES)[number]

/** The Category Mode (category-allow-deny): no program of a `blocked` category starts. */
export const CATEGORY_MODES = ['allowed', 'blocked'] as const
export type CategoryMode = (typeof CATEGORY_MODES)[number]

/** The Rule Exception: `inherit` follows the Category Mode, `allow` and `block` win over it. */
export const RULE_EXCEPTIONS = ['inherit', 'allow', 'block'] as const
export type RuleException = (typeof RULE_EXCEPTIONS)[number]

export type DateRange = 'day' | 'week'

export interface DashboardQuery {
  user: string
  date: string
  range: DateRange
}

export interface Session {
  sessionId: number
  username: string
  userId: number
  isRestricted: boolean
  isLocked: boolean
  remainingMinutes: number
  totalAllowed: number
  /** "HH:mm–HH:mm", or "None" without a limit. */
  curfew: string
  /** "process — title", the process name, or "Inactive / Idle". */
  currentApp: string
  isAppLive: boolean
}

export type GraceRequestStatus = 'PENDING' | 'APPROVED' | 'DECLINED'

export interface GraceRequest {
  id: number
  username: string
  requestedMinutes: number
  reason: string | null
  status: GraceRequestStatus | string
  createdAt: string
  /**
   * The Fitting End ("HH:mm") of a pending request for minutes of today, if the granted time does not fit before
   * today's end. The approval moves today's end to it (bonus-moves-today-end, design D3). Null or missing: the time fits.
   */
  fitEnd?: string | null
}

export interface ManagedUser {
  id: number
  username: string
  baseMinutes: number
  baseStart: string
  baseEnd: string
  customCount: number
}

/** The rule that matches the app of an App Usage row most narrowly (app-identity, design D6). */
export interface RuleTarget {
  matchType: RuleMatchType
  pattern: string
}

/**
 * A row of the App Usage: one exe name and App Name. The App Name, the exe path and the window title are untrusted
 * text from the PC: render them as text only.
 */
export interface AppUsage {
  userId: number
  username: string
  processName: string
  /** The App Name, or null if the row has none (then show the exe name only). */
  appName: string | null
  /** The last full exe path of the row, or null. */
  exePath: string | null
  /** The last window title on the PC; always null on the Policy Server. */
  windowTitle: string | null
  minutes: number
  percentage: number
  ruleTarget: RuleTarget
  /** The category of an existing rule with exactly the match type and pattern of `ruleTarget`, or null. */
  ruleCategory: Category | null
}

export interface Dashboard {
  sessions: Session[]
  requests: GraceRequest[]
  managedUsers: ManagedUser[]
  appUsage: AppUsage[]
  /** 24 values: the minutes of each hour. */
  hourlyTimeline: number[]
  totalMinutes: number
  availableUsers: string[]
  selectedUser: string
  selectedDate: string
  selectedRange: DateRange
}

export interface Capture {
  id: number
  userId: number
  username: string
  timestamp: string
  date?: string
  width: number
  height: number
  fileSizeBytes: number
  triggerType: string
  url: string
}

export interface ScheduleDay {
  /** 0 = Sunday … 6 = Saturday (System.DayOfWeek). */
  dayOfWeek: number
  dayName: string
  isCustom: boolean
  dailyMinutes: number
  scheduleStart: string
  scheduleEnd: string
}

export interface ScheduleException {
  id: number
  date: string
  dailyMinutes: number
  scheduleStart: string
  scheduleEnd: string
}

export interface Schedule {
  userId: number
  username: string
  baseDailyMinutes: number
  baseScheduleStart: string
  baseScheduleEnd: string
  days: ScheduleDay[]
  upcomingExceptions: ScheduleException[]
}

export interface ScheduleSave {
  userId: number
  baseDailyMinutes: number
  baseScheduleStart: string
  baseScheduleEnd: string
  days: ScheduleDay[]
}

export interface ScheduleExceptionNew {
  userId: number
  date: string
  dailyMinutes: number
  scheduleStart: string
  scheduleEnd: string
}

export interface UpdateCheck {
  currentVersion: string
  latestVersion: string | null
  hasUpdate: boolean
  releaseTitle: string | null
  releaseNotes: string | null
  downloadUrl: string | null
  error: string | null
}

export interface UpdateApply {
  success: boolean
  message: string | null
}

export interface Settings {
  telegramConfigured: boolean
  telegramNotifySignIn: boolean
  telegramNotifySignOut: boolean
  telegramNotifyAdminLogon: boolean
  promptResponsePresets: string
  msgCategoryWarn: string
  msgCategorySuspended: string
  /** Telegram notice at each Break start (usage-breaks). Default off. */
  telegramNotifyBreak: boolean
  /** Child texts of the Breaks. An empty text keeps the old one on the server. */
  msgBreakWarn: string
  msgBreakStart: string
  msgBreakRunning: string
  /** The child message for a blocked program. Placeholder: {name}. */
  msgProgramBlocked: string
  /** One Telegram notice per blocked program, child and day. */
  notifyBlockedTelegram: boolean
  /** The probe locks of the Session Probe (shadow mode while off). Default off. */
  probeLocksEnforced: boolean
  /** The number of "would lock" events of the last 7 days (read only). */
  probeWouldLockEvents: number
  /** Grace Requests per child and day: 0 (no requests) to 100 (server-settings-editor). */
  maxDailyRequests: number
  /** The warnings before the end of the time, in minutes with commas, for example "15,5,1". Empty: no warning. */
  alertIntervals: string
  /** The Language Preset of the child texts: "de" or "en". */
  languagePreset: LanguagePresetName
}

export type LanguagePresetName = 'de' | 'en'

export type SettingsSave = Omit<Settings, 'telegramConfigured' | 'probeWouldLockEvents'>

/** The ranges of a Break Rule (BreakRule in the Domain). The PUT route refuses other values with 400. */
export const BREAK_USE_MINUTES = { min: 10, max: 240 } as const
export const BREAK_BREAK_MINUTES = { min: 5, max: 120 } as const

/**
 * The Break Plan of today (even-break-pacing, design D8): `blocks` blocks for `playMinutes` minutes with `breaks` Breaks.
 * The first blocks have `blockMinutes` minutes; the others are at most 1 minute shorter. `playMinutes` includes today's
 * `bonusMinutes`, which go into a block and add no block and no Break (bonus-into-current-block, design D5). An older
 * host sends no `bonusMinutes`.
 */
export interface BreakPlan {
  blocks: number
  blockMinutes: number
  breaks: number
  playMinutes: number
  bonusMinutes?: number
}

/** One item of GET /api/admin/breaks: the Break Rule and the Break state of one Restricted User. */
export interface BreakStatus {
  userId: number
  username: string
  enabled: boolean
  /** N: the minutes of Continuous Use before a Break. */
  useMinutes: number
  /** M: the length of a Break in minutes. */
  breakMinutes: number
  continuousUseMinutes: number
  /** The end of the running Break as an ISO 8601 time in UTC, or null if no Break runs. */
  breakEndsAt: string | null
  /** The Continuous Use at which the next Break starts (the Break Point); null or missing: N. */
  breakPointMinutes?: number | null
  /** The Break Plan of today, or null without a daily allowance below 1440 minutes. Missing on an older host. */
  todayPlan?: BreakPlan | null
  /** True on a day with Breaks Off Today (bedtime-extension). Missing on an older host. */
  offToday?: boolean
}

/**
 * The answer of `POST …/breaks/{userId}/end`. The PC ends the Break at once (`ended: true`, 409 if no Break runs). The
 * Policy Server answers 202 with `queued: true`: it sent the Server Command `end_break`, and the command list shows its
 * result (central-policy-server design D18).
 */
export interface EndBreakResult {
  ended: boolean
  queued?: boolean
  commandId?: string
  state?: CommandState
}

export interface BreakRuleInput {
  enabled: boolean
  useMinutes: number
  breakMinutes: number
}

/** The ranges of a Category Break Rule (CategoryBreakRule in the Domain): the same as the Break Rule. */
export const CATEGORY_BREAK_USE_MINUTES = BREAK_USE_MINUTES
export const CATEGORY_BREAK_BREAK_MINUTES = BREAK_BREAK_MINUTES

/** The categories that can have a Category Break Rule: each App Category except System. */
export const CATEGORY_BREAK_CATEGORIES = ['Games', 'Video', 'Social', 'Study', 'Creative', 'Unknown', 'Browser'] as const satisfies readonly Category[]

/**
 * One category of `GET /api/admin/category-breaks` (category-breaks, design D11). A category without a rule has
 * `enabled: false` and the form values 45 and 10. On the Policy Server `playMinutes` is 0 and `breakEndsAt` null.
 */
export interface CategoryBreakItem {
  category: Category
  enabled: boolean
  /** N: the minutes of Category Play Time before a Category Break. */
  useMinutes: number
  /** M: the length of a Category Break in minutes. */
  breakMinutes: number
  playMinutes: number
  /** The end of the running Category Break as an ISO 8601 time in UTC, or null. */
  breakEndsAt: string | null
  /** The Category Play Time at which the next Category Break starts (the Break Point); null or missing: N. */
  breakPointMinutes?: number | null
  /** The Break Plan of today of a category with a Category Limit, or null. Missing on an older host. */
  todayPlan?: BreakPlan | null
}

/** One user of `GET /api/admin/category-breaks`. `deviceSupported` is false on the server for a PC without the feature. */
export interface CategoryBreakUser {
  userId: number
  username: string
  deviceSupported: boolean
  categories: CategoryBreakItem[]
  /** True on a day with Breaks Off Today (bedtime-extension). Missing on an older host. */
  offToday?: boolean
}

/** The state of today of one Restricted User (bedtime-extension, design D6): `GET /today` and each today command. */
export interface TodayItem {
  userId: number
  username: string
  /** Today in the Control Time Zone, yyyy-MM-dd. */
  date: string
  /** Today's start and end ("HH:mm"), or null without a schedule. */
  scheduleStart: string | null
  scheduleEnd: string | null
  /** The end of the day schedule or the base limit, without the exception of today. */
  normalEnd: string | null
  /** True if today's end is later than `normalEnd`. */
  extended: boolean
  breaksOff: boolean
  /** False on the server for a PC without the Policy Feature breaks_off_today. Always true on the PC. */
  breaksFeature: boolean
}

/** The body of a Bedtime Extension: +30 or +60 minutes, or no end today (23:59). */
export type BedtimeCommand = { addMinutes: 30 | 60 } | { noEnd: true }

export interface CategoryLimitRow {
  category: Category
  weekdayMinutes: number | null
  weekendMinutes: number | null
  editable: boolean
  mode: CategoryMode
  /** False for System and Unknown: they are always allowed. */
  modeEditable: boolean
}

export interface CategoryUsage {
  username: string
  category: Category
  minutes: number
}

export interface Categories {
  categories: CategoryLimitRow[]
  usageToday: CategoryUsage[]
  maxMinutes: number
}

/** `package`: a Package Rule for a Store app; its pattern is a package family name. */
export type RuleMatchType = 'file' | 'folder' | 'package'

export interface AppRule {
  id: number
  matchType: RuleMatchType
  pattern: string
  category: Category
  weekdayMinutes: number | null
  weekendMinutes: number | null
  isDefault: boolean
  /** The Effective Block (read only): a matching program is closed at its start. */
  blocked: boolean
  exception: RuleException
  /** A file rule for one of the 15 default blocked browsers. */
  defaultBrowser: boolean
  /** Policy Server only (design D10): the Device ID of a rule for one PC, or null for a rule for all PCs. */
  deviceScope?: string | null
}

export interface AppRuleInput {
  matchType: RuleMatchType
  pattern: string
  category: Category
  weekdayMinutes?: number | null
  weekendMinutes?: number | null
  /** Missing on a change: the server keeps the stored exception. Missing on a new rule: `inherit`. */
  exception?: RuleException
  /** Policy Server only, for a new rule: true limits the rule to the selected PC. */
  deviceScope?: boolean
}

/**
 * The blocked starts of one program, Restricted User and day. `fileName` and `exePath` come from the child's PC:
 * render them as text only.
 */
export interface BlockedStart {
  username: string
  fileName: string
  exePath: string
  closedCount: number
  suspendedCount: number
  /** UTC, ISO 8601. */
  firstAt: string
  /** UTC, ISO 8601. */
  lastAt: string
}

export interface BlockedStarts {
  /** The local date of the service, yyyy-MM-dd. */
  date: string
  starts: BlockedStart[]
}

export type PromptUrgency = 'NORMAL' | 'URGENT'

export interface PromptSend {
  username: string
  message: string
  urgency: PromptUrgency
  targetDisplay: number
  customOptions: string | null
}

/** The outcome of a login attempt, from the status code of the answer. */
export type LoginOutcome = 'ok' | 'invalid' | 'refused' | 'blocked'

/**
 * The result of a login attempt. For a refused code, the service sends the German text of AdminAccessTexts
 * (`message`); for a block, the text names the time when the block ends.
 */
export interface LoginResult {
  outcome: LoginOutcome
  message?: string
}

// ── Policy Server (central-policy-server): devices, Pairing, Server Commands, usage summaries ──
// The names come from the PCs: render them as text only.

/** A user of a device (`policy_users` of the server). */
export interface DeviceUser {
  userId: number
  sid: string
  username: string
  isRestricted: boolean
  removed: boolean
}

/** One item of `GET /api/admin/devices`. The times are ISO 8601. */
export interface Device {
  deviceId: string
  name: string
  pairedAt: string
  /** False until the PC sent its first signed request after the fingerprint confirmation. */
  confirmed: boolean
  lastContact: string | null
  appliedRevision: number | null
  newestRevision: number | null
  /** True if a newer revision exists for more than 2 minutes and the PC did not take it. */
  revisionBehind: boolean
  removed: boolean
  removedAt: string | null
  controlTimeZone: string | null
  /** The German warning of the server if the PC sent no known Control Time Zone, else null. */
  timeZoneWarning: string | null
  /** The policy features that the PC named in its last poll (ADR 0017), for example `category_breaks`. */
  policyFeatures: string[]
  /** The German warning for a PC without `category_breaks` that has a Category Break Rule that is on, else null. */
  categoryBreaksWarning: string | null
  /** The German warning for a PC without `category_modes` that refuses the newest revision, else null. */
  categoryModesWarning: string | null
  users: DeviceUser[]
}

/** The answer of `POST /api/admin/pairing-codes` ("PC hinzufügen"). The fingerprints have 4 groups of 8 characters. */
export interface PairingCodeInfo {
  code: string
  expiresAt: string
  serverUrl: string
  signingKeyFingerprint: string
  tlsFingerprint: string
}

export type CommandKind = 'lock' | 'sign_out' | 'end_break'
export type CommandState = 'waiting' | 'delivered' | 'done' | 'failed' | 'expired'

/** One Server Command of a device. `result` is done, not_signed_in, no_break or failed; `resultDetail` comes from the PC. */
export interface ServerCommand {
  commandId: string
  kind: CommandKind | string
  userId: number | null
  username: string
  parameters: unknown
  createdAt: string
  notAfter: string
  state: CommandState | string
  deliveredAt: string | null
  result: string | null
  resultDetail: string | null
  resultAt: string | null
}

export type CommandSend =
  | { kind: 'lock'; userId: number; seconds: number; message?: string }
  | { kind: 'sign_out' | 'end_break'; userId: number }

export interface UsageAppHour {
  processName: string
  hour: number
  minutes: number
  /** The App Name; null or missing for a row without one or from an older PC. */
  appName?: string | null
  /** The last exe path; null or missing for an older PC. Never a window title. */
  exePath?: string | null
}

export interface UsageBlockedStart {
  fileName: string
  exePath: string
  closedCount: number
  suspendedCount: number
  firstAt: string
  lastAt: string
}

export interface UsageGraceRequest {
  id: number
  kind: string
  status: string
  requestedMinutes: number
  targetDate: string | null
  requestedStart: string | null
  requestedEnd: string | null
  createdAt: string
  resolvedAt: string | null
}

/** The day summary that the PC sent (design D14). */
export interface UsageSummary {
  categoryUsage: Record<string, number>
  appActivity: UsageAppHour[]
  blockedStarts: UsageBlockedStart[]
  graceRequests: UsageGraceRequest[]
}

export interface UsageDayItem {
  sid: string
  userId: number | null
  username: string
  date: string
  minutesUsed: number
  bonusMinutes: number
  receivedAt: string
  summary: UsageSummary
}

/** The answer of `GET /api/admin/devices/{deviceId}/usage?from=&to=`. */
export interface UsageRange {
  deviceId: string
  from: string
  to: string
  timeZoneWarning: string | null
  days: UsageDayItem[]
}

/** The Telegram bot of the Policy Server (server-telegram design D2). The token is write-only: no answer contains it. */
export interface TelegramState {
  configured: boolean
  botUsername: string | null
  chatBound: boolean
  /** The first name of the sender who bound the chat: from Telegram, shown as text only. */
  chatTitle: string | null
  chatBoundAt: string | null
  lastErrorCode: string | null
  lastError: string | null
  lastErrorAt: string | null
  lastOkAt: string | null
  pendingOffer: TelegramOffer | null
}

/** The bot token that a paired PC offered (design D11). */
export interface TelegramOffer {
  deviceId: string
  deviceName: string
  botUsername: string
  offeredAt: string
  expiresAt: string
}

/** A Chat Binding Code (design D3): one use, 10 minutes. */
export interface TelegramBindingCode {
  code: string
  command: string
  deepLink: string | null
  expiresAt: string
}
