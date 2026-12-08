import { Pause, Play, Save, TriangleAlert } from 'lucide-react'
import { useCallback, useEffect, useState } from 'react'
import { ApiError } from '../api/client'
import { useApi, useHost } from '../api/context'
import {
  CATEGORY_BREAK_BREAK_MINUTES,
  CATEGORY_BREAK_USE_MINUTES,
  type CategoryBreakItem,
  type CategoryBreakUser,
} from '../api/types'
import { errorMessage, useNotify } from '../components/notices'
import { breakPlanText, clockTime } from '../format'
import { t } from '../i18n'

const RANGES = [
  CATEGORY_BREAK_USE_MINUTES.min,
  CATEGORY_BREAK_USE_MINUTES.max,
  CATEGORY_BREAK_BREAK_MINUTES.min,
  CATEGORY_BREAK_BREAK_MINUTES.max,
] as const

function inRange(value: number, range: { min: number; max: number }): boolean {
  return Number.isInteger(value) && value >= range.min && value <= range.max
}

/** True if N and M are whole numbers in the ranges of the Category Break Rule. */
export function isValidCategoryBreakRule(useMinutes: number, breakMinutes: number): boolean {
  return inRange(useMinutes, CATEGORY_BREAK_USE_MINUTES) && inRange(breakMinutes, CATEGORY_BREAK_BREAK_MINUTES)
}

interface RowProps {
  user: CategoryBreakUser
  item: CategoryBreakItem
  reload: () => Promise<void>
}

function CategoryBreakRow({ user, item, reload }: RowProps) {
  const api = useApi()
  const host = useHost()
  const notify = useNotify()
  const [enabled, setEnabled] = useState(item.enabled)
  const [useText, setUseText] = useState(String(item.useMinutes))
  const [breakText, setBreakText] = useState(String(item.breakMinutes))
  const [busy, setBusy] = useState(false)
  const name = user.username
  const category = t.categoryName(item.category)
  // On the server, a PC without the feature cannot get a rule that is on (ADR 0017); a rule that is off still saves.
  const locked = !user.deviceSupported

  async function save() {
    const useMinutes = Number(useText.trim())
    const breakMinutes = Number(breakText.trim())
    if (useText.trim() === '' || breakText.trim() === '' || !isValidCategoryBreakRule(useMinutes, breakMinutes)) {
      notify.error(t.breakRangeError(...RANGES))
      return
    }
    setBusy(true)
    try {
      await api.setCategoryBreakRule(user.userId, item.category, { enabled: enabled && !locked, useMinutes, breakMinutes })
      notify.ok(t.categoryBreakSaved(category, name))
      await reload()
    } catch (e) {
      notify.error(t.notSaved(errorMessage(e)))
    } finally {
      setBusy(false)
    }
  }

  async function end() {
    if (!window.confirm(t.confirmEndCategoryBreak(category, name))) return
    setBusy(true)
    try {
      // The Policy Server answers 202 with queued: it sent the Server Command end_category_break (design D8).
      const result = await api.endCategoryBreak(user.userId, item.category)
      notify.ok(
        result.queued ? t.commandQueued(t.commandKind('end_category_break'), name) : t.categoryBreakEnded(category, name),
      )
    } catch (e) {
      // A 409 of the PC: no Category Break runs. A 409 of the server: the PC does not know category breaks (its own text).
      notify.error(e instanceof ApiError && e.status === 409 && host === 'pc' ? t.categoryBreakNotRunning : errorMessage(e))
    } finally {
      setBusy(false)
    }
    await reload()
  }

  const endsAt = item.breakEndsAt
  // On the server an end button for each rule that is on: the server has no live state (spec "Admin card on the Policy Server").
  const canEnd = !locked && (endsAt !== null || (host === 'server' && item.enabled))
  return (
    <tr>
      <td>{category}</td>
      <td data-label={t.colBreakOn}>
        <input
          type="checkbox"
          aria-label={t.categoryBreakOnLabel(category, name)}
          checked={enabled && !locked}
          disabled={locked}
          onChange={(e) => setEnabled(e.target.checked)}
        />
      </td>
      <td data-label={t.colPlayMinutes}>
        <input
          className="input input-sm"
          type="number"
          min={CATEGORY_BREAK_USE_MINUTES.min}
          max={CATEGORY_BREAK_USE_MINUTES.max}
          aria-label={t.categoryBreakUseLabel(category, name)}
          value={useText}
          onChange={(e) => setUseText(e.target.value)}
        />
      </td>
      <td data-label={t.colBreakMinutes}>
        <input
          className="input input-sm"
          type="number"
          min={CATEGORY_BREAK_BREAK_MINUTES.min}
          max={CATEGORY_BREAK_BREAK_MINUTES.max}
          aria-label={t.categoryBreakMinutesLabel(category, name)}
          value={breakText}
          onChange={(e) => setBreakText(e.target.value)}
        />
      </td>
      <td data-label={t.colBreakState}>
        {locked && item.enabled ? (
          // A rule that is on for a PC that lost the feature: the PC refuses each revision until the rule is off.
          <span className="badge badge-pending"><TriangleAlert aria-hidden="true" />{t.categoryBreakLockedOn}</span>
        ) : endsAt !== null ? (
          <span className="badge badge-pending"><Pause aria-hidden="true" />{t.categoryBreakRunning(clockTime(endsAt))}</span>
        ) : item.enabled && host === 'server' ? (
          <span className="badge badge-approved">{t.breakOnBadge}</span>
        ) : item.enabled ? (
          <span>{t.categoryBreakPlay(item.playMinutes, item.breakPointMinutes ?? item.useMinutes)}</span>
        ) : (
          <span className="badge badge-neutral">{t.breakOff}</span>
        )}
        {item.enabled && breakPlanText(item.todayPlan) !== null && <div className="muted">{breakPlanText(item.todayPlan)}</div>}
      </td>
      <td className="actions-cell">
        <button
          type="button"
          className="btn btn-sm btn-primary"
          aria-label={t.categoryBreakSave(category, name)}
          disabled={busy}
          onClick={() => void save()}
        >
          <Save aria-hidden="true" />{t.save}
        </button>
        {canEnd && (
          <button
            type="button"
            className="btn btn-sm btn-warning"
            aria-label={t.categoryBreakEndLabel(category, name)}
            disabled={busy}
            onClick={() => void end()}
          >
            <Play aria-hidden="true" />{t.categoryBreakEnd(category)}
          </button>
        )}
      </td>
    </tr>
  )
}

