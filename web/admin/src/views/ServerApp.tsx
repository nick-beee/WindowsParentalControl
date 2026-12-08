import { AppWindow, ChartColumn, Clock, LayoutDashboard, LogOut, Monitor, RefreshCw, Send, Settings } from 'lucide-react'
import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react'
import { ADMIN_PAGE, api, createApi, deviceBase } from '../api/client'
import { ApiProvider } from '../api/context'
import { serverApi } from '../api/server'
import type { Device } from '../api/types'
import { AppShell, Page, type NavItem } from '../components/AppShell'
import { NoticeProvider, errorMessage, useNotify } from '../components/notices'
import { t } from '../i18n'
import { routeHref, useHashRoute } from '../router'
import { confirmLeave } from '../save/guard'
import { CommandsCard } from '../server/CommandsCard'
import { DeviceBar } from '../server/DeviceBar'
import { DevicesCard } from '../server/DevicesCard'
import { DeviceUsersCard } from '../server/DeviceUsersCard'
import { deviceLabel } from '../server/deviceLabel'
import { PairingDialog } from '../server/PairingDialog'
import { ServerOverview } from '../server/ServerOverview'
import { TelegramCard } from '../server/TelegramCard'
import { UsageCard } from '../server/UsageCard'
import { useDeviceCommands } from '../server/useDeviceCommands'
import { AppsPage, TimesPage, UsagePage, initialUsageFilter, type UsageFilter } from './pages'
import { SettingsPanel } from './SettingsPanel'

/** The device list reloads every 30 seconds (the last contact and the revisions). */
export const DEVICE_LIST_REFRESH_MS = 30_000

/** The pages of the server (ADR 0018), in the order of the sidebar. */
export const SERVER_ROUTES = ['uebersicht', 'zeiten', 'apps', 'nutzung', 'pcs', 'telegram', 'einstellungen'] as const
export type ServerRoute = (typeof SERVER_ROUTES)[number]

/** The selected PC stays for the next visit of the parent (a convenience of the browser only). */
const DEVICE_KEY = 'pc-admin-device'

function storedDevice(): string | null {
  try {
    return window.localStorage.getItem(DEVICE_KEY)
  } catch {
    return null
  }
}

function storeDevice(deviceId: string): void {
  try {
    window.localStorage.setItem(DEVICE_KEY, deviceId)
  } catch {
    // Without storage the selection is lost at a reload.
  }
}

interface Props {
  version: string
  /** Called after the logout. Default: reload /admin, so the server serves the login view. */
  onSignedOut?: () => void
}

/**
 * The signed-in page of the Policy Server (central-policy-server design D16; spec "German web admin on the server").
 * The frame (AppShell, ADR 0018) has one page for each item of the sidebar: the overview of all PCs, the pages of the
 * selected PC (times, apps, usage, settings), the device list with "PC hinzufügen" and "PC entfernen", and Telegram.
 * Only the page of the route loads and refreshes its data; the device list of the frame reloads every 30 seconds,
 * because the picker, the sidebar and the overview need it.
 */
export function ServerApp({ version, onSignedOut = () => window.location.assign(ADMIN_PAGE) }: Props) {
  return (
    <NoticeProvider>
      <ServerPage version={version} onSignedOut={onSignedOut} />
    </NoticeProvider>
  )
}

