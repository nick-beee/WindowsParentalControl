import { AppWindow, ChartColumn, Clock, LayoutDashboard, LogOut, Monitor, RefreshCw, Send, Settings } from 'lucide-react'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { ADMIN_PAGE, api, createApi, deviceBase } from '../api/client'
import { ApiProvider } from '../api/context'
import { serverApi } from '../api/server'
import type { Device } from '../api/types'
import { AppShell, PageSection, type NavItem } from '../components/AppShell'
import { NoticeProvider, errorMessage, useNotify } from '../components/notices'
import { SettingsDialog } from '../dialogs/SettingsDialog'
import { t } from '../i18n'
import { DevicesCard } from '../server/DevicesCard'
import { deviceLabel } from '../server/deviceLabel'
import { DeviceView } from '../server/DeviceView'
import { PairingDialog } from '../server/PairingDialog'
import { TelegramCard } from '../server/TelegramCard'

/** The device list reloads every 30 seconds (the last contact and the revisions). */
export const DEVICE_LIST_REFRESH_MS = 30_000

interface Props {
  version: string
  /** Called after the logout. Default: reload /admin, so the server serves the login view. */
  onSignedOut?: () => void
}

/**
 * The signed-in page of the Policy Server (central-policy-server design D16; spec "German web admin on the server"):
 * the device list with "PC hinzufügen" and "PC entfernen", the device picker, and the cards of the selected PC. The
 * frame (AppShell, ADR 0018) has a link for each part of the page.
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
  const [devices, setDevices] = useState<Device[] | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [chosenId, setChosenId] = useState<string | null>(null)
  const [pairing, setPairing] = useState(false)
  const [settings, setSettings] = useState(false)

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

  const closeSettings = useCallback(() => setSettings(false), [])

  // The parts of the selected PC exist only with a PC.
  // Without a PC (none paired yet) the page starts with the device list.
  const showOverview = selected !== null || (devices?.length ?? 0) > 0
  const nav: NavItem[] = [
    ...(showOverview ? [{ id: 'uebersicht', label: t.navOverview, icon: LayoutDashboard }] : []),
    ...(selected
      ? [
          { id: 'zeiten', label: t.navTimes, icon: Clock },
          { id: 'apps', label: t.navApps, icon: AppWindow },
          { id: 'nutzung', label: t.navUsage, icon: ChartColumn },
        ]
      : []),
    { id: 'pcs', label: t.navPcs, icon: Monitor },
    { id: 'telegram', label: t.navTelegram, icon: Send },
  ]

  const picker = active.length > 0 && (
    <div className="stack-tight">
      <label className="field" htmlFor="device-picker">
        {t.devicePickerLabel}
      </label>
      <select id="device-picker" value={selectedId ?? ''} onChange={(e) => setChosenId(e.target.value)}>
        {active.map((d) => (
          <option key={d.deviceId} value={d.deviceId}>
            {labelOf(d)}
          </option>
        ))}
      </select>
    </div>
  )

  return (
    <AppShell
      subtitle={t.shellServer}
      version={version}
      nav={nav}
      navActions={
        selected && (
          <button type="button" className="nav-link" onClick={() => setSettings(true)}>
            <Settings aria-hidden="true" />
            {t.settings}
          </button>
        )
      }
      actions={
        <>
          <button type="button" className="btn btn-icon" aria-label={t.refresh} title={t.refresh} onClick={() => void loadDevices()}>
            <RefreshCw aria-hidden="true" />
          </button>
          <button type="button" className="btn btn-secondary btn-sm" onClick={() => void logout()}>
            <LogOut aria-hidden="true" />
            <span className="max-sm:sr-only">{t.logout}</span>
          </button>
        </>
      }
    >
      {selected && deviceClient ? (
        // A new key for each device: the cards start again and drop the answers for the previous device.
        <ApiProvider key={selected.deviceId} value={deviceClient} host="server">
          <DeviceView device={selected} label={labelOf(selected)} picker={picker} />
          {settings && <SettingsDialog onClose={closeSettings} />}
        </ApiProvider>
      ) : (
        showOverview && (
          <PageSection id="uebersicht">
            <div className="card empty">{t.noDeviceSelected}</div>
          </PageSection>
        )
      )}

      <PageSection id="pcs">
        <DevicesCard
          devices={devices}
          loadError={loadError}
          selectedId={selectedId}
          onSelect={setChosenId}
          onRemove={(d) => void remove(d)}
          onAdd={() => setPairing(true)}
        />
      </PageSection>
      <PageSection id="telegram">
        <TelegramCard />
      </PageSection>

      {pairing && <PairingDialog onClose={closePairing} />}
    </AppShell>
  )
}
