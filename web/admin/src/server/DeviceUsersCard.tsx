import { Lock, LogOut, Play, Users } from 'lucide-react'
import type { DeviceUser } from '../api/types'
import { t } from '../i18n'

export interface UserActions {
  lock: (user: DeviceUser) => void
  signOut: (user: DeviceUser) => void
  endBreak: (user: DeviceUser) => void
  grant: (user: DeviceUser, minutes: number) => void
}

/**
 * The users of the selected PC with the Server Commands (design D18: lock, sign-out, end of a Break) and the Bonus
 * Grants (design D8). These replace the buttons of the live sessions of the PC, which the server does not have.
 */
export function DeviceUsersCard({ users, actions }: { users: DeviceUser[]; actions: UserActions }) {
  const active = users.filter((u) => !u.removed)
  return (
    <section className="card section" aria-labelledby="device-users-title">
      <h2 id="device-users-title"><Users aria-hidden="true" />{t.deviceUsersTitle}</h2>
      <p className="hint">{t.deviceUsersHint}</p>
      {active.length === 0 ? (
        <div className="empty">{t.deviceUsersEmpty}</div>
      ) : (
        <div className="table-responsive">
          <table className="table-stack">
            <thead>
              <tr>
                <th>{t.colUser}</th>
                <th>{t.colActions}</th>
              </tr>
            </thead>
            <tbody>
              {active.map((u) => (
                <tr key={u.userId}>
                  <td>
                    <strong>{u.username}</strong> {!u.isRestricted && <span className="badge badge-admin">{t.adminBadge}</span>}
                  </td>
                  <td className="actions-cell">
                    <div className="row">
                      <button
                        type="button"
                        className="btn btn-sm btn-warning"
                        aria-label={t.commandUserLabel(t.commandKind('lock'), u.username)}
                        onClick={() => actions.lock(u)}
                      >
                        <Lock aria-hidden="true" />{t.commandKind('lock')}
                      </button>
                      <button
                        type="button"
                        className="btn btn-sm btn-danger"
                        aria-label={t.commandUserLabel(t.commandKind('sign_out'), u.username)}
                        onClick={() => actions.signOut(u)}
                      >
                        <LogOut aria-hidden="true" />{t.commandKind('sign_out')}
                      </button>
                      {u.isRestricted && (
                        <>
                          <button
                            type="button"
                            className="btn btn-sm btn-secondary"
                            aria-label={t.commandUserLabel(t.commandKind('end_break'), u.username)}
                            onClick={() => actions.endBreak(u)}
                          >
                            <Play aria-hidden="true" />{t.commandKind('end_break')}
                          </button>
                          {[15, 30].map((minutes) => (
                            <button
                              key={minutes}
                              type="button"
                              className="btn btn-sm btn-success"
                              aria-label={t.grantUserLabel(minutes, u.username)}
                              onClick={() => actions.grant(u, minutes)}
                            >
                              {t.actionGrant(minutes)}
                            </button>
                          ))}
                        </>
                      )}
                    </div>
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
