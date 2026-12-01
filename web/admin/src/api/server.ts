// The routes of the Policy Server that the PC does not have (central-policy-server design D7, D14, D16, D18).
import { query, request } from './client'
import type { CommandSend, Device, PairingCodeInfo, ServerCommand, TelegramBindingCode, TelegramState, UsageRange } from './types'

const DEVICES = '/api/admin/devices'

function devicePath(deviceId: string, route = ''): string {
  return `${DEVICES}/${encodeURIComponent(deviceId)}${route}`
}

/** The lock countdown of a Server Command: 5 to 60 seconds, 15 by default (as the PC route). */
export const LOCK_SECONDS = { min: 5, max: 60, default: 15 } as const

/** The longest message of a lock (`CommandService.MaxMessageLength`). */
export const LOCK_MESSAGE_MAX = 500

/** The server refuses a usage range of 92 days or more (`AdminDevicesApi.MaxUsageDays`). */
export const USAGE_MAX_DAYS = 92

export const serverApi = {
  listDevices: () => request<{ devices: Device[] }>('GET', DEVICES),
  /** The PC keeps its policy; the server sends it nothing more (spec "Device list"). */
  removeDevice: (deviceId: string) => request<{ removed: boolean }>('DELETE', devicePath(deviceId)),
  /** "PC hinzufügen": a new Pairing Code for 10 minutes. */
  createPairingCode: () => request<PairingCodeInfo>('POST', '/api/admin/pairing-codes'),
  listCommands: (deviceId: string) => request<{ commands: ServerCommand[] }>('GET', devicePath(deviceId, '/commands')),
  sendCommand: (deviceId: string, command: CommandSend) =>
    request<ServerCommand>('POST', devicePath(deviceId, '/commands'), command),
  getUsage: (deviceId: string, from: string, to: string) =>
    request<UsageRange>('GET', `${devicePath(deviceId, '/usage')}?${query({ from, to })}`),
}

const TELEGRAM = '/api/admin/telegram'

/** The Telegram card (server-telegram design D2, D3, D11). No route returns the bot token. */
export const telegramApi = {
  get: () => request<TelegramState>('GET', TELEGRAM),
  setToken: (token: string) => request<TelegramState>('PUT', `${TELEGRAM}/token`, { token }),
  removeToken: () => request<TelegramState>('DELETE', `${TELEGRAM}/token`),
  createBindingCode: () => request<TelegramBindingCode>('POST', `${TELEGRAM}/binding-code`),
  unbindChat: () => request<TelegramState>('DELETE', `${TELEGRAM}/chat`),
  sendTest: () => request<{ sent: boolean }>('POST', `${TELEGRAM}/test`),
  acceptOffer: () => request<TelegramState>('POST', `${TELEGRAM}/offer/accept`),
  rejectOffer: () => request<TelegramState>('POST', `${TELEGRAM}/offer/reject`),
}
