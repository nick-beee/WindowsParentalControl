import { Pause, Play } from 'lucide-react'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { ApiError } from '../api/client'
import { useApi, useHost } from '../api/context'
import { BREAK_BREAK_MINUTES, BREAK_USE_MINUTES, type BreakStatus } from '../api/types'
import { errorMessage, useNotify } from '../components/notices'
import { breakPlanText, clockTime } from '../format'
import { t } from '../i18n'
import { dirtyFields, isPartDirty, partFields } from '../save/draft'
import type { SavePart } from '../save/plan'
import { useDraft, useSaveSection } from '../save/SaveScope'
import { breakRuleBody, breakRuleFields, type BreakRuleFields } from './breakRule'
import { CategoryBreaksSection } from './CategoryBreaksSection'

const RANGES = [BREAK_USE_MINUTES.min, BREAK_USE_MINUTES.max, BREAK_BREAK_MINUTES.min, BREAK_BREAK_MINUTES.max] as const

interface RowProps {
  item: BreakStatus
  values: BreakRuleFields
  /** The fields that differ from the saved rule. */
  changed: readonly string[]
  failed: boolean
  onField: (field: keyof BreakRuleFields, value: string | boolean) => void
  reload: () => Promise<void>
}

function BreakRow({ item, values, changed, failed, onField, reload }: RowProps) {
  const api = useApi()
  const host = useHost()
  const notify = useNotify()
  const [busy, setBusy] = useState(false)
  const user = item.username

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
    <tr data-dirty={changed.length > 0 || undefined} data-failed={failed || undefined}>
      <td>
        <strong>{user}</strong>
      </td>
      <td data-label={t.colBreakOn}>
        <input type="checkbox" aria-label={t.breakOnLabel(user)} checked={values.enabled} onChange={(e) => onField('enabled', e.target.checked)} />
      </td>
      <td data-label={t.colUseMinutes}>
        <input
          className="input input-sm"
          type="number"
          min={BREAK_USE_MINUTES.min}
          max={BREAK_USE_MINUTES.max}
          aria-label={t.useMinutesLabel(user)}
          data-dirty={changed.includes('use') || undefined}
          value={values.use}
          onChange={(e) => onField('use', e.target.value)}
        />
      </td>
      <td data-label={t.colBreakMinutes}>
        <input
          className="input input-sm"
          type="number"
          min={BREAK_BREAK_MINUTES.min}
          max={BREAK_BREAK_MINUTES.max}
          aria-label={t.breakMinutesLabel(user)}
          data-dirty={changed.includes('pause') || undefined}
          value={values.pause}
          onChange={(e) => onField('pause', e.target.value)}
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
        {item.offToday && <span className="badge badge-neutral">{t.offTodayBadge}</span>}
      </td>
      <td className="actions-cell min-w-0">
        {running && (
          <button type="button" className="btn btn-sm btn-warning" aria-label={t.breakEndLabel(user)} disabled={busy} onClick={() => void endBreak()}>
            <Play aria-hidden="true" />{t.breakEnd}
          </button>
        )}
      </td>
    </tr>
  )
}

/** The part id of the Break Rule of a user in the draft of the page. */
function partId(userId: number): string {
  return `break:${userId}`
}

/**
 * The Break Rule of each Restricted User (on/off, N, M), the Continuous Use or the running Break, and a button that
 * ends a running Break. The fields write to the draft of the page; the save bar of the page saves them (SaveScope). `tick` changes with each dashboard refresh; the card then loads the state again.
 */
export function BreaksCard({ tick }: { tick: number }) {
  const api = useApi()
  const { draft, setField, failedIds } = useDraft()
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

  // One part of the save plan for each rule that the parent changed.
  const parts = useMemo<SavePart[]>(
    () =>
      (items ?? []).flatMap((item) => {
        const id = partId(item.userId)
        const loaded = breakRuleFields(item)
        if (!isPartDirty(loaded, draft, id)) return []
        const body = breakRuleBody(partFields(loaded, draft, id), BREAK_USE_MINUTES, BREAK_BREAK_MINUTES)
        return [
          {
            id,
            label: t.partBreak(item.username),
            validate: () => (body ? null : t.breakRangeError(...RANGES)),
            run: () => (body ? api.setBreakRule(item.userId, body) : Promise.reject(new Error('invalid'))),
          },
        ]
      }),
    [items, draft, api],
  )
  useSaveSection('breaks', parts, load)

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
                <th><span className="sr-only">{t.colAction}</span></th>
              </tr>
            </thead>
            <tbody>
              {items.map((item) => {
                const id = partId(item.userId)
                const loaded = breakRuleFields(item)
                return (
                  <BreakRow
                    key={item.userId}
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
      )}
      <CategoryBreaksSection tick={tick} />
    </section>
  )
}
