import { ChartLine } from 'lucide-react'
import { useEffect, useState } from 'react'
import { USAGE_MAX_DAYS, serverApi } from '../api/server'
import { CATEGORIES, type Category, type UsageDayItem, type UsageRange } from '../api/types'
import { errorMessage } from '../components/notices'
import { addDays, formatDateTime, formatDay, formatMinutes, isoDate } from '../format'
import { t } from '../i18n'

/** The default range: the last 7 days up to today. */
export function defaultUsageRange(now = new Date()): { from: string; to: string } {
  return { from: isoDate(addDays(now, -6)), to: isoDate(now) }
}

function dayCount(from: string, to: string): number {
  return Math.round((Date.parse(`${to}T00:00:00Z`) - Date.parse(`${from}T00:00:00Z`)) / 86_400_000) + 1
}

export interface AppTotal {
  processName: string
  appName: string | null
  /** The last exe path of the day, or null (an older PC sends none). */
  exePath: string | null
  minutes: number
}

/**
 * The minutes of each exe name and App Name of the day (the sum of its hours), the largest first (app-identity,
 * design D6). The exe name ignores case; a row without an App Name is its own row.
 */
export function appTotals(day: UsageDayItem): AppTotal[] {
  const totals = new Map<string, AppTotal>()
  for (const row of day.summary.appActivity ?? []) {
    const appName = row.appName || null
    const key = `${row.processName.toLowerCase()}\u0000${appName ?? ''}`
    const total = totals.get(key) ?? { processName: row.processName, appName, exePath: null, minutes: 0 }
    total.minutes += row.minutes
    if (row.exePath) total.exePath = row.exePath
    totals.set(key, total)
  }
  return [...totals.values()].sort((a, b) => b.minutes - a.minutes)
}

function categoryLabel(name: string): string {
  return (CATEGORIES as readonly string[]).includes(name) ? t.categoryName(name as Category) : name
}

/** One day of one user. Each name and path is a JSON string from the PC: React renders it as text. */
function UsageDay({ day }: { day: UsageDayItem }) {
  const categories = Object.entries(day.summary.categoryUsage ?? {}).filter(([, minutes]) => minutes > 0)
  const apps = appTotals(day)
  const blocked = day.summary.blockedStarts ?? []
  const requests = day.summary.graceRequests ?? []
  return (
    <article className="usage-day">
      <h3>{t.usageDayTitle(formatDay(day.date), day.username)}</h3>
      <p>{t.usageMinutes(formatMinutes(day.minutesUsed), formatMinutes(day.bonusMinutes))}</p>
      <p>
        <strong>{t.usageCategories}:</strong>{' '}
        {categories.length === 0 ? t.usageNone : categories.map(([name, minutes]) => `${categoryLabel(name)} ${formatMinutes(minutes)}`).join(', ')}
      </p>
      <div>
        <strong>{t.usageApps}:</strong> {apps.length === 0 && t.usageNone}
        {apps.length > 0 && (
          <ul className="usage-list">
            {apps.map((a) => (
              <li key={`${a.processName.toLowerCase()}:${a.appName ?? ''}`} title={t.exePathTooltip(a.exePath)}>
                {a.appName && <strong>{a.appName}</strong>} <code>{a.processName}</code> {formatMinutes(a.minutes)}
              </li>
            ))}
          </ul>
        )}
      </div>
      <div>
        <strong>{t.usageBlocked}:</strong> {blocked.length === 0 && t.usageNone}
        {blocked.length > 0 && (
          <ul className="usage-list">
            {blocked.map((b) => (
              <li key={`${b.fileName}:${b.exePath}`}>
                <code>{b.fileName}</code> {t.usageBlockedCounts(b.closedCount, b.suspendedCount)}
                <br />
                <small>{b.exePath}</small>
              </li>
            ))}
          </ul>
        )}
      </div>
      <div>
        <strong>{t.usageRequests}:</strong> {requests.length === 0 && t.usageNone}
        {requests.length > 0 && (
          <ul className="usage-list">
            {requests.map((r) => (
              <li key={r.id}>
                {t.usageRequestKind(r.kind)}: {t.requestStatus(r.status)}
                {r.kind === 'extension' ? ` (${t.requestMinutes(r.requestedMinutes)})` : ''}
                {r.requestedStart && r.requestedEnd ? ` (${r.requestedStart}–${r.requestedEnd})` : ''}
              </li>
            ))}
          </ul>
        )}
      </div>
      <small className="muted">{t.usageReceived(formatDateTime(day.receivedAt))}</small>
    </article>
  )
}

/**
 * The day summaries of the selected PC for a date range (design D14; spec "Usage summaries are shown as text"). The
 * page shows each exe name, path and file name as text, never as HTML.
 */
export function UsageCard({ deviceId }: { deviceId: string }) {
  const [range, setRange] = useState(defaultUsageRange)
  const [data, setData] = useState<UsageRange | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const count = dayCount(range.from, range.to)
  const valid = Number.isFinite(count) && count >= 1 && count < USAGE_MAX_DAYS

  useEffect(() => {
    if (!valid) return
    let active = true
    serverApi
      .getUsage(deviceId, range.from, range.to)
      .then((result) => {
        if (!active) return
        setData(result)
        setLoadError(null)
      })
      .catch((e: unknown) => active && setLoadError(errorMessage(e)))
    return () => {
      active = false
    }
  }, [deviceId, range.from, range.to, valid])

  const days = [...(data?.days ?? [])].sort((a, b) => b.date.localeCompare(a.date) || a.username.localeCompare(b.username))
  return (
    <section className="card section" aria-labelledby="usage-title">
      <h2 id="usage-title"><ChartLine aria-hidden="true" />{t.usageTitle}</h2>
      <p className="hint">{t.usageHint}</p>
      <div className="row">
        <label className="check">
          <span>{t.usageFrom}</span>
          <input className="input input-sm" type="date" aria-label={t.usageFrom} value={range.from} onChange={(e) => setRange((r) => ({ ...r, from: e.target.value }))} />
        </label>
        <label className="check">
          <span>{t.usageTo}</span>
          <input className="input input-sm" type="date" aria-label={t.usageTo} value={range.to} onChange={(e) => setRange((r) => ({ ...r, to: e.target.value }))} />
        </label>
      </div>
      {!valid && <div className="banner banner-error">{t.usageRangeInvalid(USAGE_MAX_DAYS - 1)}</div>}
      {data?.timeZoneWarning && <div className="banner banner-warn">{data.timeZoneWarning}</div>}
      {loadError && <div className="banner banner-error">{t.usageLoadFailed(loadError)}</div>}
      {data === null ? (
        !loadError && valid && <div className="muted">{t.loading}</div>
      ) : days.length === 0 ? (
        <div className="empty">{t.usageEmpty}</div>
      ) : (
        <div className="stack">
          {days.map((day) => (
            <UsageDay key={`${day.sid}:${day.date}`} day={day} />
          ))}
        </div>
      )}
    </section>
  )
}
