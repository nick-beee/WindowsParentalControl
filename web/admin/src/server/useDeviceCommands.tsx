import { useCallback, useState, type ReactNode } from 'react'
import { ApiError, type Api } from '../api/client'
import { serverApi } from '../api/server'
import type { DeviceUser } from '../api/types'
import { errorMessage, useNotify } from '../components/notices'
import { t } from '../i18n'
import type { UserActions } from './DeviceUsersCard'
import { ServerLockDialog } from './ServerLockDialog'

/**
 * The Server Commands (design D18: lock, sign-out, end of a Break) and the Bonus Grants (design D8) of one PC, for the
 * tiles of the page "Übersicht" and the user list of the page "PCs". `client` is the client of the device. `version`
 * changes after each command, so the command list reloads; `onChanged` runs after each action.
 */
export function useDeviceCommands(deviceId: string, client: Api, onChanged: () => void = () => {}) {
  const notify = useNotify()
  const [lockUser, setLockUser] = useState<DeviceUser | null>(null)
  const [version, setVersion] = useState(0)

  const commandSent = useCallback(() => {
    setVersion((n) => n + 1)
    onChanged()
  }, [onChanged])

  async function send(action: () => Promise<unknown>, success: string) {
    try {
      await action()
      notify.ok(success)
    } catch (e) {
      notify.error(t.commandNotSent(errorMessage(e)))
    }
    commandSent()
  }

  const actions: UserActions = {
    lock: (user) => setLockUser(user),
    signOut: (user) => {
      if (!window.confirm(t.confirmSignOut(user.username))) return
      void send(
        () => serverApi.sendCommand(deviceId, { kind: 'sign_out', userId: user.userId }),
        t.commandQueued(t.commandKind('sign_out'), user.username),
      )
    },
    endBreak: (user) => {
      if (!window.confirm(t.confirmEndBreak(user.username))) return
      void (async () => {
        try {
          // The route of the PC shape: the server answers 202 with queued and sends end_break (design D18).
          const result = await client.endBreak(user.userId)
          notify.ok(result.queued ? t.commandQueued(t.commandKind('end_break'), user.username) : t.breakEnded(user.username))
        } catch (e) {
          notify.error(e instanceof ApiError && e.status === 409 ? t.breakNotRunning : t.commandNotSent(errorMessage(e)))
        }
        commandSent()
      })()
    },
    grant: (user, minutes) => {
      if (!window.confirm(t.confirmGrant(minutes, user.username))) return
      void (async () => {
        try {
          const result = await client.grantMinutes(user.userId, minutes)
          // bonus-moves-today-end, design D6: the grant can move today's end in the same revision.
          notify.ok(t.grantSaved(minutes, user.username) + (result.todayEnd ? ' ' + t.todayMoved(user.username, result.todayEnd) : ''))
        } catch (e) {
          notify.error(errorMessage(e))
        }
        onChanged()
      })()
    },
  }

  const closeLock = useCallback(() => setLockUser(null), [])

  const dialog: ReactNode = lockUser && (
    <ServerLockDialog
      username={lockUser.username}
      onClose={closeLock}
      onConfirm={(seconds, message) => {
        const user = lockUser
        setLockUser(null)
        void send(
          () => serverApi.sendCommand(deviceId, { kind: 'lock', userId: user.userId, seconds, ...(message ? { message } : {}) }),
          t.commandQueued(t.commandKind('lock'), user.username),
        )
      }}
    />
  )

  return { actions, dialog, version }
}
