import { useState } from 'react'
import { LOCK_MESSAGE_MAX, LOCK_SECONDS } from '../api/server'
import { Modal } from '../components/Modal'
import { t } from '../i18n'

interface Props {
  username: string
  onConfirm: (seconds: number, message: string) => void
  onClose: () => void
}

/** True for a whole number of seconds from 5 to 60 (the server refuses another value with 400). */
export function isValidLockSeconds(value: number): boolean {
  return Number.isInteger(value) && value >= LOCK_SECONDS.min && value <= LOCK_SECONDS.max
}

/** The Server Command `lock` (design D18): a countdown of 5 to 60 seconds and an optional message for the child. */
export function ServerLockDialog({ username, onConfirm, onClose }: Props) {
  const [secondsText, setSecondsText] = useState<string>(String(LOCK_SECONDS.default))
  const [message, setMessage] = useState('')
  const seconds = Number(secondsText.trim())
  const valid = secondsText.trim() !== '' && isValidLockSeconds(seconds)

  return (
    <Modal
      title={`🔒 ${t.lockTitle}`}
      onClose={onClose}
      footer={
        <>
          <button type="button" className="btn btn-secondary" onClick={onClose}>
            {t.cancel}
          </button>
          <button type="button" className="btn btn-warning" disabled={!valid} onClick={() => onConfirm(seconds, message.trim())}>
            {t.lockConfirm}
          </button>
        </>
      }
    >
      <p className="modal-text">{t.serverLockText(username)}</p>
      <label className="field" htmlFor="server-lock-seconds">
        {t.lockSecondsLabel}
      </label>
      <input
        id="server-lock-seconds"
        className="input full"
        type="number"
        min={LOCK_SECONDS.min}
        max={LOCK_SECONDS.max}
        value={secondsText}
        onChange={(e) => setSecondsText(e.target.value)}
      />
      {!valid && <p className="warn-text">{t.lockSecondsInvalid}</p>}
      <label className="field" htmlFor="server-lock-message">
        {t.lockMessageLabel}
      </label>
      <textarea
        id="server-lock-message"
        className="full"
        rows={2}
        maxLength={LOCK_MESSAGE_MAX}
        value={message}
        onChange={(e) => setMessage(e.target.value)}
      />
    </Modal>
  )
}
