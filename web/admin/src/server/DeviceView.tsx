import { useCallback, useEffect, useState } from 'react'
import { ApiError } from '../api/client'
import { useApi } from '../api/context'
import { serverApi } from '../api/server'
import type { AppRule, Categories, Dashboard, DashboardQuery, Device, DeviceUser } from '../api/types'
import { errorMessage, useNotify } from '../components/notices'
import { ScheduleDialog } from '../dialogs/ScheduleDialog'
import { SettingsDialog } from '../dialogs/SettingsDialog'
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
  | { kind: 'settings' }
  | null

/**
 * The policy and the usage of one PC on the Policy Server (central-policy-server design D16). The cards of the PC
 * use the client of the device (`ApiProvider`), so they call `/api/admin/devices/{deviceId}/…` with the bodies of the
 * PC routes. The cards that need the live PC (sessions, capture, prompt, Grace Requests, update) are not here.
 */
export function DeviceView({ device, label }: { device: Device; label: string }) {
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
      <div className="row-between section-head">
        <h2>{t.deviceSectionTitle(label)}</h2>
        <button type="button" className="btn btn-secondary" onClick={() => setDialog({ kind: 'settings' })}>
          ⚙️ {t.settings}
        </button>
      </div>
      <DeviceUsersCard users={device.users} actions={actions} />
      <CommandsCard deviceId={deviceId} version={commandsVersion} />
      <UsersCard users={data?.managedUsers ?? null} onManage={(userId, username) => setDialog({ kind: 'schedule', userId, username })} />
      <BreaksCard tick={tick} />
      <CategoriesPanel
        categories={categories}
        rules={rules}
        loadError={categoriesError}
        reload={loadCategories}
        reloadDashboard={() => void loadDashboard()}
      />
      <BlockedStartsPanel tick={tick} />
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
      {dialog?.kind === 'settings' && <SettingsDialog onClose={closeDialog} />}
    </>
  )
}
