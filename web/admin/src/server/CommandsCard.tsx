import { useCallback, useEffect, useState } from 'react'
import { serverApi } from '../api/server'
import type { ServerCommand } from '../api/types'
import { errorMessage } from '../components/notices'
import { formatDateTime } from '../format'
import { t } from '../i18n'

/** The list reloads every 2 seconds while a command waits or is delivered without a result. */
export const COMMAND_REFRESH_MS = 2000

/** True while the server can still give the command a new state. */
export function isOpenCommand(command: ServerCommand): boolean {
  return command.state === 'waiting' || command.state === 'delivered'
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

  const load = useCallback(async () => {
    try {
      const result = await serverApi.listCommands(deviceId)
      setCommands(result.commands)
      setLoadError(null)
    } catch (e) {
      setLoadError(errorMessage(e))
    }
  }, [deviceId])

  useEffect(() => {
    void load()
  }, [load, version])

  // The server sets "expired" when it reads the list, so the reload stops by itself after at most 2 minutes.
  const open = commands?.some(isOpenCommand) ?? false
  useEffect(() => {
    if (!open) return
    const id = window.setTimeout(() => void load(), COMMAND_REFRESH_MS)
    return () => window.clearTimeout(id)
  }, [open, commands, load])

  return (
    <section className="card section" aria-labelledby="commands-title">
      <div className="row-between">
        <h2 id="commands-title">📨 {t.commandsTitle}</h2>
        <button type="button" className="btn btn-sm btn-secondary" onClick={() => void load()}>
          🔄 {t.refresh}
        </button>
      </div>
      {loadError && <div className="banner banner-error">{t.commandsLoadFailed(loadError)}</div>}
      {commands === null ? (
        !loadError && <div className="muted">{t.loading}</div>
      ) : commands.length === 0 ? (
        <div className="empty">{t.commandsEmpty}</div>
      ) : (
        <div className="table-responsive">
          <table>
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
                  <td>{c.username}</td>
                  <td>{commandText(c)}</td>
                  <td>
                    <span className={badgeClass(c.state)}>{t.commandState(c.state)}</span>
                  </td>
                  <td>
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
