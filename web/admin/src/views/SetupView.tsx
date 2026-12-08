import { Lock } from 'lucide-react'
import { t } from '../i18n'

/** Before the setup of the admin sign-in (#21): only a text, no form, no data. */
export function SetupView() {
  return (
    <main className="center-page">
      <div className="auth-card">
        <span className="auth-mark">
          <Lock aria-hidden="true" />
        </span>
        <h1>{t.setupTitle}</h1>
        <p>{t.setupText}</p>
        <p className="small">{t.setupHint}</p>
      </div>
    </main>
  )
}