function ServerPage({ version, onSignedOut }: { version: string; onSignedOut: () => void }) {
  const notify = useNotify()
  const route = useHashRoute(SERVER_ROUTES, 'uebersicht')
  const [devices, setDevices] = useState<Device[] | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [chosenId, setChosenId] = useState<string | null>(storedDevice)
  const [pairing, setPairing] = useState(false)
  const [refresh, setRefresh] = useState(0)
  const [usageFilter, setUsageFilter] = useState<UsageFilter>(initialUsageFilter)

  const loadDevices = useCallback(async () => {
    try {
      setDevices((await serverApi.listDevices()).devices)
      setLoadError(null)
    } catch (e) {
      setLoadError(errorMessage(e))
    }
  }, [])

  useEffect(() => {
    void loadDevices()
    const id = window.setInterval(() => void loadDevices(), DEVICE_LIST_REFRESH_MS)
    return () => window.clearInterval(id)
  }, [loadDevices])

  // A removed device gets no further policy (410), so the picker has only the devices that are not removed.
  const active = useMemo(() => (devices ?? []).filter((d) => !d.removed), [devices])
  const selected = active.find((d) => d.deviceId === chosenId) ?? active[0] ?? null
  const selectedId = selected?.deviceId ?? null
  const deviceClient = useMemo(() => (selectedId ? createApi(deviceBase(selectedId)) : null), [selectedId])

  const labelOf = (device: Device) => deviceLabel(device, devices ?? [])

  function choose(deviceId: string) {
    // Another PC starts the pages again, so a draft for the previous PC is lost: ask first.
    if (deviceId !== selectedId && !confirmLeave()) return
    setChosenId(deviceId)
    storeDevice(deviceId)
  }

  async function remove(device: Device) {
    if (!window.confirm(t.confirmRemoveDevice(labelOf(device)))) return
    try {
      await serverApi.removeDevice(device.deviceId)
      notify.ok(t.deviceRemoved(labelOf(device)))
    } catch (e) {
      notify.error(errorMessage(e))
    }
    void loadDevices()
  }

  async function logout() {
    if (!confirmLeave()) return
    try {
      await api.logout()
    } finally {
      onSignedOut()
    }
  }

  const closePairing = useCallback(() => {
    setPairing(false)
    void loadDevices()
  }, [loadDevices])

  // The pages of a PC are in the sidebar while the list loads (a reload of such a page keeps it) and with a PC.
  const showDevicePages = devices === null || selected !== null
  const nav: NavItem[] = [
    { id: 'uebersicht', label: t.navOverview, icon: LayoutDashboard },
    ...(showDevicePages
      ? [
          { id: 'zeiten', label: t.navTimes, icon: Clock },
          { id: 'apps', label: t.navApps, icon: AppWindow },
          { id: 'nutzung', label: t.navUsage, icon: ChartColumn },
        ]
      : []),
    { id: 'pcs', label: t.navPcs, icon: Monitor },
    { id: 'telegram', label: t.navTelegram, icon: Send },
    ...(showDevicePages ? [{ id: 'einstellungen', label: t.navSettings, icon: Settings }] : []),
  ]

  const picker = active.length > 0 && (
    <div className="stack-tight">
      <label className="field" htmlFor="device-picker">
        {t.devicePickerLabel}
      </label>
      <select id="device-picker" value={selectedId ?? ''} onChange={(e) => choose(e.target.value)}>
        {active.map((d) => (
          <option key={d.deviceId} value={d.deviceId}>
            {labelOf(d)}
          </option>
        ))}
      </select>
    </div>
  )

  /** A page of the selected PC: the head with the picker, then the cards of the page in the client of the device. */
  function devicePage(content: ReactNode) {
    if (devices === null) return <div className="card muted">{loadError ?? t.loading}</div>
    if (!selected || !deviceClient) {
      return (
        <div className="card empty">
          <p>{t.overviewNoDevices}</p>
          <a href={routeHref('pcs')}>{t.overviewDevicePage}</a>
        </div>
      )
    }
    return (
      // A new key for each device: the cards start again and drop the answers for the previous device.
      <ApiProvider key={selected.deviceId} value={deviceClient} host="server">
        <DeviceBar device={selected} label={labelOf(selected)} picker={picker} />
        {content}
      </ApiProvider>
    )
  }

  let content: ReactNode
  switch (route) {
    case 'zeiten':
      content = devicePage(<TimesPage refresh={refresh} />)
      break
    case 'apps':
      content = devicePage(<AppsPage refresh={refresh} />)
      break
    case 'nutzung':
      content = devicePage(
        <UsagePage filter={usageFilter} onFilter={setUsageFilter} refresh={refresh} before={selectedId && <UsageCard deviceId={selectedId} />} />,
      )
      break
    case 'einstellungen':
      content = devicePage(<SettingsPanel />)
      break
    case 'pcs':
      content = (
        <>
          <DevicesCard
            devices={devices}
            loadError={loadError}
            selectedId={selectedId}
            onSelect={choose}
            onRemove={(d) => void remove(d)}
            onAdd={() => setPairing(true)}
          />
          {selected && deviceClient && (
            <ApiProvider key={selected.deviceId} value={deviceClient} host="server">
              <DeviceCommandsSection device={selected} client={deviceClient} />
            </ApiProvider>
          )}
        </>
      )
      break
    case 'telegram':
      content = <TelegramCard />
      break
    default:
      content = <ServerOverview devices={devices} labelOf={labelOf} refresh={refresh} onAddDevice={() => setPairing(true)} />
  }

  return (
    <AppShell
      subtitle={t.shellServer}
      version={version}
      nav={nav}
      active={route}
      actions={
        <>
          <button
            type="button"
            className="btn btn-icon"
            aria-label={t.refresh}
            title={t.refresh}
            onClick={() => {
              void loadDevices()
              setRefresh((n) => n + 1)
            }}
          >
            <RefreshCw aria-hidden="true" />
          </button>
          <button type="button" className="btn btn-secondary btn-sm" onClick={() => void logout()}>
            <LogOut aria-hidden="true" />
            <span className="max-sm:sr-only">{t.logout}</span>
          </button>
        </>
      }
    >
      <Page>{content}</Page>
      {pairing && <PairingDialog onClose={closePairing} />}
    </AppShell>
  )
}

/** The users of the selected PC with the Server Commands, and the list of the commands (page "PCs"). */
function DeviceCommandsSection({ device, client }: { device: Device; client: ReturnType<typeof createApi> }) {
  const { actions, dialog, version } = useDeviceCommands(device.deviceId, client)
  return (
    <>
      <DeviceUsersCard users={device.users} actions={actions} />
      <CommandsCard deviceId={device.deviceId} version={version} />
      {dialog}
    </>
  )
}
