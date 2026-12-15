// The typed client for the admin routes (/api/admin/*). The API does not change with the SPA.
import type {
  AppRule,
  AppRuleInput,
  BlockedStarts,
  BedtimeCommand,
  BreakRuleInput,
  BreakStatus,
  CategoryBreakItem,
  CategoryBreakUser,
  Capture,
  Categories,
  Category,
  CategoryMode,
  Dashboard,
  DashboardQuery,
  EndBreakResult,
  LoginResult,
  PromptSend,
  Schedule,
  ScheduleExceptionNew,
  ScheduleSave,
  Settings,
  SettingsSave,
  TodayItem,
  UpdateApply,
  UpdateCheck,
} from './types'

/** An admin route refused the request or failed. `message` is the `error` text of the server, if any. */
export class ApiError extends Error {
  readonly status: number

  constructor(status: number, message: string) {
    super(message)
    this.name = 'ApiError'
    this.status = status
  }
}

/** The page path. A reload of it lets the service select the view (login or app) again. */
export const ADMIN_PAGE = '/admin'

/**
 * Loads /admin again, so the service selects the view. With the hash of a page (ADR 0018, `/admin#/zeiten`) a reload
 * keeps the page for after the login; `assign('/admin')` would drop the hash.
 */
export function reloadAdminPage(): void {
  if (window.location.pathname === ADMIN_PAGE && window.location.hash) window.location.reload()
  else window.location.assign(ADMIN_PAGE)
}

let onUnauthorized: () => void = reloadAdminPage

/** Sets what happens when an admin route answers 401 (default: reload /admin). Tests replace it. */
export function setUnauthorizedHandler(handler: () => void): void {
  onUnauthorized = handler
}

export type Method = 'GET' | 'POST' | 'PUT' | 'DELETE'

async function readJson(res: Response): Promise<unknown> {
  const text = await res.text()
  if (!text) return null
  try {
    return JSON.parse(text) as unknown
  } catch {
    return null
  }
}

function errorText(body: unknown): string | null {
  if (body && typeof body === 'object' && 'error' in body) {
    const error = (body as { error: unknown }).error
    if (typeof error === 'string' && error.trim() !== '') return error
  }
  return null
}

function messageText(body: unknown): string | null {
  if (body && typeof body === 'object' && 'message' in body) {
    const message = (body as { message: unknown }).message
    if (typeof message === 'string' && message.trim() !== '') return message
  }
  return null
}

/** Sends one admin request and reads the JSON answer. A 401 calls the unauthorized handler. */
export async function request<T>(method: Method, path: string, body?: unknown): Promise<T> {
  const init: RequestInit = { method, credentials: 'same-origin', headers: { Accept: 'application/json' } }
  if (body !== undefined) {
    init.headers = { ...init.headers, 'Content-Type': 'application/json' }
    init.body = JSON.stringify(body)
  }
  const res = await fetch(path, init)
  if (res.status === 401) {
    onUnauthorized()
    throw new ApiError(401, 'HTTP 401')
  }
  const data = await readJson(res)
  if (!res.ok) throw new ApiError(res.status, errorText(data) ?? `HTTP ${res.status}`)
  return data as T
}

export function query(params: Record<string, string | number>): string {
  const search = new URLSearchParams()
  for (const [key, value] of Object.entries(params)) search.set(key, String(value))
  return search.toString()
}

/** The URL of a capture image. The client builds it from the numeric id, not from a server string. */
export function captureImageUrl(id: number): string {
  return `/api/admin/captures/${encodeURIComponent(String(id))}`
}

interface Success {
  success: boolean
}

/** The answer of a grant: `todayEnd` ("HH:mm") if the grant moved today's end (bonus-moves-today-end, design D6). */
export interface GrantResult extends Success {
  todayEnd?: string
}

/** The base of the admin routes of the PC (Local Mode). The login and the logout are below it on both hosts. */
export const PC_ADMIN_BASE = '/api/admin'

/** The base of the policy routes of one device on the Policy Server (central-policy-server design D16). */
export function deviceBase(deviceId: string): string {
  return `${PC_ADMIN_BASE}/devices/${encodeURIComponent(deviceId)}`
}

