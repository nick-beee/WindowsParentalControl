import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { ApiError } from '../api/client'
import { useApi } from '../api/context'
import { serverApi } from '../api/server'
import type { AppRule, Categories, Dashboard, DashboardQuery, Device, DeviceUser } from '../api/types'
import { PageSection } from '../components/AppShell'
import { errorMessage, useNotify } from '../components/notices'
import { ScheduleDialog } from '../dialogs/ScheduleDialog'
import { formatDateTime } from '../format'
import { t } from '../i18n'
import { ActivityPanel, presetQuery, type DatePreset } from '../views/ActivityPanel'
import { BlockedStartsPanel } from '../views/BlockedStartsPanel'
import { BreaksCard } from '../views/BreaksCard'
import { CategoriesPanel } from '../views/CategoriesPanel'
import { UsersCard } from '../views/UsersCard'
import { CommandsCard } from './CommandsCard'
import { DeviceUsersCard, type UserActions } from './DeviceUsersCard'
import { ServerLockDialog } from './ServerLockDialog'
import { UsageCard } from './UsageCard'

/** The dashboard of the device reloads every 10 seconds, as on the PC. */
export const DEVICE_DASHBOARD_REFRESH_MS = 10_000

type Dialog =
  | { kind: 'lock'; user: DeviceUser }
  | { kind: 'schedule'; userId: number; username: string }
  | null

/**
 * The policy and the usage of one PC on the Policy Server (central-policy-server design D16). The cards of the PC
 * use the client of the device (`ApiProvider`), so they call `/api/admin/devices/{deviceId}/…` with the bodies of the
 * PC routes. The cards that need the live PC (sessions, capture, prompt, Grace Requests, update) are not here. The cards
 * are in the parts of the page that the sidebar links to (AppShell); the settings dialog opens from the sidebar.
 */
