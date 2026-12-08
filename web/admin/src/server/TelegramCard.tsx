import { RefreshCw, Send } from 'lucide-react'
import { useCallback, useEffect, useState } from 'react'
import { telegramApi } from '../api/server'
import type { TelegramBindingCode, TelegramState } from '../api/types'
import { errorMessage, useNotify } from '../components/notices'
import { formatDateTime } from '../format'
import { t } from '../i18n'

/** The state of the bot reloads every 30 seconds (the 409 of a second poller, a new binding). */
export const TELEGRAM_REFRESH_MS = 30_000

/**
 * The Telegram card of the Policy Server (server-telegram design D2, D3, D11; task 7.2): the token (write-only), the
 * bot name, the status and the last error, the Chat Binding Code with the deep link, the bound chat, the test message
 * and the open offer of a PC. Only the server page shows it. Each text from Telegram or a PC is rendered as text.
 */
export function TelegramCard() {
  const notify = useNotify()
  const [state, setState] = useState<TelegramState | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [token, setToken] = useState('')
  const [code, setCode] = useState<TelegramBindingCode | null>(null)
  const [busy, setBusy] = useState(false)

  const load = useCallback(async () => {
    try {
      setState(await telegramApi.get())
      setLoadError(null)
    } catch (e) {
      setLoadError(errorMessage(e))
    }
  }, [])

  useEffect(() => {
    void load()
    const id = window.setInterval(() => void load(), TELEGRAM_REFRESH_MS)
    return () => window.clearInterval(id)
  }, [load])

  async function run(action: () => Promise<TelegramState | undefined>, done?: string) {
    setBusy(true)
    try {
      const next = await action()
      if (next) setState(next)
      if (done) notify.ok(done)
    } catch (e) {
      notify.error(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  async function saveToken() {
    await run(async () => {
      const next = await telegramApi.setToken(token.trim())
      setToken('')
      return next
    }, t.telegramTokenSaved)
  }

  async function newCode() {
    setBusy(true)
    try {
      setCode(await telegramApi.createBindingCode())
    } catch (e) {
      notify.error(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  const offer = state?.pendingOffer ?? null

  return (
    <section className="card section" aria-labelledby="telegram-title">
      <div className="row-between">
        <h2 id="telegram-title"><Send aria-hidden="true" />{t.telegramTitle}</h2>
        <button type="button" className="btn btn-sm btn-secondary" onClick={() => void load()}>
          <RefreshCw aria-hidden="true" />{t.refresh}
        </button>
      </div>
      <p className="hint">{t.telegramHint}</p>
      {loadError && <div className="banner banner-error">{t.telegramLoadFailed(loadError)}</div>}
      {state === null ? (
        !loadError && <div className="muted">{t.loading}</div>
      ) : (
        <div className="stack">
          {offer && (
            <div className="banner banner-warn" role="group" aria-label={t.telegramOfferTitle}>
              <strong>{t.telegramOfferTitle}</strong>
              <p>{t.telegramOffer(offer.deviceName, offer.botUsername, formatDateTime(offer.expiresAt))}</p>
              <div className="row">
                <button type="button" className="btn btn-sm btn-primary" disabled={busy}
                  onClick={() => void run(telegramApi.acceptOffer, t.telegramOfferAccepted)}>
                  {t.telegramAcceptOffer}
                </button>
                <button type="button" className="btn btn-sm btn-secondary" disabled={busy}
                  onClick={() => void run(telegramApi.rejectOffer, t.telegramOfferRejected)}>
                  {t.telegramRejectOffer}
                </button>
              </div>
            </div>
          )}

          {state.configured && state.botUsername ? (
            <div className="row-between">
              <strong>{t.telegramBot(state.botUsername)}</strong>
              <button type="button" className="btn btn-sm btn-danger" disabled={busy}
                onClick={() => {
                  if (window.confirm(t.telegramConfirmRemove)) void run(telegramApi.removeToken, t.telegramTokenRemoved)
                }}>
                {t.telegramRemoveToken}
              </button>
            </div>
          ) : (
            <div className="muted">{t.telegramNoBot}</div>
          )}
          {state.lastError && (
            <div className="banner banner-error">
              {t.telegramLastError(state.lastError)}
              {state.lastErrorAt && <small> ({formatDateTime(state.lastErrorAt)})</small>}
            </div>
          )}
          {state.configured && !state.lastError && state.lastOkAt && (
            <small className="muted">{t.telegramLastOk(formatDateTime(state.lastOkAt))}</small>
          )}

          <form
            className="row"
            onSubmit={(e) => {
              e.preventDefault()
              if (token.trim()) void saveToken()
            }}
          >
            <label className="field" htmlFor="telegram-token">
              {t.telegramTokenLabel}
            </label>
            {/* The token is write-only: the field never shows the saved token, and the browser does not keep it. */}
            <input id="telegram-token" className="input" type="password" autoComplete="off" value={token}
              onChange={(e) => setToken(e.target.value)} />
            <button type="submit" className="btn btn-primary" disabled={busy || !token.trim()}>
              {state.configured ? t.telegramReplaceToken : t.telegramSaveToken}
            </button>
          </form>
          <small className="muted">{t.telegramTokenHint}</small>

          {state.configured && (
            <div className="stack-tight">
              <div className="row-between">
                <span>{state.chatBound ? t.telegramChatBound(state.chatTitle || t.telegramChatUnknownTitle) : t.telegramChatNone}</span>
                <div className="row">
                  <button type="button" className="btn btn-sm btn-primary" disabled={busy} onClick={() => void newCode()}>
                    {t.telegramNewCode}
                  </button>
                  {state.chatBound && (
                    <>
                      <button type="button" className="btn btn-sm btn-secondary" disabled={busy}
                        onClick={() => void run(async () => {
                          await telegramApi.sendTest()
                          return undefined
                        }, t.telegramTestSent)}>
                        {t.telegramTest}
                      </button>
                      <button type="button" className="btn btn-sm btn-danger" disabled={busy}
                        onClick={() => {
                          if (window.confirm(t.telegramConfirmUnbind)) void run(telegramApi.unbindChat, t.telegramUnbound)
                        }}>
                        {t.telegramUnbind}
                      </button>
                    </>
                  )}
                </div>
              </div>
              {code && (
                <div className="banner" role="group" aria-label={t.telegramNewCode}>
                  <p>{t.telegramCodeSteps}</p>
                  <code className="code-big">{code.command}</code>
                  {code.deepLink?.startsWith('https://t.me/') && (
                    <p>
                      <a href={code.deepLink} target="_blank" rel="noopener noreferrer">
                        {t.telegramOpenLink}
                      </a>
                    </p>
                  )}
                </div>
              )}
            </div>
          )}
        </div>
      )}
    </section>
  )
}
