import { RefreshCw, SendHorizontal } from 'lucide-react'
import { useCallback, useEffect, useId, useState } from 'react'
import { serverApi } from '../api/server'
import type { ServerCommand } from '../api/types'
import { errorMessage } from '../components/notices'
import { formatDateTime } from '../format'
import { t } from '../i18n'

/** The list reloads every 2 seconds while a command waits or is delivered without a result. */
export const COMMAND_REFRESH_MS = 2000

/**
 * The time after the expiry of a command during which the list still reloads. One read after the expiry gets the
 * state "expired" from the server; the margin also covers a small difference between the clocks.
 */
export const COMMAND_EXPIRY_MARGIN_MS = 10_000

/**
 * True while the server can still give the command a new state: it waits or is delivered without a result, and its
 * expiry (plus the margin) is not past in the clock of the browser. A command without a valid expiry is not open.
 */
export function isOpenCommand(command: ServerCommand, now: number = Date.now()): boolean {
  if (command.state !== 'waiting' && command.state !== 'delivered') return false
  const notAfter = Date.parse(command.notAfter)
  return Number.isFinite(notAfter) && notAfter + COMMAND_EXPIRY_MARGIN_MS > now
}

function badgeClass(state: string): string {
  switch (state) {
    case 'done':
      return 'badge badge-approved'
    case 'failed':
    case 'expired':
      return 'badge badge-declined'
    case 'delivered':
      return 'badge badge-admin'
    default:
      return 'badge badge-pending'
  }
}

/** The text of the command, with the countdown of a lock (`parameters.lockSeconds`, ServerCommandParameters). */
function commandText(command: ServerCommand): string {
  const parameters = command.parameters
  if (command.kind === 'lock' && parameters && typeof parameters === 'object' && 'lockSeconds' in parameters) {
    const seconds = (parameters as { lockSeconds: unknown }).lockSeconds
    if (typeof seconds === 'number') return t.commandLockSeconds(seconds)
  }
  return t.commandKind(command.kind)
}

/**
 * The Server Commands of the selected PC with their states (spec "Server Commands from the web admin"): waiting,
 * delivered, done, failed or expired, and the result of the PC. `version` changes after each new command.
 */
export function CommandsCard({ deviceId, version }: { deviceId: string; version: number }) {
  const [commands, setCommands] = useState<ServerCommand[] | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  // Counts the finished loads (also a failed one), so the next reload starts after each load.
  const [loads, setLoads] = useState(0)
  // The overview of the server shows one list for each PC: each needs its own id.
  const titleId = useId()

  const load = useCallback(async () => {
    try {
      const result = await serverApi.listCommands(deviceId)
      setCommands(result.commands)
      setLoadError(null)
    } catch (e) {
      setLoadError(errorMessage(e))
    } finally {
      setLoads((n) => n + 1)
    }
  }, [deviceId])

  useEffect(() => {
    void load()
  }, [load, version])

  // The reload runs while a command is open. It stops when each command has a final state, and at the latest a short
  // time after the expiry of the last open command (2 minutes after its send): the server then shows it as expired,
  // also a delivered command without a result. A failed load does not stop it; the next try comes after the same time.
  useEffect(() => {
    if (!(commands?.some((c) => isOpenCommand(c)) ?? false)) return
    const id = window.setTimeout(() => void load(), COMMAND_REFRESH_MS)
    return () => window.clearTimeout(id)
  }, [commands, loads, load])

  return (
    <section className="card section" aria-labelledby={titleId}>
      <div className="row-between">
        <h2 id={titleId}><SendHorizontal aria-hidden="true" />{t.commandsTitle}</h2>
        <button type="button" className="btn btn-sm btn-secondary" onClick={() => void load()}>
          <RefreshCw aria-hidden="true" />{t.refresh}
        </button>
      </div>
      {loadError && <div className="banner banner-error">{t.commandsLoadFailed(loadError)}</div>}
      {commands === null ? (
        !loadError && <div className="muted">{t.loading}</div>
      ) : commands.length === 0 ? (
        <div className="empty">{t.commandsEmpty}</div>
      ) : (
        <div className="table-responsive">
          <table className="table-stack">
            <thead>
              <tr>
                <th>{t.colTime}</th>
                <th>{t.colUser}</th>
                <th>{t.colCommand}</th>
                <th>{t.colCommandState}</th>
                <th>{t.colResult}</th>
              </tr>
            </thead>
            <tbody>
              {commands.map((c) => (
                <tr key={c.commandId}>
                  <td>{formatDateTime(c.createdAt)}</td>
                  <td data-label={t.colUser}>{c.username}</td>
                  <td data-label={t.colCommand}>{commandText(c)}</td>
                  <td data-label={t.colCommandState}>
                    <span className={badgeClass(c.state)}>{t.commandState(c.state)}</span>
                  </td>
                  <td data-label={t.colResult}>
                    {c.result ? t.commandResult(c.result) : <span className="muted">{t.dash}</span>}
                    {c.resultDetail && (
                      <>
                        <br />
                        <small>{c.resultDetail}</small>
                      </>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}
