import { Pause, Play, Save } from 'lucide-react'
import { useCallback, useEffect, useState } from 'react'
import { ApiError } from '../api/client'
import { useApi, useHost } from '../api/context'
import { BREAK_BREAK_MINUTES, BREAK_USE_MINUTES, type BreakStatus } from '../api/types'
import { errorMessage, useNotify } from '../components/notices'
import { breakPlanText, clockTime } from '../format'
import { t } from '../i18n'
import { CategoryBreaksSection } from './CategoryBreaksSection'

const RANGES = [BREAK_USE_MINUTES.min, BREAK_USE_MINUTES.max, BREAK_BREAK_MINUTES.min, BREAK_BREAK_MINUTES.max] as const

function inRange(value: number, range: { min: number; max: number }): boolean {
  return Number.isInteger(value) && value >= range.min && value <= range.max
}

/** True if N and M are whole numbers in the ranges of the Break Rule. */
export function isValidBreakRule(useMinutes: number, breakMinutes: number): boolean {
  return inRange(useMinutes, BREAK_USE_MINUTES) && inRange(breakMinutes, BREAK_BREAK_MINUTES)
}

interface RowProps {
  item: BreakStatus
  reload: () => Promise<void>
}

function BreakRow({ item, reload }: RowProps) {
  const api = useApi()
  const host = useHost()
  const notify = useNotify()
  const [enabled, setEnabled] = useState(item.enabled)
  const [useText, setUseText] = useState(String(item.useMinutes))
  const [breakText, setBreakText] = useState(String(item.breakMinutes))
  const [busy, setBusy] = useState(false)
  const user = item.username

  async function save() {
    const useMinutes = Number(useText.trim())
    const breakMinutes = Number(breakText.trim())
    if (useText.trim() === '' || breakText.trim() === '' || !isValidBreakRule(useMinutes, breakMinutes)) {
      notify.error(t.breakRangeError(...RANGES))
      return
    }
    setBusy(true)
    try {
      await api.setBreakRule(item.userId, { enabled, useMinutes, breakMinutes })
      notify.ok(t.breakRuleSaved(user))
      await reload()
    } catch (e) {
      notify.error(t.notSaved(errorMessage(e)))
    } finally {
      setBusy(false)
    }
  }

  async function endBreak() {
    if (!window.confirm(t.confirmEndBreak(user))) return
    setBusy(true)
    try {
      // The Policy Server answers 202 with queued: it sent the Server Command end_break (design D18).
      const result = await api.endBreak(item.userId)
      notify.ok(result.queued ? t.commandQueued(t.commandKind('end_break'), user) : t.breakEnded(user))
    } catch (e) {
      notify.error(e instanceof ApiError && e.status === 409 ? t.breakNotRunning : errorMessage(e))
    } finally {
      setBusy(false)
    }
    await reload()
  }

  const endsAt = item.breakEndsAt
  const running = endsAt !== null
  return (
    <tr>
      <td>
        <strong>{user}</strong>
      </td>
      <td data-label={t.colBreakOn}>
        <input type="checkbox" aria-label={t.breakOnLabel(user)} checked={enabled} onChange={(e) => setEnabled(e.target.checked)} />
      </td>
      <td data-label={t.colUseMinutes}>
        <input
          className="input input-sm"
          type="number"
          min={BREAK_USE_MINUTES.min}
          max={BREAK_USE_MINUTES.max}
          aria-label={t.useMinutesLabel(user)}
          value={useText}
          onChange={(e) => setUseText(e.target.value)}
        />
      </td>
      <td data-label={t.colBreakMinutes}>
        <input
          className="input input-sm"
          type="number"
          min={BREAK_BREAK_MINUTES.min}
          max={BREAK_BREAK_MINUTES.max}
          aria-label={t.breakMinutesLabel(user)}
          value={breakText}
          onChange={(e) => setBreakText(e.target.value)}
        />
      </td>
      <td data-label={t.colBreakState}>
        {endsAt !== null ? (
          <span className="badge badge-pending"><Pause aria-hidden="true" />{t.breakRunning(clockTime(endsAt))}</span>
        ) : item.enabled && host === 'server' ? (
          // The server has no live Continuous Use of the PC.
          <span className="badge badge-approved">{t.breakOnBadge}</span>
        ) : item.enabled ? (
          <span>{t.breakUse(item.continuousUseMinutes, item.breakPointMinutes ?? item.useMinutes)}</span>
        ) : (
          <span className="badge badge-neutral">{t.breakOff}</span>
        )}
        {item.enabled && breakPlanText(item.todayPlan) !== null && <div className="muted">{breakPlanText(item.todayPlan)}</div>}
      </td>
      <td className="actions-cell">
        <button type="button" className="btn btn-sm btn-primary" aria-label={t.breakSave(user)} disabled={busy} onClick={() => void save()}>
          <Save aria-hidden="true" />{t.save}
        </button>
        {running && (
          <button type="button" className="btn btn-sm btn-warning" aria-label={t.breakEndLabel(user)} disabled={busy} onClick={() => void endBreak()}>
            <Play aria-hidden="true" />{t.breakEnd}
          </button>
        )}
      </td>
    </tr>
  )
}

/**
 * The Break Rule of each Restricted User (on/off, N, M), the Continuous Use or the running Break, and a button that
 * ends a running Break. `tick` changes with each dashboard refresh; the card then loads the state again.
 */
export function BreaksCard({ tick }: { tick: number }) {
  const api = useApi()
  const [items, setItems] = useState<BreakStatus[] | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)

  const load = useCallback(async () => {
    try {
      setItems(await api.getBreaks())
      setLoadError(null)
    } catch (e) {
      setLoadError(errorMessage(e))
    }
  }, [api])

  useEffect(() => {
    void load()
  }, [load, tick])

  return (
    <section className="card section" aria-labelledby="breaks-title">
      <h2 id="breaks-title"><Pause aria-hidden="true" />{t.breaksTitle}</h2>
      <p className="hint">{t.breaksHint(...RANGES)}</p>
      {loadError && <div className="banner banner-error">{`${t.breaksLoadFailed} ${loadError}`}</div>}
      {items === null ? (
        !loadError && <div className="muted">{t.loading}</div>
      ) : items.length === 0 ? (
        <div className="empty">{t.breaksEmpty}</div>
      ) : (
        <div className="table-responsive">
          <table className="table-stack">
            <thead>
              <tr>
                <th>{t.colUser}</th>
                <th>{t.colBreakOn}</th>
                <th>{t.colUseMinutes}</th>
                <th>{t.colBreakMinutes}</th>
                <th>{t.colBreakState}</th>
                <th>{t.colAction}</th>
              </tr>
            </thead>
            <tbody>
              {items.map((item) => (
                // A new key after a change of the rule on the server resets the fields of the row.
                <BreakRow key={`${item.userId}:${item.enabled}:${item.useMinutes}:${item.breakMinutes}`} item={item} reload={load} />
              ))}
            </tbody>
          </table>
        </div>
      )}
      <CategoryBreaksSection tick={tick} />
    </section>
  )
}
