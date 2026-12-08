import { KeyRound } from 'lucide-react'
import { useState, type FormEvent } from 'react'
import { ADMIN_PAGE } from '../api/client'
import { completeSetup, startSetup, type SetupError, type SetupSecret } from '../api/serverSetup'
import { t } from '../i18n'

/** The texts when the answer has no message of the server. */
const MESSAGES: Record<SetupError, string> = {
  invalidToken: t.serverSetupTokenInvalid,
  invalidCode: t.loginInvalid,
  alreadySetUp: t.serverSetupAlreadyDone,
  restart: t.serverSetupRestart,
  network: t.networkError,
}

interface Props {
  /** Called after the setup signed the parent in. Default: reload /admin, so the server serves the app view. */
  onDone?: () => void
}

/**
 * The first setup of the sign-in on the Policy Server (spec "Admin setup with a one-time Setup Token"): first the
 * Setup Token from the container log, then the QR code of a new secret and a code from the authenticator app.
 */
export function ServerSetupView({ onDone = () => window.location.assign(ADMIN_PAGE) }: Props) {
  const [token, setToken] = useState('')
  const [pending, setPending] = useState<SetupSecret | null>(null)
  const [code, setCode] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  async function submitToken(e: FormEvent) {
    e.preventDefault()
    if (token.trim() === '') {
      setError(t.serverSetupTokenMissing)
      return
    }
    setBusy(true)
    setError(null)
    try {
      const result = await startSetup(token)
      if (result.ok) setPending(result.value)
      else setError(result.message ?? MESSAGES[result.error])
    } catch {
      setError(t.networkError)
    } finally {
      setBusy(false)
    }
  }

  async function submitCode(e: FormEvent) {
    e.preventDefault()
    if (!/^\d{6}$/.test(code)) {
      setError(t.loginFormat)
      return
    }
    setBusy(true)
    setError(null)
    try {
      const result = await completeSetup(token, code)
      if (result.ok) {
        onDone()
        return
      }
      setError(result.message ?? MESSAGES[result.error])
      setCode('')
      // A token that is no longer valid needs the first step again.
      if (result.error === 'invalidToken' || result.error === 'restart') setPending(null)
    } catch {
      setError(t.networkError)
    } finally {
      setBusy(false)
    }
  }

  const banner = error && (
    <div className="banner banner-error" role="alert">
      {error}
    </div>
  )

  if (!pending) {
    return (
      <main className="center-page">
        <form className="auth-card" onSubmit={submitToken} noValidate>
          <span className="auth-mark">
            <KeyRound aria-hidden="true" />
          </span>
          <h1>{t.serverSetupTitle}</h1>
          <p>{t.serverSetupTokenText}</p>
          {banner}
          <label className="field" htmlFor="setup-token">
            {t.serverSetupTokenLabel}
          </label>
          <input
            id="setup-token"
            className="code-input setup-token-input"
            autoComplete="off"
            spellCheck={false}
            autoFocus
            value={token}
            onChange={(e) => setToken(e.target.value)}
          />
          <button type="submit" className="btn btn-primary" disabled={busy}>
            {busy ? t.loginBusy : t.serverSetupNext}
          </button>
        </form>
      </main>
    )
  }

  return (
    <main className="center-page">
      <form className="auth-card" onSubmit={submitCode} noValidate>
        <span className="auth-mark">
          <KeyRound aria-hidden="true" />
        </span>
        <h1>{t.serverSetupTitle}</h1>
        <p>{t.serverSetupScanText}</p>
        {pending.qrCode && <img className="setup-qr" src={pending.qrCode} alt={t.serverSetupQrAlt} />}
        <p className="small">{t.serverSetupSecretLabel}</p>
        <code className="setup-secret">{pending.secret}</code>
        {banner}
        <label className="field" htmlFor="setup-code">
          {t.loginCodeLabel}
        </label>
        <input
          id="setup-code"
          className="code-input"
          inputMode="numeric"
          autoComplete="one-time-code"
          maxLength={6}
          placeholder="000000"
          autoFocus
          value={code}
          onChange={(e) => setCode(e.target.value.replace(/\D/g, ''))}
        />
        <button type="submit" className="btn btn-primary" disabled={busy}>
          {busy ? t.loginBusy : t.serverSetupFinish}
        </button>
      </form>
    </main>
  )
}
