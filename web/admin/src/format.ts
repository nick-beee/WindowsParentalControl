import type { BreakPlan } from './api/types'
import { t } from './i18n'

/** "1h 5m" style, in German: "1 Std. 5 Min.", "45 Min.", "0 Min.". */
export function formatMinutes(minutes: number): string {
  if (!Number.isFinite(minutes) || minutes <= 0) return '0 Min.'
  const h = Math.floor(minutes / 60)
  const m = minutes % 60
  return h > 0 ? `${h} Std. ${m} Min.` : `${m} Min.`
}

/** The local date as yyyy-MM-dd. */
export function isoDate(date: Date): string {
  const y = date.getFullYear()
  const m = String(date.getMonth() + 1).padStart(2, '0')
  const d = String(date.getDate()).padStart(2, '0')
  return `${y}-${m}-${d}`
}

export function addDays(date: Date, days: number): Date {
  const copy = new Date(date)
  copy.setDate(copy.getDate() + days)
  return copy
}

/** The value of a minute field: empty = null (no limit), else a number. */
export function minutesOrNull(text: string): number | null {
  const trimmed = text.trim()
  return trimmed === '' ? null : Number(trimmed)
}

export function minutesText(value: number | null | undefined): string {
  return value === null || value === undefined ? '' : String(value)
}

/** The file name of a file-name rule for a process name of the App Usage table. */
export function exeFileName(processName: string): string {
  return /\.exe$/i.test(processName) ? processName : `${processName}.exe`
}

/**
 * The local time of an ISO 8601 time as HH:mm (the time of the PC that shows the page). The service sends 7 digits
 * after the seconds (.NET "O"); some browsers do not parse more than 3, so the function cuts the rest.
 */
export function clockTime(iso: string): string {
  const date = new Date(iso.replace(/(\.\d{3})\d+/, '$1'))
  if (Number.isNaN(date.getTime())) return iso
  return `${String(date.getHours()).padStart(2, '0')}:${String(date.getMinutes()).padStart(2, '0')}`
}

/** The local clock time (HH:mm:ss) of an ISO 8601 time. An invalid text stays as it is. */
export function formatClock(iso: string): string {
  const date = new Date(iso)
  if (Number.isNaN(date.getTime())) return iso
  return date.toLocaleTimeString('de-DE', { hour: '2-digit', minute: '2-digit', second: '2-digit' })
}

/** The local date and time of an ISO 8601 time, for example "01.12.2026, 10:05". An invalid text stays as it is. */
export function formatDateTime(iso: string): string {
  const date = new Date(iso.replace(/(\.\d{3})\d+/, '$1'))
  if (Number.isNaN(date.getTime())) return iso
  return date.toLocaleString('de-DE', { day: '2-digit', month: '2-digit', year: 'numeric', hour: '2-digit', minute: '2-digit' })
}

/** A date yyyy-MM-dd as dd.MM.yyyy. Another text stays as it is. */
export function formatDay(day: string): string {
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(day)
  return match ? `${match[3]}.${match[2]}.${match[1]}` : day
}

/** The rest of a time span as m:ss, for example "9:05". A negative span gives "0:00". */
export function formatCountdown(milliseconds: number): string {
  const seconds = Math.max(0, Math.ceil(milliseconds / 1000))
  return `${Math.floor(seconds / 60)}:${String(seconds % 60).padStart(2, '0')}`
}

/**
 * The line of the Break Plan of today (even-break-pacing, design D8), for example "Heute: 3 × 40 Min., 2 Pausen",
 * "Heute: 3 × 43–44 Min., 2 Pausen" or "Heute: 2 × 60 Min. + 15 Min. Bonus, 1 Pause" (bonus-into-current-block, design
 * D5). Null without a plan (or from an older host without the field).
 */
export function breakPlanText(plan: BreakPlan | null | undefined): string | null {
  if (!plan || plan.blocks < 1) return null
  const bonus = Math.max(0, plan.bonusMinutes ?? 0)
  const shortest = Math.floor((plan.playMinutes - bonus) / plan.blocks)
  return t.breakPlan(plan.blocks, shortest, plan.blockMinutes, plan.breaks, bonus)
}
