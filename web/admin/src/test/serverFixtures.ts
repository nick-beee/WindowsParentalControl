import type { Device, ServerCommand, UsageRange } from '../api/types'
import { categories, dashboard, rules, schedule } from './fixtures'

export function device(overrides: Partial<Device> = {}): Device {
  return {
    deviceId: 'dev-1',
    name: 'Kinder-PC',
    pairedAt: '2026-11-30T09:00:00+00:00',
    confirmed: true,
    lastContact: '2026-12-01T10:00:00+00:00',
    appliedRevision: 4,
    newestRevision: 4,
    revisionBehind: false,
    removed: false,
    removedAt: null,
    controlTimeZone: 'W. Europe Standard Time',
    timeZoneWarning: null,
    policyFeatures: ['category_breaks'],
    categoryBreaksWarning: null,
    categoryModesWarning: null,
    users: [
      { userId: 7, sid: 'S-1-5-21-1-1001', username: 'Kid', isRestricted: true, removed: false },
      { userId: 8, sid: 'S-1-5-21-1-1002', username: 'Parent', isRestricted: false, removed: false },
    ],
    ...overrides,
  }
}

export function command(overrides: Partial<ServerCommand> = {}): ServerCommand {
  return {
    commandId: 'c1',
    kind: 'lock',
    userId: 7,
    username: 'Kid',
    parameters: { lockSeconds: 15, message: null },
    // Relative to the clock of the test: the list reloads only before the expiry.
    createdAt: new Date(Date.now()).toISOString(),
    notAfter: new Date(Date.now() + 120_000).toISOString(),
    state: 'waiting',
    deliveredAt: null,
    result: null,
    resultDetail: null,
    resultAt: null,
    ...overrides,
  }
}

export function usage(overrides: Partial<UsageRange> = {}): UsageRange {
  return { deviceId: 'dev-1', from: '2026-11-25', to: '2026-12-01', timeZoneWarning: null, days: [], ...overrides }
}

/** The routes of one device on the server, with the PC shapes (the server sends no live sessions). */
export function deviceRoutes(deviceId: string, overrides: Record<string, unknown> = {}): Record<string, unknown> {
  const base = `/api/admin/devices/${deviceId}`
  return {
    [`GET ${base}/dashboard`]: dashboard({ sessions: [], requests: [] }),
    [`GET ${base}/categories`]: categories,
    [`GET ${base}/app-rules`]: { rules },
    [`GET ${base}/breaks`]: [
      { userId: 7, username: 'Kid', enabled: true, useMinutes: 45, breakMinutes: 10, continuousUseMinutes: 0, breakEndsAt: null },
    ],
    [`GET ${base}/blocked-starts`]: { date: '2026-12-01', starts: [] },
    [`GET ${base}/commands`]: { commands: [] },
    [`GET ${base}/usage`]: usage({ deviceId }),
    [`GET ${base}/schedule`]: schedule,
    ...overrides,
  }
}
