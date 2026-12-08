import { CalendarClock, Coffee, Moon } from 'lucide-react'
import { useCallback, useEffect, useState } from 'react'
import { useApi } from '../api/context'
import type { TodayItem } from '../api/types'
import { errorMessage, useNotify } from '../components/notices'
import { t } from '../i18n'

/** The latest end of a day: a Bedtime Extension cannot go later (bedtime-extension, design D1). */
const NO_END = '23:59'

/**
 * The block "Heute" of one child (bedtime-extension, design D6): today's end, the breaks state and the commands +30,
 * +60, "Kein Ende heute" and "Pausen heute aus" / "Pausen wieder an". A button sends its command at once and shows the
 * result; it is not a field of the save bar (ADR 0018 decision 8). The name comes from the PC: React renders it as text.
 */
export function TodayControls({ item, onChange }: { item: TodayItem; onChange: (item: TodayItem) => void }) {
  const api = useApi()
  const notify = useNotify()
  const [busy, setBusy] = useState(false)
  const user = item.username
  const end = item.scheduleEnd
  const canExtend = end !== null && end < NO_END

  async function send(action: () => Promise<TodayItem>, success: (next: TodayItem) => string) {
    setBusy(true)
    try {
      const next = await action()
      onChange(next)
      notify.ok(success(next))
    } catch (e) {
      notify.error(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  const moved = (next: TodayItem) => t.todayMoved(user, next.scheduleEnd ?? NO_END)
  return (
    <div className="today-block" role="group" aria-label={t.todayGroupLabel(user)}>
      <p className="child-line">
        <Moon aria-hidden="true" />
        <span>{end !== null ? t.todayEnd(end) : t.todayNoSchedule}</span>
        {item.extended && <span className="badge badge-approved">{t.todayExtended}</span>}
        {item.extended && item.normalEnd && <span>{t.todayNormalEnd(item.normalEnd)}</span>}
      </p>
      {item.breaksOff && (
        <p className="child-line">
          <Coffee aria-hidden="true" />
          <span className="badge badge-neutral">{t.todayBreaksOffBadge}</span>
        </p>
      )}
      <div className="row">
        {([30, 60] as const).map((minutes) => (
          <button
            key={minutes}
            type="button"
            className="btn btn-sm btn-secondary"
            aria-label={t.todayPlusLabel(minutes, user)}
            disabled={busy || !canExtend}
            onClick={() => void send(() => api.bedtime(item.userId, { addMinutes: minutes }), moved)}
          >
            <CalendarClock aria-hidden="true" />
            {t.todayPlus(minutes)}
          </button>
        ))}
        <button
          type="button"
          className="btn btn-sm btn-secondary"
          aria-label={t.todayNoEndLabel(user)}
          disabled={busy || !canExtend}
          onClick={() => void send(() => api.bedtime(item.userId, { noEnd: true }), moved)}
        >
          {t.todayNoEnd}
        </button>
        {item.breaksFeature && (
          <button
            type="button"
            className="btn btn-sm btn-secondary"
            aria-label={item.breaksOff ? t.todayBreaksOnLabel(user) : t.todayBreaksOffLabel(user)}
            disabled={busy}
            onClick={() =>
              void send(
                () => api.setBreaksOff(item.userId, !item.breaksOff),
                (next) => (next.breaksOff ? t.todayBreaksOffDone(user) : t.todayBreaksOnDone(user)),
              )
            }
          >
            <Coffee aria-hidden="true" />
            {item.breaksOff ? t.todayBreaksOn : t.todayBreaksOff}
          </button>
        )}
      </div>
      {!item.breaksFeature && <p className="hint">{t.todayBreaksFeatureMissing}</p>}
    </div>
  )
}

/** Replaces the item of the same user in the list. */
export function withTodayItem(list: TodayItem[], item: TodayItem): TodayItem[] {
  return list.map((i) => (i.userId === item.userId ? item : i))
}

/**
 * The today items of the host: at the mount and each time `tick` changes. A failed load keeps the last items. A host
 * without the route (an older PC or server) gives an empty list.
 */
export function useToday(tick: number) {
  const api = useApi()
  const [items, setItems] = useState<TodayItem[] | null>(null)
  const [error, setError] = useState<string | null>(null)

  const load = useCallback(async () => {
    try {
      setItems(await api.getToday())
      setError(null)
    } catch (e) {
      setError(errorMessage(e))
    }
  }, [api])

  useEffect(() => {
    void load()
  }, [load, tick])

  const update = useCallback((item: TodayItem) => setItems((list) => (list ? withTodayItem(list, item) : [item])), [])
  return { items, error, update, reload: load }
}

/** The card "Heute" of the page "Zeiten": the block of each child. */
export function TodayCard({ tick }: { tick: number }) {
  const { items, error, update } = useToday(tick)
  return (
    <section className="card section" aria-labelledby="today-title">
      <h2 id="today-title">
        <Moon aria-hidden="true" />
        {t.todayCardTitle}
      </h2>
      <p className="hint">{t.todayHint}</p>
      {error && <div className="banner banner-error">{`${t.todayLoadFailed} ${error}`}</div>}
      {items === null ? (
        !error && <div className="muted">{t.loading}</div>
      ) : items.length === 0 ? (
        <div className="empty">{t.overviewNoChildren}</div>
      ) : (
        <div className="today-list">
          {items.map((item) => (
            <div key={item.userId} className="today-item">
              <strong>{item.username}</strong>
              <TodayControls item={item} onChange={update} />
            </div>
          ))}
        </div>
      )}
    </section>
  )
}
