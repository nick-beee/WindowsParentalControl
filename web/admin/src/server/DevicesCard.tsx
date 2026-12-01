import type { Device } from '../api/types'
import { formatDateTime } from '../format'
import { t } from '../i18n'
import { deviceLabel } from './deviceLabel'

interface Props {
  devices: Device[] | null
  loadError: string | null
  selectedId: string | null
  onSelect: (deviceId: string) => void
  onRemove: (device: Device) => void
}

/** The state of one device: removed, not confirmed, behind its newest revision, or current. */
function DeviceState({ device }: { device: Device }) {
  if (device.removed) return <span className="badge badge-declined">{t.deviceRemovedBadge}</span>
  return (
      <div className="stack-tight">
        {!device.confirmed && (
          <span className="badge badge-pending" title={t.deviceUnconfirmedHint}>
            {t.deviceUnconfirmedBadge}
          </span>
        )}
        {device.revisionBehind && <span className="badge badge-pending">⚠️ {t.revisionBehind}</span>}
        {device.timeZoneWarning && <small className="warn-text">⚠️ {device.timeZoneWarning}</small>}
        {device.categoryBreaksWarning && <small className="warn-text">⚠️ {device.categoryBreaksWarning}</small>}
        {device.confirmed && !device.revisionBehind && <span className="badge badge-approved">{t.deviceCurrent}</span>}
      </div>
    )
  }

  /**
   * The device list of the Policy Server (spec "Device list"): the name, the last contact, the applied and the newest
   * revision, the warnings, and the removal. The names come from the PCs: React renders them as text.
   */
  export function DevicesCard({ devices, loadError, selectedId, onSelect, onRemove }: Props) {
    return (
      <section className="card section" aria-labelledby="devices-title">
        <h2 id="devices-title">🖥️ {t.devicesTitle}</h2>
        <p className="hint">{t.devicesHint}</p>
        {loadError && <div className="banner banner-error">{t.devicesLoadFailed(loadError)}</div>}
        {devices === null ? (
          !loadError && <div className="muted">{t.loading}</div>
        ) : devices.length === 0 ? (
          <div className="empty">{t.devicesEmpty}</div>
        ) : (
          <div className="table-responsive">
            <table>
              <thead>
                <tr>
                  <th>{t.colPc}</th>
                  <th>{t.colLastContact}</th>
                  <th>{t.colRevision}</th>
                  <th>{t.colDeviceState}</th>
                  <th>{t.colAction}</th>
                </tr>
              </thead>
              <tbody>
                {devices.map((d) => {
                  // Two PCs with the same name get a part of the Device ID.
                  const label = deviceLabel(d, devices)
                  return (
                  <tr key={d.deviceId}>
                    <td>
                      <strong>{label}</strong>{' '}
                      {d.deviceId === selectedId && <span className="badge badge-admin">{t.selectedBadge}</span>}
                    </td>
                    <td>{d.lastContact ? formatDateTime(d.lastContact) : <span className="muted">{t.neverContact}</span>}</td>
                    <td>{t.revisionText(d.appliedRevision, d.newestRevision)}</td>
                    <td>
                      <DeviceState device={d} />
                    </td>
                    <td className="actions-cell">
                      {!d.removed && (
                        <div className="row">
                          {d.deviceId !== selectedId && (
                            <button type="button" className="btn btn-sm btn-primary" aria-label={`${t.selectDevice}: ${label}`} onClick={() => onSelect(d.deviceId)}>
                              {t.selectDevice}
                            </button>
                          )}
                          <button type="button" className="btn btn-sm btn-danger" aria-label={`${t.removeDevice}: ${label}`} onClick={() => onRemove(d)}>
                            🗑️ {t.removeDevice}
                          </button>
                        </div>
                      )}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}