/**
 * The Category Break Rules of each Restricted User (category-breaks, design D11): one row per App Category except
 * System, with the switch, N, M, the state and an end button. `tick` changes with each dashboard refresh.
 */
export function CategoryBreaksSection({ tick }: { tick: number }) {
  const api = useApi()
  const [users, setUsers] = useState<CategoryBreakUser[] | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)

  const load = useCallback(async () => {
    try {
      setUsers(await api.getCategoryBreaks())
      setLoadError(null)
    } catch (e) {
      setLoadError(errorMessage(e))
    }
  }, [api])

  useEffect(() => {
    void load()
  }, [load, tick])

  return (
    <div className="subsection" aria-labelledby="category-breaks-title" role="group">
      <h3 id="category-breaks-title">{t.categoryBreaksTitle}</h3>
      <p className="hint">{t.categoryBreaksHint(...RANGES)}</p>
      {loadError && <div className="banner banner-error">{`${t.categoryBreaksLoadFailed} ${loadError}`}</div>}
      {users === null
        ? !loadError && <div className="muted">{t.loading}</div>
        : users.map((user) => (
            <div key={user.userId} className="table-responsive" role="group" aria-label={t.categoryBreakUserTitle(user.username)}>
              <h4>{user.username}</h4>
              {!user.deviceSupported && <div className="banner banner-warn">{t.categoryBreakUnsupported}</div>}
              <table className="table-stack">
                <thead>
                  <tr>
                    <th>{t.colCategory}</th>
                    <th>{t.colBreakOn}</th>
                    <th>{t.colPlayMinutes}</th>
                    <th>{t.colBreakMinutes}</th>
                    <th>{t.colBreakState}</th>
                    <th>{t.colAction}</th>
                  </tr>
                </thead>
                <tbody>
                  {user.categories.map((item) => (
                    // A new key after a change of the rule resets the fields of the row.
                    <CategoryBreakRow
                      key={`${user.userId}:${item.category}:${item.enabled}:${item.useMinutes}:${item.breakMinutes}`}
                      user={user}
                      item={item}
                      reload={load}
                    />
                  ))}
                </tbody>
              </table>
            </div>
          ))}
    </div>
  )
}
