import { ShieldCheck } from 'lucide-react'
import { t } from '../i18n'

/**
 * The link to the Policy Server: only an http or https address. React does not block a "javascript:" address in an
 * href, so the page never links another scheme.
 */
export function serverLink(serverUrl: string): string | null {
  try {
    const url = new URL(serverUrl)
    return url.protocol === 'https:' || url.protocol === 'http:' ? url.href : null
  } catch {
    return null
  }
}

/**
 * The PC in Server Mode (central-policy-server design D12, spec "The local web admin is off in Server Mode"): only the
 * German text with the server address and a link to the server. The page has no login form, and each admin route of
 * the PC answers 403.
 */
export function ManagedView({ serverUrl }: { serverUrl: string }) {
  const link = serverLink(serverUrl)
  return (
    <main className="center-page">
      <div className="auth-card">
        <span className="auth-mark">
          <ShieldCheck aria-hidden="true" />
        </span>
        <h1>{t.managedTitle}</h1>
        <p>{serverUrl ? t.managedText(serverUrl) : t.managedTextNoAddress}</p>
        {link && (
          <p>
            <a className="btn btn-primary" href={link} rel="noopener noreferrer">
              {t.managedLink}
            </a>
          </p>
        )}
      </div>
    </main>
  )
}