export function DeviceView({ device, label, picker }: { device: Device; label: string; picker?: ReactNode }) {
  const api = useApi()
  const notify = useNotify()
  const [query, setQuery] = useState<DashboardQuery>(() => ({ user: 'all', ...presetQuery('today') }))
  const [preset, setPreset] = useState<DatePreset>('today')
  const [data, setData] = useState<Dashboard | null>(null)
  const [tick, setTick] = useState(0)
  const [categories, setCategories] = useState<Categories | null>(null)
  const [rules, setRules] = useState<AppRule[] | null>(null)
  const [categoriesError, setCategoriesError] = useState<string | null>(null)
  const [dialog, setDialog] = useState<Dialog>(null)
  const [commandsVersion, setCommandsVersion] = useState(0)
  const deviceId = device.deviceId

  const loadDashboard = useCallback(async () => {
    try {
      setData(await api.getDashboard(query))
      setTick((n) => n + 1)
    } catch {
      // The next refresh tries again. A 401 reloads the page (client.ts).
    }
  }, [api, query])

  useEffect(() => {
    void loadDashboard()
    const id = window.setInterval(() => void loadDashboard(), DEVICE_DASHBOARD_REFRESH_MS)
    return () => window.clearInterval(id)
  }, [loadDashboard])

  const loadCategories = useCallback(async () => {
    try {
      const [cats, ruleList] = await Promise.all([api.getCategories(), api.getAppRules()])
      setCategories(cats)
      setRules(ruleList.rules)
      setCategoriesError(null)
    } catch (e) {
      setCategoriesError(errorMessage(e))
    }
  }, [api])

  useEffect(() => {
    void loadCategories()
  }, [loadCategories])

  const commandSent = useCallback(() => setCommandsVersion((n) => n + 1), [])

  async function send(action: () => Promise<unknown>, success: string) {
    try {
      await action()
      notify.ok(success)
    } catch (e) {
      notify.error(t.commandNotSent(errorMessage(e)))
    }
    commandSent()
  }

  const actions: UserActions = {
    lock: (user) => setDialog({ kind: 'lock', user }),
    signOut: (user) => {
      if (!window.confirm(t.confirmSignOut(user.username))) return
      void send(
        () => serverApi.sendCommand(deviceId, { kind: 'sign_out', userId: user.userId }),
        t.commandQueued(t.commandKind('sign_out'), user.username),
      )
    },
    endBreak: (user) => {
      if (!window.confirm(t.confirmEndBreak(user.username))) return
      void (async () => {
        try {
          // The route of the PC shape: the server answers 202 with queued and sends end_break (design D18).
          const result = await api.endBreak(user.userId)
          notify.ok(result.queued ? t.commandQueued(t.commandKind('end_break'), user.username) : t.breakEnded(user.username))
        } catch (e) {
          notify.error(e instanceof ApiError && e.status === 409 ? t.breakNotRunning : t.commandNotSent(errorMessage(e)))
        }
        commandSent()
      })()
    },
    grant: (user, minutes) => {
      if (!window.confirm(t.confirmGrant(minutes, user.username))) return
      void (async () => {
        try {
          await api.grantMinutes(user.userId, minutes)
          notify.ok(t.grantSaved(minutes, user.username))
        } catch (e) {
          notify.error(errorMessage(e))
        }
        void loadDashboard()
      })()
    },
  }

  function lock(user: DeviceUser, seconds: number, message: string) {
    setDialog(null)
    void send(
      () => serverApi.sendCommand(deviceId, { kind: 'lock', userId: user.userId, seconds, ...(message ? { message } : {}) }),
      t.commandQueued(t.commandKind('lock'), user.username),
    )
  }

  function choosePreset(next: Exclude<DatePreset, 'custom'>) {
    setPreset(next)
    setQuery((q) => ({ ...q, ...presetQuery(next) }))
  }

  const closeDialog = useCallback(() => setDialog(null), [])

  return (
    <>
      <PageSection id="uebersicht">
        <section className="card device-head" aria-labelledby="device-title">
          <div className="min-w-0">
            <h2 id="device-title">{t.deviceSectionTitle(label)}</h2>
            <div className="meta">
              <span>{t.deviceLastContact(device.lastContact ? formatDateTime(device.lastContact) : t.neverContact)}</span>
              {device.revisionBehind ? (
                <span className="badge badge-pending">{t.revisionBehind}</span>
              ) : (
                device.confirmed && <span className="badge badge-approved">{t.deviceCurrent}</span>
              )}
            </div>
          </div>
          {picker}
        </section>
        <DeviceUsersCard users={device.users} actions={actions} />
        <CommandsCard deviceId={deviceId} version={commandsVersion} />
      </PageSection>
      <PageSection id="zeiten">
        <UsersCard users={data?.managedUsers ?? null} onManage={(userId, username) => setDialog({ kind: 'schedule', userId, username })} />
        <BreaksCard tick={tick} />
      </PageSection>
      <PageSection id="apps">
        <CategoriesPanel
          categories={categories}
          rules={rules}
          loadError={categoriesError}
          reload={loadCategories}
          reloadDashboard={() => void loadDashboard()}
        />
        <BlockedStartsPanel tick={tick} />
      </PageSection>
      <PageSection id="nutzung">
        <UsageCard deviceId={deviceId} />
        <ActivityPanel
          data={data}
          query={query}
          preset={preset}
          onUser={(user) => setQuery((q) => ({ ...q, user }))}
          onPreset={choosePreset}
          onDate={(date) => {
            setPreset('custom')
            setQuery((q) => ({ ...q, date, range: 'day' }))
          }}
          rules={rules}
          reloadCategories={loadCategories}
          reloadDashboard={() => void loadDashboard()}
        />
      </PageSection>

      {dialog?.kind === 'lock' && (
        <ServerLockDialog
          username={dialog.user.username}
          onClose={closeDialog}
          onConfirm={(seconds, message) => lock(dialog.user, seconds, message)}
        />
      )}
      {dialog?.kind === 'schedule' && (
        <ScheduleDialog userId={dialog.userId} username={dialog.username} onClose={closeDialog} onSaved={() => void loadDashboard()} />
      )}
    </>
  )
}
