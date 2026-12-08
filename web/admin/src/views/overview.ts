import type { BreakStatus, ManagedUser, Schedule, Session, UsageDayItem } from '../api/types'
import { breakPlanText, clockTime } from '../format'
import { t } from '../i18n'

// The tiles of the page "Übersicht" (ADR 0018): one tile for each child, from the routes that exist. Pure functions, so
// a test needs no page.

/** A daily time of 1440 minutes or more has no limit (the rule of the service). */
export const NO_LIMIT_MINUTES = 1440

export type ChildStateKind = 'active' | 'locked' | 'break' | 'signedOut' | 'timeUp'

export interface ChildState {
  kind: ChildStateKind
  label: string
}

export interface ChildTileModel {
  userId: number
  username: string
  /** The minutes that the child used today, or null if the host does not know them. */
  used: number | null
  /** The minutes of today with the Bonus Minutes, or null if unknown. NO_LIMIT_MINUTES or more: no limit. */
  allowed: number | null
  /** The minutes left today, or null if unknown or without a limit. */
  left: number | null
  /** The live state, or null if the host has none (the Policy Server). */
  state: ChildState | null
  /** The text of the next Break, or null. */
  nextBreak: string | null
  /** A line below the tile, for example the time of the last usage of the PC. */
  note: string | null
  /** The session of the child on the PC, for the lock. */
  sessionId: number | null
  /** True if the tile offers "Sperren": a session that is not locked (PC), or each child (server: a Server Command). */
  canLock: boolean
  /** True while a Break runs (PC) or while a Break Rule is on (server): the tile offers "Pause beenden". */
  canEndBreak: boolean
}

function breakText(item: BreakStatus | undefined, live: boolean): string {
  if (!item || !item.enabled) return t.nextBreakNone
  if (live) {
    const point = item.breakPointMinutes ?? item.useMinutes
    return t.nextBreakIn(Math.max(0, point - item.continuousUseMinutes))
  }
  return breakPlanText(item.todayPlan) ?? t.nextBreakRule(item.useMinutes, item.breakMinutes)
}

/**
 * The tiles of the PC: the live sessions of the dashboard, the Break state, and the children without a session. A
 * child with a session shows its minutes (the allowance with the Bonus Minutes minus the time left).
 */
export function pcChildTiles(sessions: Session[], users: ManagedUser[], breaks: BreakStatus[]): ChildTileModel[] {
  const breakOf = (userId: number) => breaks.find((b) => b.userId === userId)
  const tiles: ChildTileModel[] = []
  const seen = new Set<number>()
  for (const s of sessions) {
    if (!s.isRestricted || seen.has(s.userId)) continue
    seen.add(s.userId)
    const item = breakOf(s.userId)
    const unlimited = s.totalAllowed >= NO_LIMIT_MINUTES
    const state: ChildState =
      item?.breakEndsAt != null
        ? { kind: 'break', label: t.stateBreak(clockTime(item.breakEndsAt)) }
        : s.isLocked
          ? { kind: 'locked', label: t.stateLocked }
          : !unlimited && s.remainingMinutes <= 0
            ? { kind: 'timeUp', label: t.stateTimeUp }
            : { kind: 'active', label: t.stateActive }
    tiles.push({
      userId: s.userId,
      username: s.username,
      used: unlimited ? null : Math.max(0, s.totalAllowed - s.remainingMinutes),
      allowed: s.totalAllowed,
      left: unlimited ? null : Math.max(0, s.remainingMinutes),
      state,
      nextBreak: state.kind === 'break' ? null : breakText(item, true),
      note: null,
      sessionId: s.sessionId,
      canLock: !s.isLocked,
      canEndBreak: state.kind === 'break',
    })
  }
  for (const u of users) {
    if (seen.has(u.id)) continue
    const item = breakOf(u.id)
    tiles.push({
      userId: u.id,
      username: u.username,
      used: null,
      allowed: null,
      left: null,
      state: { kind: 'signedOut', label: t.stateSignedOut },
      nextBreak: breakText(item, false),
      note: null,
      sessionId: null,
      canLock: false,
      canEndBreak: item?.breakEndsAt != null,
    })
  }
  return tiles
}

/** The daily time of `date` (YYYY-MM-DD): an exception of the day, else the day of the week (with the base time). */
export function allowanceOn(schedule: Schedule, date: string): number {
  const exception = schedule.upcomingExceptions.find((e) => e.date === date)
  if (exception) return exception.dailyMinutes
  const dayOfWeek = new Date(`${date}T12:00:00`).getDay()
  return schedule.days.find((d) => d.dayOfWeek === dayOfWeek)?.dailyMinutes ?? schedule.baseDailyMinutes
}

export interface ServerChildInput {
  userId: number
  username: string
  /** The usage day of today that the PC sent, or undefined. */
  usage: UsageDayItem | undefined
  /** The schedule of the child, or null until it loads. */
  schedule: Schedule | null
  breaks: BreakStatus | undefined
  /** Today in the browser (YYYY-MM-DD). */
  today: string
}

/**
 * The tile of a child on the Policy Server. The server has no live session: the minutes come from the usage day that the
 * PC sends every 5 minutes, and the allowance from the schedule of today. The tile shows no live state, only a time up.
 */
export function serverChildTile({ userId, username, usage, schedule, breaks, today }: ServerChildInput): ChildTileModel {
  const base = schedule ? allowanceOn(schedule, today) : null
  const unlimited = base !== null && base >= NO_LIMIT_MINUTES
  const allowed = base === null ? null : unlimited ? base : base + (usage?.bonusMinutes ?? 0)
  // Without a usage day of today the PC sent no minutes yet: 0 minutes (the note says so).
  const used = usage?.minutesUsed ?? 0
  const left = allowed === null || unlimited ? null : Math.max(0, allowed - used)
  return {
    userId,
    username,
    used,
    allowed,
    left,
    state: left === 0 && allowed !== null ? { kind: 'timeUp', label: t.stateTimeUp } : null,
    nextBreak: breakText(breaks, false),
    note: usage ? t.overviewReported(clockTime(usage.receivedAt)) : t.overviewNotReported,
    sessionId: null,
    canLock: true,
    canEndBreak: breaks?.enabled ?? false,
  }
}
