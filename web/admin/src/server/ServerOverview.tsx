import { Monitor, Plus } from 'lucide-react'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { createApi, deviceBase } from '../api/client'
import { ApiProvider } from '../api/context'
import { serverApi } from '../api/server'
import type { BreakStatus, Device, Schedule, TodayItem, UsageDayItem } from '../api/types'
import { formatDateTime, isoDate } from '../format'
import { t } from '../i18n'
import { ChildTile } from '../views/ChildTile'
import { TodayControls, withTodayItem } from '../views/TodayControls'
import { serverChildTile } from '../views/overview'
import { DASHBOARD_REFRESH_MS } from '../views/usePageData'
import { CommandsCard } from './CommandsCard'
import { useDeviceCommands } from './useDeviceCommands'

/** A PC with a contact in the last 3 minutes is online (a connected PC reads the server every 30 seconds). */
export const ONLINE_MS = 3 * 60_000

export function isOnline(device: Device, now = Date.now()): boolean {
  const last = device.lastContact ? Date.parse(device.lastContact) : NaN
  return Number.isFinite(last) && now - last < ONLINE_MS
}

interface Props {
  /** The device list of the frame; null while it loads. */
  devices: Device[] | null
  labelOf: (device: Device) => string
  refresh: number
  onAddDevice: () => void
}

/**
 * The page "Übersicht" of the Policy Server (ADR 0018): for each PC its state, one tile for each child with the minutes
 * of today and the quick actions, and the Server Commands. The server has no live session: the tiles show the minutes
 * that the PC sent and no live state (see `serverChildTile`).
 */
export function ServerOverview({ devices, labelOf, refresh, onAddDevice }: Props) {
  const active = (devices ?? []).filter((d) => !d.removed)
  if (devices === null) return <div className="card muted">{t.loading}</div>
  if (active.length === 0) {
    return (
      <section className="card empty-state" aria-labelledby="no-devices-title">
        <Monitor aria-hidden="true" className="empty-icon" />
        <p id="no-devices-title">{t.overviewNoDevices}</p>
        <button type="button" className="btn btn-primary" onClick={onAddDevice}>
          <Plus aria-hidden="true" />
          {t.addPc}
        </button>
      </section>
    )
  }
  return (
    <>
      <p className="hint">{t.overviewServerHint}</p>
      {active.map((device) => (
        <DeviceOverview key={device.deviceId} device={device} label={labelOf(device)} refresh={refresh} />
      ))}
    </>
  )
}

function DeviceOverview({ device, label, refresh }: { device: Device; label: string; refresh: number }) {
  const deviceId = device.deviceId
  const client = useMemo(() => createApi(deviceBase(deviceId)), [deviceId])
  const [breaks, setBreaks] = useState<BreakStatus[]>([])
  const [usage, setUsage] = useState<UsageDayItem[]>([])
  const [todayItems, setTodayItems] = useState<TodayItem[]>([])
  const updateToday = useCallback((item: TodayItem) => setTodayItems((list) => withTodayItem(list, item)), [])
  const [schedules, setSchedules] = useState<Record<number, Schedule>>({})
  const [changes, setChanges] = useState(0)
  const changed = useCallback(() => setChanges((n) => n + 1), [])
  const commands = useDeviceCommands(deviceId, client, changed)
  const children = device.users.filter((u) => u.isRestricted && !u.removed)
  const childKey = children.map((u) => u.userId).join(',')
  const today = isoDate(new Date())

  // The Break Rules and the usage day of today: at the mount, every 10 seconds and after each action. The interval
  // stops when the parent leaves the page.
  useEffect(() => {
    let live = true
    const load = async () => {
      const [b, u, d] = await Promise.allSettled([client.getBreaks(), serverApi.getUsage(deviceId, today, today), client.getToday()])
      if (!live) return
      if (b.status === 'fulfilled') setBreaks(b.value)
      if (u.status === 'fulfilled') setUsage(u.value.days)
      if (d.status === 'fulfilled') setTodayItems(d.value)
    }
    void load()
    const id = window.setInterval(() => void load(), DASHBOARD_REFRESH_MS)
    return () => {
      live = false
      window.clearInterval(id)
    }
  }, [client, deviceId, today, refresh, changes])

  // The schedule of each child gives the daily time of today (a custom day or an exception).
  useEffect(() => {
    let live = true
    for (const id of childKey ? childKey.split(',').map(Number) : []) {
      client
        .getSchedule(id)
        .then((s) => live && setSchedules((all) => ({ ...all, [id]: s })))
        .catch(() => {})
    }
    return () => {
      live = false
    }
  }, [client, childKey, refresh])

  const online = isOnline(device)
  return (
    <ApiProvider value={client} host="server">
      <section className="card" aria-labelledby={`pc-${deviceId}`}>
        <div className="row-between">
          <h2 id={`pc-${deviceId}`}>
            <Monitor aria-hidden="true" />
            {label}
          </h2>
          <div className="row">
            <span className={online ? 'badge badge-approved' : 'badge badge-neutral'}>
              <span className={`status-dot${online ? '' : ' status-dot-off'}`} />
              {online ? t.pcOnline : t.pcOffline}
            </span>
            {device.revisionBehind && <span className="badge badge-pending">{t.revisionBehind}</span>}
          </div>
        </div>
        <p className="hint">{t.deviceLastContact(device.lastContact ? formatDateTime(device.lastContact) : t.neverContact)}</p>
        {device.timeZoneWarning && <div className="banner banner-warn">{device.timeZoneWarning}</div>}
        {device.categoryBreaksWarning && <div className="banner banner-warn">{device.categoryBreaksWarning}</div>}
        {device.categoryModesWarning && <div className="banner banner-warn">{device.categoryModesWarning}</div>}
        {children.length === 0 ? (
          <div className="empty">{t.overviewNoChildren}</div>
        ) : (
          <div className="tile-grid">
            {children.map((user) => {
              const tile = serverChildTile({
                userId: user.userId,
                username: user.username,
                usage: usage.find((d) => d.date === today && (d.userId === user.userId || d.sid === user.sid)),
                schedule: schedules[user.userId] ?? null,
                breaks: breaks.find((b) => b.userId === user.userId),
                today,
              })
              return (
                <ChildTile
                  key={user.userId}
                  tile={tile}
                  actions={{
                    lock: () => commands.actions.lock(user),
                    grant: (minutes) => commands.actions.grant(user, minutes),
                    endBreak: () => commands.actions.endBreak(user),
                  }}
                  today={(() => {
                    const item = todayItems.find((i) => i.userId === user.userId)
                    return item ? <TodayControls item={item} onChange={updateToday} /> : null
                  })()}
                />
              )
            })}
          </div>
        )}
      </section>
      <CommandsCard deviceId={deviceId} version={commands.version} />
      {commands.dialog}
    </ApiProvider>
  )
}
