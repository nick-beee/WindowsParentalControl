import { useState } from 'react'
import { ADMIN_PAGE, api } from '../api/client'
import { t } from '../i18n'

interface Props {
  version: string
  /** Called after the logout. Default: reload /admin, so the server serves the login view. */
  onSignedOut?: () => void
}

/**
 * The signed-in page of the Policy Server. The device list and the policy cards for a selected device come with
 * task 10.1 of central-policy-server; until then the page shows only the state and the logout.
 */
export function ServerHomeView({ version, onSignedOut = () => window.location.assign(ADMIN_PAGE) }: Props) {
  const [busy, setBusy] = useState(false)

  async function logout() {
    setBusy(true)
    try {
      await api.logout()
    } finally {
      onSignedOut()
    }
  }

  return (
    <main className="center-page">
      <div className="auth-card">
        <h1 className="accent">🛡️ {t.serverHomeTitle}</h1>
        <p>{t.serverHomeText}</p>
        {version && <p className="small">{version}</p>}
        <button type="button" className="btn btn-secondary" onClick={() => void logout()} disabled={busy}>
          {t.logout}
        </button>
      </div>
    </main>
  )
}
