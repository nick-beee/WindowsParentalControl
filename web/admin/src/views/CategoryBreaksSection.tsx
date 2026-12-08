import { Pause, Play, TriangleAlert } from 'lucide-react'
import { useCallback, useEffect, useMemo, useState } from 'react'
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
import { dirtyFields, isPartDirty, partFields } from '../save/draft'
import type { SavePart } from '../save/plan'
import { useDraft, useSaveSection } from '../save/SaveScope'
import { breakRuleBody, breakRuleFields, type BreakRuleFields } from './breakRule'

const RANGES = [
  CATEGORY_BREAK_USE_MINUTES.min,
  CATEGORY_BREAK_USE_MINUTES.max,
  CATEGORY_BREAK_BREAK_MINUTES.min,
  CATEGORY_BREAK_BREAK_MINUTES.max,
] as const

interface RowProps {
  user: CategoryBreakUser
  item: CategoryBreakItem
  values: BreakRuleFields
  /** The fields that differ from the saved rule. */
  changed: readonly string[]
  failed: boolean
  onField: (field: keyof BreakRuleFields, value: string | boolean) => void
  reload: () => Promise<void>
}

function CategoryBreakRow({ user, item, values, changed, failed, onField, reload }: RowProps) {
  const api = useApi()
  const host = useHost()
  const notify = useNotify()
  const [busy, setBusy] = useState(false)
  const name = user.username
  const category = t.categoryName(item.category)
  // On the server, a PC without the feature cannot get a rule that is on (ADR 0017). The parent can only turn a rule off.
  const locked = !user.deviceSupported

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
    <tr data-dirty={changed.length > 0 || undefined} data-failed={failed || undefined}>
      <td>{category}</td>
      <td data-label={t.colBreakOn}>
        <input
          type="checkbox"
          aria-label={t.categoryBreakOnLabel(category, name)}
          checked={values.enabled}
          // A rule that is on for a PC without the feature keeps its switch, so the parent can turn it off.
          disabled={locked && !item.enabled}
          onChange={(e) => onField('enabled', e.target.checked)}
        />
      </td>
      <td data-label={t.colPlayMinutes}>
        <input
          className="input input-sm"
          type="number"
          min={CATEGORY_BREAK_USE_MINUTES.min}
          max={CATEGORY_BREAK_USE_MINUTES.max}
          aria-label={t.categoryBreakUseLabel(category, name)}
          data-dirty={changed.includes('use') || undefined}
          value={values.use}
          onChange={(e) => onField('use', e.target.value)}
        />
      </td>
      <td data-label={t.colBreakMinutes}>
        <input
          className="input input-sm"
          type="number"
          min={CATEGORY_BREAK_BREAK_MINUTES.min}
          max={CATEGORY_BREAK_BREAK_MINUTES.max}
          aria-label={t.categoryBreakMinutesLabel(category, name)}
          data-dirty={changed.includes('pause') || undefined}
          value={values.pause}
          onChange={(e) => onField('pause', e.target.value)}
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
      <td className="actions-cell min-w-0">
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

/** The part id of one Category Break Rule in the draft of the page. */
function partId(userId: number, category: string): string {
  return `category-break:${userId}:${category}`
}

/**
 * The Category Break Rules of each Restricted User (category-breaks, design D11): one row per App Category except
 * System, with the switch, N, M, the state and an end button. The fields write to the draft of the page (SaveScope). `tick` changes with each dashboard refresh.
 */
export function CategoryBreaksSection({ tick }: { tick: number }) {
  const api = useApi()
  const { draft, setField, failedIds } = useDraft()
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

  // One part of the save plan for each rule that the parent changed.
  const parts = useMemo<SavePart[]>(
    () =>
      (users ?? []).flatMap((user) =>
        user.categories.flatMap((item) => {
          const id = partId(user.userId, item.category)
          const loaded = breakRuleFields(item)
          if (!isPartDirty(loaded, draft, id)) return []
          const body = breakRuleBody(partFields(loaded, draft, id), CATEGORY_BREAK_USE_MINUTES, CATEGORY_BREAK_BREAK_MINUTES)
          return [
            {
              id,
              label: t.partCategoryBreak(t.categoryName(item.category), user.username),
              validate: () => (body ? null : t.breakRangeError(...RANGES)),
              run: () =>
                body ? api.setCategoryBreakRule(user.userId, item.category, body) : Promise.reject(new Error('invalid')),
            },
          ]
        }),
      ),
    [users, draft, api],
  )
  useSaveSection('category-breaks', parts, load)

  return (
    <div className="subsection" aria-labelledby="category-breaks-title" role="group">
      <h3 id="category-breaks-title">{t.categoryBreaksTitle}</h3>
      <p className="hint">{t.categoryBreaksHint(...RANGES)}</p>
      {loadError && <div className="banner banner-error">{`${t.categoryBreaksLoadFailed} ${loadError}`}</div>}
      {users === null
        ? !loadError && <div className="muted">{t.loading}</div>
        : users.map((user) => (
            <div key={user.userId} className="table-responsive" role="group" aria-label={t.categoryBreakUserTitle(user.username)}>
              <h4>
                {user.username}
                {user.offToday && <span className="badge badge-neutral ml-2">{t.offTodayBadge}</span>}
              </h4>
              {!user.deviceSupported && <div className="banner banner-warn">{t.categoryBreakUnsupported}</div>}
              <table className="table-stack">
                <thead>
                  <tr>
                    <th>{t.colCategory}</th>
                    <th>{t.colBreakOn}</th>
                    <th>{t.colPlayMinutes}</th>
                    <th>{t.colBreakMinutes}</th>
                    <th>{t.colBreakState}</th>
                    <th><span className="sr-only">{t.colAction}</span></th>
                  </tr>
                </thead>
                <tbody>
                  {user.categories.map((item) => {
                    const id = partId(user.userId, item.category)
                    const loaded = breakRuleFields(item)
                    return (
                      <CategoryBreakRow
                        key={item.category}
                        user={user}
                        item={item}
                        values={partFields(loaded, draft, id)}
                        changed={dirtyFields(loaded, draft, id)}
                        failed={failedIds.has(id)}
                        onField={(field, value) => setField(id, field, value, loaded[field])}
                        reload={load}
                      />
                    )
                  })}
                </tbody>
              </table>
            </div>
          ))}
    </div>
  )
}
