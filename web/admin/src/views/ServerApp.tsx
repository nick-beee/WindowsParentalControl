import { useCallback, useEffect, useMemo, useState } from 'react'
import { ADMIN_PAGE, api, createApi, deviceBase } from '../api/client'
import { ApiProvider } from '../api/context'
import { serverApi } from '../api/server'
import type { Device } from '../api/types'
import { NoticeProvider, errorMessage, useNotify } from '../components/notices'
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
 * the device list with "PC hinzufügen" and "PC entfernen", the device picker, and the cards of the selected PC.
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

  return (
    <div className="page">
      <header className="top">
        <div className="brand">
          <h1>🛡️ {t.serverHomeTitle}</h1>
          {version && <span className="badge badge-neutral">{version}</span>}
        </div>
        <nav className="actions">
          <button type="button" className="btn btn-primary" onClick={() => setPairing(true)}>
            ➕ {t.addPc}
          </button>
          <button type="button" className="btn btn-secondary" onClick={() => void loadDevices()}>
            🔄 {t.refresh}
          </button>
          <button type="button" className="btn btn-secondary" onClick={() => void logout()}>
            🚪 {t.logout}
          </button>
        </nav>
      </header>

      <main>
        <DevicesCard devices={devices} loadError={loadError} selectedId={selectedId} onSelect={setChosenId} onRemove={(d) => void remove(d)} />
        <TelegramCard />
        {active.length > 0 && (
          <div className="card section row">
            <label className="field" htmlFor="device-picker">
              {t.devicePickerLabel}
            </label>
            <select id="device-picker" className="input" value={selectedId ?? ''} onChange={(e) => setChosenId(e.target.value)}>
              {active.map((d) => (
                <option key={d.deviceId} value={d.deviceId}>
                  {labelOf(d)}
                </option>
              ))}
            </select>
          </div>
        )}
        {selected && deviceClient ? (
          // A new key for each device: the cards start again and drop the answers for the previous device.
          <ApiProvider key={selected.deviceId} value={deviceClient} host="server">
            <DeviceView device={selected} label={labelOf(selected)} />
          </ApiProvider>
        ) : (
          devices !== null && devices.length > 0 && <div className="empty">{t.noDeviceSelected}</div>
        )}
      </main>

      {pairing && <PairingDialog onClose={closePairing} />}
    </div>
  )
}