/**
 * The admin client for one base path: `/api/admin` on the PC, `/api/admin/devices/{deviceId}` on the Policy Server.
 * The server keeps the request and response shapes of the PC routes, so the cards use one client type on both hosts.
 * The login and the logout always use `/api/admin`.
 */
export function createApi(base: string = PC_ADMIN_BASE) {
  return {
    // ── Sign-in ──

    /**
     * Sends a TOTP code. A redirect means success. A refused code gives 401 (wrong code or not set up), 403 (a login
     * from the session of a Restricted User) or 429 (too many failed logins), each with a JSON body
     * `{ error, message, blockedUntil }`.
     */
    async login(code: string): Promise<LoginResult> {
      const res = await fetch('/api/admin/login', {
        method: 'POST',
        credentials: 'same-origin',
        redirect: 'manual',
        headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
        body: JSON.stringify({ code }),
      })
      if (res.type === 'opaqueredirect' || res.redirected || (res.status >= 300 && res.status < 400)) return { outcome: 'ok' }
      const outcome = res.status === 403 ? 'refused' : res.status === 429 ? 'blocked' : 'invalid'
      const message = messageText(await readJson(res))
      return message ? { outcome, message } : { outcome }
    },

    /** Ends the Admin Session. The logout is a POST (require-admin-sign-in). */
    async logout(): Promise<void> {
      await fetch('/api/admin/logout', { method: 'POST', credentials: 'same-origin', redirect: 'manual' })
    },

    // ── Dashboard and sessions ──

    getDashboard: (q: DashboardQuery) => request<Dashboard>('GET', `${base}/dashboard?${query({ ...q })}`),
    grantMinutes: (userId: number, minutes: number) => request<GrantResult>('POST', `${base}/grant`, { userId, minutes }),
    forceLogoff: (sessionId: number) => request<Success>('POST', `${base}/force-logoff`, { sessionId }),
    /** The server waits `seconds` (5 to 60) with a warning before it locks the session. */
    lockSession: (sessionId: number, seconds: number) =>
      request<Success & { message?: string }>('POST', `${base}/lock-session`, { sessionId, seconds }),
    sendPrompt: (prompt: PromptSend) => request<Success & { promptId?: number }>('POST', `${base}/prompt/send`, prompt),
    /** An approval moves today's end when its time does not fit; the answer names it (bonus-moves-today-end, design D3). */
    resolveRequest: (requestId: number, action: 'approve' | 'decline', minutes: number) =>
      request<GrantResult>('POST', `${base}/resolve-request`, { requestId, action, minutes }),

    // ── Screen captures ──

    requestCapture: (username: string) =>
      request<Success>('POST', `${base}/capture/request`, { username, mode: 'single' }),
    setWatchMode: (username: string, enableWatch: boolean) =>
      request<Success>('POST', `${base}/capture/request`, { username, mode: 'watch', enableWatch }),
    watchHeartbeat: (username: string) => request<Success>('POST', `${base}/capture/heartbeat?${query({ user: username })}`),
    getLatestCapture: (user: string) =>
      request<{ capture: Capture | null }>('GET', `${base}/captures/latest?${query({ user })}`),
    getRecentCaptures: (user: string, limit = 10) =>
      request<{ captures: Capture[] }>('GET', `${base}/captures/recent?${query({ user, limit })}`),
    sendCaptureToTelegram: (id: number) => request<Success>('POST', `${base}/capture/telegram?${query({ id })}`),

    // ── Schedules ──

    getSchedule: (userId: number) => request<Schedule>('GET', `${base}/schedule?${query({ userId })}`),
    saveSchedule: (schedule: ScheduleSave) => request<Success & { message?: string }>('POST', `${base}/schedule`, schedule),
    addScheduleException: (exception: ScheduleExceptionNew) =>
      request<Success>('POST', `${base}/schedule-exception`, exception),
    deleteScheduleException: (id: number) => request<Success>('DELETE', `${base}/schedule-exception?${query({ id })}`),

    // ── Update ──

    checkUpdate: () => request<UpdateCheck>('GET', `${base}/update/check`),
    /** The service ignores the body: it reads the latest release itself and runs only a checked installer. */
    applyUpdate: () => request<UpdateApply>('POST', `${base}/update/apply`),

    // ── Settings ──

    getSettings: () => request<Settings>('GET', `${base}/settings`),
    saveSettings: (settings: SettingsSave) => request<Success>('POST', `${base}/settings`, settings),

    // ── Breaks (usage-breaks) ──

    getBreaks: () => request<BreakStatus[]>('GET', `${base}/breaks`),
    /** All three fields are required. A value out of range gives 400 and no change. */
    setBreakRule: (userId: number, rule: BreakRuleInput) =>
      request<BreakStatus>('PUT', `${base}/breaks/${encodeURIComponent(String(userId))}`, rule),
    /** Ends the running Break. 409 if no Break runs. The session stays locked; the child unlocks it. */
    endBreak: (userId: number) =>
      request<EndBreakResult>('POST', `${base}/breaks/${encodeURIComponent(String(userId))}/end`),

    // ── Category Breaks (category-breaks, design D11) ──

    getCategoryBreaks: () => request<CategoryBreakUser[]>('GET', `${base}/category-breaks`),
    /** All three fields are required. 400 for a range or System, 409 on the server for a PC without the feature. */
    setCategoryBreakRule: (userId: number, category: Category, rule: BreakRuleInput) =>
      request<CategoryBreakItem>(
        'PUT',
        `${base}/category-breaks/${encodeURIComponent(String(userId))}/${encodeURIComponent(category)}`,
        rule,
      ),
    /** Ends the running Category Break. 409 on the PC if none runs; the server answers 202 with the queued command. */
    endCategoryBreak: (userId: number, category: Category) =>
      request<EndBreakResult>(
        'POST',
        `${base}/category-breaks/${encodeURIComponent(String(userId))}/${encodeURIComponent(category)}/end`,
      ),

    // ── Today (bedtime-extension, design D6): commands that act at once, not fields of the save bar ──

    getToday: () => request<TodayItem[]>('GET', `${base}/today`),
    /** Moves today's end. 409 without a schedule or at 23:59, with a German `error`. */
    bedtime: (userId: number, command: BedtimeCommand) =>
      request<TodayItem>('POST', `${base}/today/${encodeURIComponent(String(userId))}/bedtime`, command),
    /** Breaks Off Today on or off. 409 on the server for a PC without the feature. */
    setBreaksOff: (userId: number, off: boolean) =>
      request<TodayItem>('POST', `${base}/today/${encodeURIComponent(String(userId))}/breaks`, { off }),

    // ── App Categories and App Rules ──

    getCategories: () => request<Categories>('GET', `${base}/categories`),
    setCategoryLimit: (category: Category, weekdayMinutes: number | null, weekendMinutes: number | null) =>
      request<Success>('PUT', `${base}/categories`, { category, weekdayMinutes, weekendMinutes }),
    /** Sets the Category Mode. 409 on the server if an older PC cannot enforce the result, with a German `error`. */
    setCategoryMode: (category: Category, mode: CategoryMode) =>
      request<Success>('PUT', `${base}/categories/${encodeURIComponent(category)}/mode`, { mode }),
    getAppRules: () => request<{ rules: AppRule[] }>('GET', `${base}/app-rules`),
    addAppRule: (rule: AppRuleInput) => request<Success & { id: number }>('POST', `${base}/app-rules`, rule),
    updateAppRule: (id: number, rule: AppRuleInput) => request<Success>('PUT', `${base}/app-rules/${id}`, rule),
    deleteAppRule: (id: number) => request<Success>('DELETE', `${base}/app-rules/${id}`),

    // ── Blocked programs ──

    /** Without a date, the server gives the blocked starts of its own today. */
    getBlockedStarts: (date?: string) =>
      request<BlockedStarts>('GET', date ? `${base}/blocked-starts?${query({ date })}` : `${base}/blocked-starts`),
  }
}

export type Api = ReturnType<typeof createApi>

/** The client of the PC host. */
export const api: Api = createApi(PC_ADMIN_BASE)
