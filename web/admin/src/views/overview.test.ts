import { describe, expect, it } from 'vitest'
import type { BreakStatus, UsageDayItem } from '../api/types'
import { t } from '../i18n'
import { dashboard, schedule } from '../test/fixtures'
import { allowanceOn, pcChildTiles, serverChildTile } from './overview'

const rule: BreakStatus = { userId: 7, username: 'Kid', enabled: true, useMinutes: 45, breakMinutes: 10, continuousUseMinutes: 30, breakEndsAt: null }

function day(overrides: Partial<UsageDayItem> = {}): UsageDayItem {
  return {
    sid: 'S-1',
    userId: 7,
    username: 'Kid',
    date: '2026-12-08',
    minutesUsed: 40,
    bonusMinutes: 0,
    receivedAt: '2026-12-08T10:00:00Z',
    summary: { categoryUsage: {}, appActivity: [], blockedStarts: [], graceRequests: [] },
    ...overrides,
  }
}

describe('the tiles of the overview (ADR 0018)', () => {
  it('builds one tile for each child of the PC from the live sessions', () => {
    const data = dashboard()
    const [kid, ...rest] = pcChildTiles(data.sessions, data.managedUsers, [rule])
    expect(rest).toHaveLength(0)
    expect(kid).toMatchObject({ username: 'Kid', used: 75, allowed: 120, left: 45, sessionId: 2, canLock: true, canEndBreak: false })
    expect(kid!.state).toEqual({ kind: 'active', label: t.stateActive })
    expect(kid!.nextBreak).toBe(t.nextBreakIn(15))
  })

  it('shows a locked session, a running Break, a time up and a child without a session', () => {
    const data = dashboard()
    const locked = { ...data.sessions[0]!, isLocked: true }
    expect(pcChildTiles([locked], [], [])[0]).toMatchObject({ state: { kind: 'locked' }, canLock: false })
    const pause = pcChildTiles([locked], [], [{ ...rule, breakEndsAt: '2026-12-08T10:00:00Z' }])[0]!
    expect(pause.state?.kind).toBe('break')
    expect(pause.canEndBreak).toBe(true)
    expect(pause.nextBreak).toBeNull()
    const up = pcChildTiles([{ ...data.sessions[0]!, remainingMinutes: 0 }], [], [])[0]!
    expect(up.state?.kind).toBe('timeUp')
    expect(up.nextBreak).toBe(t.nextBreakNone)
    const away = pcChildTiles([], data.managedUsers, [rule])[0]!
    expect(away).toMatchObject({ used: null, left: null, sessionId: null, canLock: false })
    expect(away.state?.kind).toBe('signedOut')
    expect(away.nextBreak).toBe(t.nextBreakRule(45, 10))
  })

  it('takes the daily time of an exception, else of the day of the week', () => {
    expect(allowanceOn(schedule, '2026-12-24')).toBe(240)
    const custom = { ...schedule, days: schedule.days.map((d) => (d.dayOfWeek === 2 ? { ...d, dailyMinutes: 60 } : d)) }
    // 2026-12-08 is a Tuesday.
    expect(allowanceOn(custom, '2026-12-08')).toBe(60)
    expect(allowanceOn(custom, '2026-12-09')).toBe(120)
  })

  it('builds the tile of the server from the usage day of today and the schedule', () => {
    const tile = serverChildTile({ userId: 7, username: 'Kid', usage: day({ bonusMinutes: 30 }), schedule, breaks: rule, today: '2026-12-08' })
    expect(tile).toMatchObject({ used: 40, allowed: 150, left: 110, state: null, canEndBreak: true })
    expect(tile.note).toMatch(/^Stand vom PC: \d\d:\d\d Uhr$/)
    const none = serverChildTile({ userId: 7, username: 'Kid', usage: undefined, schedule, breaks: undefined, today: '2026-12-08' })
    expect(none).toMatchObject({ used: 0, left: 120, note: t.overviewNotReported, nextBreak: t.nextBreakNone, canEndBreak: false })
    const up = serverChildTile({ userId: 7, username: 'Kid', usage: day({ minutesUsed: 130 }), schedule, breaks: rule, today: '2026-12-08' })
    expect(up.left).toBe(0)
    expect(up.state?.kind).toBe('timeUp')
    const loading = serverChildTile({ userId: 7, username: 'Kid', usage: day(), schedule: null, breaks: rule, today: '2026-12-08' })
    expect(loading).toMatchObject({ allowed: null, left: null, used: 40 })
    const unlimited = { ...schedule, days: schedule.days.map((d) => ({ ...d, dailyMinutes: 1440 })) }
    expect(serverChildTile({ userId: 7, username: 'Kid', usage: day(), schedule: unlimited, breaks: rule, today: '2026-12-08' })).toMatchObject({
      allowed: 1440,
      left: null,
      state: null,
    })
  })
})
