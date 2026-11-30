import { useCallback, useEffect, useRef, useState } from 'react'
import { serverApi } from '../api/server'
import type { PairingCodeInfo } from '../api/types'
import { Modal } from '../components/Modal'
import { errorMessage } from '../components/notices'
import { formatCountdown } from '../format'
import { t } from '../i18n'

/** The countdown of the code updates each second. */
export const PAIRING_TICK_MS = 1000

/**
 * "PC hinzufügen" (design D7, step 1; spec "One-time Pairing Codes"): a new Pairing Code with its expiry, the server
 * address and the two fingerprints in the 4×8 format of the Admin app, with the steps for the parent.
 */
export function PairingDialog({ onClose }: { onClose: () => void }) {
  const [info, setInfo] = useState<PairingCodeInfo | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [now, setNow] = useState(() => Date.now())
  const started = useRef(false)

  const create = useCallback(async () => {
    setBusy(true)
    setError(null)
    try {
      setInfo(await serverApi.createPairingCode())
      setNow(Date.now())
    } catch (e) {
      setInfo(null)
      setError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }, [])

  // One code when the dialog opens. The ref stops a second code when React runs the effect two times (StrictMode).
  useEffect(() => {
    if (started.current) return
    started.current = true
    void create()
  }, [create])

  useEffect(() => {
    const id = window.setInterval(() => setNow(Date.now()), PAIRING_TICK_MS)
    return () => window.clearInterval(id)
  }, [])

  const remaining = info ? Date.parse(info.expiresAt) - now : 0
  const expired = info !== null && remaining <= 0

  return (
    <Modal
      title={`➕ ${t.pairingTitle}`}
      onClose={onClose}
      size="wide"
      footer={
        <>
          {(expired || error) && (
            <button type="button" className="btn btn-primary" disabled={busy} onClick={() => void create()}>
              {t.pairingNewCode}
            </button>
          )}
          <button type="button" className="btn btn-secondary" onClick={onClose}>
            {t.close}
          </button>
        </>
      }
    >
      {error && <div className="banner banner-error">{t.pairingFailed(error)}</div>}
      {!info && !error && <p className="muted">{t.pairingCreating}</p>}
      {info && (
        <div className="stack">
          <div>
            <div className="field">{t.pairingCodeLabel}</div>
            <code className="pairing-code" aria-label={t.pairingCodeLabel}>
              {info.code}
            </code>
            <p className={expired ? 'warn-text' : 'muted'} role="status">
              {expired ? t.pairingExpired : t.pairingExpiresIn(formatCountdown(remaining))}
            </p>
          </div>
          <div>
            <div className="field">{t.pairingServerUrl}</div>
            <code aria-label={t.pairingServerUrl}>{info.serverUrl}</code>
          </div>
          <div>
            <div className="field">{t.pairingSigningKey}</div>
            <code className="fingerprint" aria-label={t.pairingSigningKey}>
              {info.signingKeyFingerprint}
            </code>
          </div>
          <div>
            <div className="field">{t.pairingTls}</div>
            <code className="fingerprint" aria-label={t.pairingTls}>
              {info.tlsFingerprint}
            </code>
          </div>
          <ol className="steps">
            {t.pairingSteps.map((step) => (
              <li key={step}>{step}</li>
            ))}
          </ol>
          <p className="hint">{t.pairingAfter}</p>
        </div>
      )}
    </Modal>
  )
}
