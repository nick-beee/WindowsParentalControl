import type { ReactNode } from 'react'
import type { Device } from '../api/types'
import { formatDateTime } from '../format'
import { t } from '../i18n'

/**
 * The head of each page of one PC on the Policy Server (ADR 0018): the name, the last contact, the revision state and
 * the device picker. So the parent sees on each page which PC the page changes.
 */
export function DeviceBar({ device, label, picker }: { device: Device; label: string; picker?: ReactNode }) {
  return (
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
  )
}
