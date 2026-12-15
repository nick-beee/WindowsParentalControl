import { act, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { setUnauthorizedHandler } from '../api/client'
import type { UsageDayItem } from '../api/types'
import { t } from '../i18n'
import { App } from '../App'
import { XSS } from '../test/fixtures'
import { json, mockFetch, type Call } from '../test/fetchMock'
import { command, device, deviceRoutes, usage } from '../test/serverFixtures'
import { isoDate } from '../format'
import { COMMAND_REFRESH_MS, isOpenCommand } from '../server/CommandsCard'
import { ServerApp } from './ServerApp'

const DEV = '/api/admin/devices/dev-1'

function routes(overrides: Record<string, unknown> = {}) {
  return {
    'GET /api/admin/devices': { devices: [device()] },
    ...deviceRoutes('dev-1'),
    ...overrides,
  }
}

/** An accessible name that contains the text (a text with "(" is not a safe RegExp). */
function named(text: string) {
  return (name: string) => name.includes(text)
}

function last(calls: Call[], key: string): Call | undefined {
  return calls.filter((c) => `${c.method} ${c.path}` === key).at(-1)
}

function count(calls: Call[], key: string): number {
  return calls.filter((c) => `${c.method} ${c.path}` === key).length
}

async function usersCard() {
  return screen.findByRole('region', { name: named(t.deviceUsersTitle) })
}

/** Opens the page of a route before the render, as a deep link or a reload does (ADR 0018). */
function openPage(route: string) {
  window.history.replaceState(null, '', `/admin#/${route}`)
}

/** A link of the sidebar, as the parent clicks it. */
async function clickNav(name: string) {
  await userEvent.click(within(screen.getByRole('navigation', { name: t.navLabel })).getByRole('link', { name }))
  // jsdom changes the hash at the click; the event of the browser comes later.
  act(() => window.dispatchEvent(new HashChangeEvent('hashchange')))
}

describe('ServerApp (Policy Server host)', () => {
  beforeEach(() => setUnauthorizedHandler(vi.fn()))
  afterEach(() => vi.useRealTimers())

  it('lists each device with its last contact, revisions and warnings', async () => {
    openPage('pcs')
    mockFetch(
      routes({
        'GET /api/admin/devices': {
          devices: [
            device(),
            device({
              deviceId: 'dev-2',
              name: 'Laptop',
              lastContact: null,
              appliedRevision: 2,
              newestRevision: 5,
              revisionBehind: true,
              confirmed: false,
              timeZoneWarning: 'Der PC hat noch keine Kontroll-Zeitzone gemeldet. Der Server rechnet die Tage in UTC.',
            }),
            device({ deviceId: 'dev-3', name: 'Alter PC', removed: true, removedAt: '2026-11-30T12:00:00+00:00' }),
          ],
        },
      }),
    )
    render(<ServerApp version="Server v1.7.0" />)
    const list = await screen.findByRole('region', { name: named(t.devicesTitle) })
    const laptop = (await within(list).findByText('Laptop')).closest('tr')!
    expect(within(laptop).getByText(t.neverContact)).toBeInTheDocument()
    expect(within(laptop).getByText(t.revisionText(2, 5))).toBeInTheDocument()
    expect(within(laptop).getByText(new RegExp(t.revisionBehind))).toBeInTheDocument()
    expect(within(laptop).getByText(t.deviceUnconfirmedBadge)).toBeInTheDocument()
    expect(within(laptop).getByText(/Kontroll-Zeitzone/)).toBeInTheDocument()
    const first = within(list).getByText('Kinder-PC').closest('tr')!
    expect(within(first).getByText(t.revisionText(4, 4))).toBeInTheDocument()
    expect(within(first).getByText(t.deviceCurrent)).toBeInTheDocument()
    const removed = within(list).getByText('Alter PC').closest('tr')!
    expect(within(removed).getByText(t.deviceRemovedBadge)).toBeInTheDocument()
    expect(within(removed).queryByRole('button')).toBeNull()
    expect(screen.getByText('Server v1.7.0')).toBeInTheDocument()
    // The picker of the pages of a PC has only the devices that are not removed.
    await clickNav(t.navTimes)
    const picker = await screen.findByLabelText(t.devicePickerLabel)
    expect(within(picker).getAllByRole('option').map((o) => o.textContent)).toEqual(['Kinder-PC', 'Laptop'])
  })

  it('hides the cards that need the live PC and calls no live route', async () => {
    openPage('apps')
    const calls = mockFetch(routes())
    render(<ServerApp version="" />)
    await screen.findByRole('region', { name: named(t.categoriesTitle) })
    expect(await screen.findByText('Minecraft.exe')).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: named(t.sessionsTitle) })).toBeNull()
    expect(screen.queryByRole('region', { name: named(t.requestsTitle) })).toBeNull()
    expect(screen.queryByRole('button', { name: named(t.checkUpdate) })).toBeNull()
    expect(screen.queryByRole('region', { name: `📸 ${t.capturesTitle}` })).toBeNull()
    expect(screen.queryByText(t.captureNow)).toBeNull()
    const paths = calls.map((c) => c.path)
    expect(paths.some((p) => /captures|capture\/|update|prompt|resolve-request/.test(p))).toBe(false)
    // Each policy call goes below the path of the device.
    // The Telegram card of the server (server-telegram) has its own route for all devices.
    const policy = paths.filter((p) => p.startsWith('/api/admin/') && p !== '/api/admin/devices' && p !== '/api/admin/telegram')
    expect(policy.length).toBeGreaterThan(0)
    expect(policy.every((p) => p.startsWith(`${DEV}/`))).toBe(true)
    // The Break state of the server has no live Continuous Use.
    await clickNav(t.navTimes)
    const breaks = await screen.findByRole('region', { name: named(t.breaksTitle) })
    expect(await within(breaks).findByText(t.breakOnBadge)).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: named(t.sessionsTitle) })).toBeNull()
  })

  it('shows the cards of the device that the parent selects', async () => {
    openPage('apps')
    const calls = mockFetch(
      routes({
        'GET /api/admin/devices': { devices: [device(), device({ deviceId: 'dev-2', name: 'Laptop' })] },
        ...deviceRoutes('dev-2', { 'GET /api/admin/devices/dev-2/app-rules': { rules: [] } }),
      }),
    )
    render(<ServerApp version="" />)
    expect(await screen.findByText('Minecraft.exe')).toBeInTheDocument()
    await userEvent.selectOptions(screen.getByLabelText(t.devicePickerLabel), 'dev-2')
    expect(await screen.findByText(t.deviceSectionTitle('Laptop'))).toBeInTheDocument()
    expect(await screen.findByText(t.rulesEmpty)).toBeInTheDocument()
    expect(last(calls, 'GET /api/admin/devices/dev-2/categories')).toBeDefined()
    // The selection stays on the next page of the PC.
    await clickNav(t.navTimes)
    expect(await screen.findByText(t.deviceSectionTitle('Laptop'))).toBeInTheDocument()
    expect(await screen.findByRole('region', { name: named(t.breaksTitle) })).toBeInTheDocument()
    expect(last(calls, 'GET /api/admin/devices/dev-2/breaks')).toBeDefined()
  })

  it('removes a device only after the confirmation', async () => {
    openPage('pcs')
    const calls = mockFetch(routes({ [`DELETE ${DEV}`]: { removed: true } }))
    const confirm = vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true)
    render(<ServerApp version="" />)
    const button = await screen.findByRole('button', { name: `${t.removeDevice}: Kinder-PC` })
    await userEvent.click(button)
    expect(last(calls, `DELETE ${DEV}`)).toBeUndefined()
    await userEvent.click(button)
    expect(confirm).toHaveBeenLastCalledWith(t.confirmRemoveDevice('Kinder-PC'))
    expect(last(calls, `DELETE ${DEV}`)).toBeDefined()
    expect(await screen.findByText(t.deviceRemoved('Kinder-PC'))).toBeInTheDocument()
  })

  it('tells two devices with the same name apart in the list, the picker and the removal', async () => {
    openPage('zeiten')
    const calls = mockFetch(
      routes({
        'GET /api/admin/devices': { devices: [device({ deviceId: 'aaaaaaaa-1111' }), device({ deviceId: 'bbbbbbbb-2222' }), device({ deviceId: 'cccc', name: 'Laptop' })] },
        ...deviceRoutes('aaaaaaaa-1111'),
        'DELETE /api/admin/devices/bbbbbbbb-2222': { removed: true },
      }),
    )
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(<ServerApp version="" />)
    const picker = await screen.findByLabelText(t.devicePickerLabel)
    expect(within(picker).getAllByRole('option').map((o) => o.textContent)).toEqual(['Kinder-PC (aaaaaaaa)', 'Kinder-PC (bbbbbbbb)', 'Laptop'])
    expect(await screen.findByText(t.deviceSectionTitle('Kinder-PC (aaaaaaaa)'))).toBeInTheDocument()
    await clickNav(t.navPcs)
    await userEvent.click(screen.getByRole('button', { name: `${t.removeDevice}: Kinder-PC (bbbbbbbb)` }))
    expect(confirm).toHaveBeenCalledWith(t.confirmRemoveDevice('Kinder-PC (bbbbbbbb)'))
    expect(last(calls, 'DELETE /api/admin/devices/bbbbbbbb-2222')).toBeDefined()
  })

  it('shows the Pairing Code with its countdown, the address and both fingerprints, and a new code after the expiry', async () => {
    openPage('pcs')
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime })
    let codes = 0
    const calls = mockFetch(
      routes({
        'POST /api/admin/pairing-codes': () => {
          codes++
          return json({
            code: codes === 1 ? 'ABCDE-FGHJK' : 'MNPQR-STVWX',
            expiresAt: new Date(Date.now() + 65_000).toISOString(),
            serverUrl: 'https://pcs.example:8443',
            signingKeyFingerprint: 'ABCDEFGH IJKLMNOP QRSTUVWX YZ234567',
            tlsFingerprint: '76543ZYX WVUTSRQP ONMLKJIH GFEDCBA2',
          })
        },
      }),
    )
    render(<ServerApp version="" />)
    await user.click(await screen.findByRole('button', { name: named(t.addPc) }))
    const dialog = await screen.findByRole('dialog')
    expect(await within(dialog).findByText('ABCDE-FGHJK')).toBeInTheDocument()
    expect(within(dialog).getByText('https://pcs.example:8443')).toBeInTheDocument()
    expect(within(dialog).getByText('ABCDEFGH IJKLMNOP QRSTUVWX YZ234567')).toBeInTheDocument()
    expect(within(dialog).getByText('76543ZYX WVUTSRQP ONMLKJIH GFEDCBA2')).toBeInTheDocument()
    // A slow runner can pass one second between the answer and the check.
    expect(within(dialog).getByText(/Gültig noch 1:0[45] /)).toBeInTheDocument()
    for (const step of t.pairingSteps) expect(within(dialog).getByText(step)).toBeInTheDocument()

    await act(async () => {
      await vi.advanceTimersByTimeAsync(66_000)
    })
    expect(within(dialog).getByText(t.pairingExpired)).toBeInTheDocument()
    await user.click(within(dialog).getByRole('button', { name: t.pairingNewCode }))
    expect(await within(dialog).findByText('MNPQR-STVWX')).toBeInTheDocument()
    expect(count(calls, 'POST /api/admin/pairing-codes')).toBe(2)

    // The close reloads the device list, so the new PC shows.
    const before = count(calls, 'GET /api/admin/devices')
    await user.click(within(dialog).getAllByRole('button', { name: t.close }).at(-1)!)
    expect(count(calls, 'GET /api/admin/devices')).toBe(before + 1)
  })

  it('sends a lock with the countdown and the message, and refuses a countdown out of range', async () => {
    openPage('pcs')
    const calls = mockFetch(routes({ [`POST ${DEV}/commands`]: command() }))
    render(<ServerApp version="" />)
    await userEvent.click(within(await usersCard()).getByRole('button', { name: t.commandUserLabel(t.commandKind('lock'), 'Kid') }))
    const dialog = screen.getByRole('dialog')
    const seconds = within(dialog).getByLabelText(t.lockSecondsLabel)
    expect(seconds).toHaveValue(15)
    await userEvent.clear(seconds)
    await userEvent.type(seconds, '61')
    expect(within(dialog).getByRole('button', { name: t.lockConfirm })).toBeDisabled()
    expect(within(dialog).getByText(t.lockSecondsInvalid)).toBeInTheDocument()
    await userEvent.clear(seconds)
    await userEvent.type(seconds, '30')
    await userEvent.type(within(dialog).getByLabelText(t.lockMessageLabel), 'Abendessen!')
    await userEvent.click(within(dialog).getByRole('button', { name: t.lockConfirm }))
    expect(last(calls, `POST ${DEV}/commands`)?.body).toEqual({ kind: 'lock', userId: 7, seconds: 30, message: 'Abendessen!' })
    expect(await screen.findByText(t.commandQueued(t.commandKind('lock'), 'Kid'))).toBeInTheDocument()
  })

  it('sends a lock without a message field when the message is empty', async () => {
    openPage('pcs')
    const calls = mockFetch(routes({ [`POST ${DEV}/commands`]: command() }))
    render(<ServerApp version="" />)
    await userEvent.click(within(await usersCard()).getByRole('button', { name: t.commandUserLabel(t.commandKind('lock'), 'Parent') }))
    await userEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: t.lockConfirm }))
    expect(last(calls, `POST ${DEV}/commands`)?.body).toEqual({ kind: 'lock', userId: 8, seconds: 15 })
  })

  it('sends a sign-out only after the confirmation', async () => {
    openPage('pcs')
    const calls = mockFetch(routes({ [`POST ${DEV}/commands`]: command({ kind: 'sign_out' }) }))
    vi.spyOn(window, 'confirm').mockReturnValueOnce(false).mockReturnValueOnce(true)
    render(<ServerApp version="" />)
    const button = within(await usersCard()).getByRole('button', { name: t.commandUserLabel(t.commandKind('sign_out'), 'Kid') })
    await userEvent.click(button)
    expect(last(calls, `POST ${DEV}/commands`)).toBeUndefined()
    await userEvent.click(button)
    expect(last(calls, `POST ${DEV}/commands`)?.body).toEqual({ kind: 'sign_out', userId: 7 })
  })

  it('ends a Break through the PC route and shows the 202 answer as a sent command', async () => {
    openPage('pcs')
    const calls = mockFetch(
      routes({
        [`POST ${DEV}/breaks/7/end`]: () => json({ ended: false, queued: true, commandId: 'c9', state: 'waiting' }, 202),
      }),
    )
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(<ServerApp version="" />)
    const card = await usersCard()
    // Only a Restricted User has a Break and Bonus Minutes.
    expect(within(card).queryByRole('button', { name: t.commandUserLabel(t.commandKind('end_break'), 'Parent') })).toBeNull()
    const commandsBefore = count(calls, `GET ${DEV}/commands`)
    await userEvent.click(within(card).getByRole('button', { name: t.commandUserLabel(t.commandKind('end_break'), 'Kid') }))
    expect(last(calls, `POST ${DEV}/breaks/7/end`)).toBeDefined()
    expect(await screen.findByText(t.commandQueued(t.commandKind('end_break'), 'Kid'))).toBeInTheDocument()
    expect(screen.queryByText(t.breakEnded('Kid'))).toBeNull()
    expect(count(calls, `GET ${DEV}/commands`)).toBe(commandsBefore + 1)
  })

  it('grants Bonus Minutes per user on the server', async () => {
    openPage('pcs')
    const calls = mockFetch(routes({ [`POST ${DEV}/grant`]: { success: true } }))
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(<ServerApp version="" />)
    await userEvent.click(within(await usersCard()).getByRole('button', { name: t.grantUserLabel(30, 'Kid') }))
    expect(last(calls, `POST ${DEV}/grant`)?.body).toEqual({ userId: 7, minutes: 30 })
    expect(await screen.findByText(t.grantSaved(30, 'Kid'))).toBeInTheDocument()
  })

  it('names the moved end of a grant on the server', async () => {
    openPage('pcs')
    mockFetch(routes({ [`POST ${DEV}/grant`]: { success: true, todayEnd: '20:30' } }))
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(<ServerApp version="" />)
    await userEvent.click(within(await usersCard()).getByRole('button', { name: t.grantUserLabel(30, 'Kid') }))
    expect(await screen.findByText(`${t.grantSaved(30, 'Kid')} ${t.todayMoved('Kid', '20:30')}`)).toBeInTheDocument()
  })

  it('shows each command state and the result of the PC in German', async () => {
    mockFetch(
      routes({
        [`GET ${DEV}/commands`]: {
          commands: [
            command({ commandId: 'a', state: 'done', result: 'done', parameters: { lockSeconds: 20, message: null } }),
            command({ commandId: 'b', kind: 'sign_out', state: 'failed', result: 'not_signed_in', resultDetail: XSS, parameters: null }),
            command({ commandId: 'c', kind: 'end_break', state: 'failed', result: 'no_break', parameters: null }),
            command({ commandId: 'd', kind: 'lock', state: 'expired' }),
          ],
        },
      }),
    )
    const { container } = render(<ServerApp version="" />)
    const card = await screen.findByRole('region', { name: named(t.commandsTitle) })
    expect(await within(card).findByText(t.commandLockSeconds(20))).toBeInTheDocument()
    expect(within(card).getAllByText(t.commandState('done')).length).toBeGreaterThan(0)
    expect(within(card).getByText(t.commandResult('not_signed_in'))).toBeInTheDocument()
    expect(within(card).getByText(t.commandResult('no_break'))).toBeInTheDocument()
    expect(within(card).getAllByText(t.commandState('failed'))).toHaveLength(2)
    expect(within(card).getByText(t.commandState('expired'))).toBeInTheDocument()
    expect(within(card).getByText(XSS)).toBeInTheDocument()
    expect(container.querySelector('img[src="x"]')).toBeNull()
    expect(t.commandState('waiting')).toBe('wartet')
    expect(t.commandState('delivered')).toBe('zugestellt')
    expect(t.commandState('done')).toBe('erledigt')
    expect(t.commandState('failed')).toBe('fehlgeschlagen')
    expect(t.commandState('expired')).toBe('abgelaufen')
    expect(t.commandResult('not_signed_in')).toBe('nicht angemeldet')
    expect(t.commandResult('no_break')).toBe('keine Pause')
  })

  it('reloads the command list while a command is open, and stops after the result', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const states = ['waiting', 'delivered', 'done']
    let reads = 0
    const calls = mockFetch(
      routes({
        [`GET ${DEV}/commands`]: () => {
          const state = states[Math.min(reads, states.length - 1)]!
          reads++
          return json({ commands: [command({ state, result: state === 'done' ? 'done' : null })] })
        },
      }),
    )
    render(<ServerApp version="" />)
    const card = await screen.findByRole('region', { name: named(t.commandsTitle) })
    expect(await within(card).findByText(t.commandState('waiting'))).toBeInTheDocument()
    await act(async () => {
      await vi.advanceTimersByTimeAsync(COMMAND_REFRESH_MS)
    })
    expect(await within(card).findByText(t.commandState('delivered'))).toBeInTheDocument()
    await act(async () => {
      await vi.advanceTimersByTimeAsync(COMMAND_REFRESH_MS)
    })
    expect(await within(card).findAllByText(t.commandState('done'))).not.toHaveLength(0)
    const after = count(calls, `GET ${DEV}/commands`)
    await act(async () => {
      await vi.advanceTimersByTimeAsync(COMMAND_REFRESH_MS * 5)
    })
    expect(count(calls, `GET ${DEV}/commands`)).toBe(after)
  })

  it('does not reload for a delivered command after its expiry', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const calls = mockFetch(
      routes({
        [`GET ${DEV}/commands`]: () =>
          json({ commands: [command({ state: 'delivered', notAfter: new Date(Date.now() - 60_000).toISOString() })] }),
      }),
    )
    render(<ServerApp version="" />)
    const card = await screen.findByRole('region', { name: named(t.commandsTitle) })
    expect(await within(card).findByText(t.commandState('delivered'))).toBeInTheDocument()
    const after = count(calls, `GET ${DEV}/commands`)
    await act(async () => {
      await vi.advanceTimersByTimeAsync(COMMAND_REFRESH_MS * 5)
    })
    expect(count(calls, `GET ${DEV}/commands`)).toBe(after)
    expect(isOpenCommand(command({ state: 'waiting' }))).toBe(true)
    expect(isOpenCommand(command({ state: 'delivered', notAfter: 'x' }))).toBe(false)
    expect(isOpenCommand(command({ state: 'done' }))).toBe(false)
  })

  it('keeps the reload after a failed load while a command is open', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    let reads = 0
    const calls = mockFetch(
      routes({
        [`GET ${DEV}/commands`]: () => {
          reads++
          if (reads === 2) return json({ error: 'Kurz nicht erreichbar.' }, 503)
          return json({ commands: [command({ state: reads >= 3 ? 'done' : 'waiting', result: reads >= 3 ? 'done' : null })] })
        },
      }),
    )
    render(<ServerApp version="" />)
    const card = await screen.findByRole('region', { name: named(t.commandsTitle) })
    expect(await within(card).findByText(t.commandState('waiting'))).toBeInTheDocument()
    await act(async () => {
      await vi.advanceTimersByTimeAsync(COMMAND_REFRESH_MS)
    })
    expect(await within(card).findByText(t.commandsLoadFailed('Kurz nicht erreichbar.'))).toBeInTheDocument()
    await act(async () => {
      await vi.advanceTimersByTimeAsync(COMMAND_REFRESH_MS)
    })
    expect(await within(card).findAllByText(t.commandState('done'))).not.toHaveLength(0)
    expect(count(calls, `GET ${DEV}/commands`)).toBe(3)
  })

  it('adds an App Rule for this PC only with the device scope option', async () => {
    openPage('apps')
    const scoped = { id: 9, matchType: 'folder', pattern: 'E:\\Epic Games\\', category: 'Games', weekdayMinutes: null, weekendMinutes: null, isDefault: false, blocked: false, exception: 'inherit', defaultBrowser: false, deviceScope: 'dev-1' }
    const calls = mockFetch(routes({ [`GET ${DEV}/app-rules`]: { rules: [scoped] }, [`POST ${DEV}/app-rules`]: { success: true, id: 10 } }))
    render(<ServerApp version="" />)
    const panel = await screen.findByRole('region', { name: named(t.categoriesTitle) })
    const row = (await within(panel).findByText('E:\\Epic Games\\')).closest('tr')!
    expect(within(row).getByText(new RegExp(t.deviceScopeBadge))).toBeInTheDocument()
    expect(within(panel).getByText(t.serverCategoriesHint)).toBeInTheDocument()
    await userEvent.selectOptions(within(panel).getByLabelText(t.colType), 'folder')
    await userEvent.type(within(panel).getByLabelText(t.colPattern), 'D:\\Spiele')
    await userEvent.click(within(panel).getByLabelText(t.deviceScopeOption))
    await userEvent.click(within(panel).getByRole('button', { name: named(t.addRule) }))
    expect(last(calls, `POST ${DEV}/app-rules`)?.body).toEqual({
      matchType: 'folder',
      pattern: 'D:\\Spiele',
      category: 'Games',
      weekdayMinutes: null,
      weekendMinutes: null,
      exception: 'inherit',
      deviceScope: true,
    })
  })

  it('shows the usage summaries as text only, also a name with markup', async () => {
    openPage('nutzung')
    const day: UsageDayItem = {
      sid: 'S-1-5-21-1-1001',
      userId: 7,
      username: 'Kid',
      date: '2026-11-30',
      minutesUsed: 95,
      bonusMinutes: 15,
      receivedAt: '2026-11-30T20:00:00+00:00',
      summary: {
        categoryUsage: { Games: 60, Video: 0 },
        appActivity: [
          { processName: XSS, hour: 15, minutes: 20 },
          { processName: XSS, hour: 16, minutes: 25 },
          { processName: 'minecraft.exe', hour: 17, minutes: 10 },
        ],
        blockedStarts: [{ fileName: XSS, exePath: `C:\\${XSS}\\x.exe`, closedCount: 2, suspendedCount: 1, firstAt: '2026-11-30T14:00:00Z', lastAt: '2026-11-30T14:05:00Z' }],
        graceRequests: [{ id: 3, kind: 'extension', status: 'APPROVED', requestedMinutes: 30, targetDate: null, requestedStart: null, requestedEnd: null, createdAt: '2026-11-30T15:00:00Z', resolvedAt: null }],
      },
    }
    const calls = mockFetch(routes({ [`GET ${DEV}/usage`]: usage({ days: [day], timeZoneWarning: 'Zeitzone fehlt.' }) }))
    const { container } = render(<ServerApp version="" />)
    const card = await screen.findByRole('region', { name: named(t.usageTitle) })
    expect(await within(card).findByText(t.usageDayTitle('30.11.2026', 'Kid'))).toBeInTheDocument()
    expect(within(card).getByText(t.usageMinutes('1 Std. 35 Min.', '15 Min.'))).toBeInTheDocument()
    // The two hours of one process add up; the markup is text.
    const app = within(card).getAllByText(XSS)
    expect(app.length).toBeGreaterThanOrEqual(2)
    expect(app[0]!.closest('li')).toHaveTextContent(`${XSS} 45 Min.`)
    expect(within(card).getByText(`C:\\${XSS}\\x.exe`)).toBeInTheDocument()
    expect(within(card).getByText(/Spiele 1 Std\. 0 Min\./)).toBeInTheDocument()
    expect(within(card).getByText('Zeitzone fehlt.', { exact: false })).toBeInTheDocument()
    expect(container.querySelector('img[src="x"]')).toBeNull()
    expect((window as unknown as { __xss?: number }).__xss).toBeUndefined()
    const query = last(calls, `GET ${DEV}/usage`)!.search
    expect(query.get('from')).toMatch(/^\d{4}-\d{2}-\d{2}$/)
    expect(query.get('to')).toMatch(/^\d{4}-\d{2}-\d{2}$/)
  })

  // app-identity task 4.2: the usage card shows the App Name first, the exe name next to it and the path as a tooltip.
  it('shows the App Name with the exe name in the usage card, one row per App Name', async () => {
    openPage('nutzung')
    const steam = 'C:\\Program Files (x86)\\Steam\\steamapps\\common\\Beach Buggy Racing 2\\Game_x64.exe'
    const day: UsageDayItem = {
      sid: 'S-1-5-21-1-1001',
      userId: 7,
      username: 'Kid',
      date: '2026-11-30',
      minutesUsed: 95,
      bonusMinutes: 0,
      receivedAt: '2026-11-30T20:00:00+00:00',
      summary: {
        categoryUsage: { Games: 95 },
        appActivity: [
          { processName: 'Game_x64.exe', hour: 15, minutes: 40, appName: 'Beach Buggy Racing 2', exePath: null },
          { processName: 'game_x64.exe', hour: 16, minutes: 36, appName: 'Beach Buggy Racing 2', exePath: steam },
          { processName: 'Game_x64.exe', hour: 17, minutes: 10, appName: XSS, exePath: 'C:\\Games\\Other\\Game_x64.exe' },
          // An older PC: no App Name and no path.
          { processName: 'Game_x64.exe', hour: 18, minutes: 9 },
        ],
        blockedStarts: [],
        graceRequests: [],
      },
    }
    mockFetch(routes({ [`GET ${DEV}/usage`]: usage({ days: [day] }) }))
    const { container } = render(<ServerApp version="" />)
    const card = await screen.findByRole('region', { name: named(t.usageTitle) })
    const beach = (await within(card).findByText('Beach Buggy Racing 2')).closest('li')!
    expect(beach).toHaveTextContent('Beach Buggy Racing 2 Game_x64.exe 1 Std. 16 Min.')
    expect(beach).toHaveAttribute('title', t.exePathTooltip(steam))
    expect(within(card).getByText(XSS).closest('li')).toHaveTextContent(`${XSS} Game_x64.exe 10 Min.`)
    const items = card.querySelectorAll('.usage-list li')
    expect(items).toHaveLength(3)
    const old = [...items].find((li) => li.querySelector('strong') === null)!
    expect(old).toHaveTextContent('Game_x64.exe 9 Min.')
    expect(old).toHaveAttribute('title', t.exePathTooltip(null))
    expect(container.querySelector('img[src="x"]')).toBeNull()
  })

  it('shows the hint of the server in the settings instead of the Telegram setup of the PC', async () => {
    openPage('einstellungen')
    const settings = {
      telegramConfigured: false,
      telegramNotifySignIn: true,
      telegramNotifySignOut: true,
      telegramNotifyAdminLogon: true,
      promptResponsePresets: '',
      msgCategoryWarn: '',
      msgCategorySuspended: '',
      telegramNotifyBreak: false,
      msgBreakWarn: '',
      msgBreakStart: '',
      msgBreakRunning: '',
      msgProgramBlocked: '',
      notifyBlockedTelegram: true,
      probeLocksEnforced: false,
      probeWouldLockEvents: 0,
      maxDailyRequests: 1,
      alertIntervals: '15,5,1',
      languagePreset: 'de',
    }
    const calls = mockFetch(routes({ [`GET ${DEV}/settings`]: settings, [`POST ${DEV}/settings`]: { success: true } }))
    render(<ServerApp version="" />)
    const dialog = await screen.findByRole('region', { name: t.settingsTitle })
    expect(await within(dialog).findByText(new RegExp(t.serverSettingsHint))).toBeInTheDocument()
    expect(within(dialog).queryByText(new RegExp(t.telegramMissing))).toBeNull()
    expect(within(dialog).queryByText(t.probeWouldLockEvents(0))).toBeNull()
    expect(last(calls, `GET ${DEV}/settings`)).toBeDefined()

    // #100: the server host edits the request limit, the warning intervals and the Language Preset.
    const maxRequests = within(dialog).getByLabelText(t.maxDailyRequestsLabel)
    await userEvent.clear(maxRequests)
    await userEvent.type(maxRequests, '2')
    await userEvent.selectOptions(within(dialog).getByLabelText(t.languagePresetLabel), 'en')
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(last(calls, `POST ${DEV}/settings`)?.body).toMatchObject({ maxDailyRequests: 2, alertIntervals: '15,5,1', languagePreset: 'en' })
  })

  it('serves the app view of the server host through App', async () => {
    mockFetch(routes())
    render(<App view="app" version="" host="server" />)
    expect(await screen.findByRole('article', { name: 'Kid' })).toBeInTheDocument()
  })
})

describe('ServerApp pages (ADR 0018)', () => {
  beforeEach(() => setUnauthorizedHandler(vi.fn()))
  afterEach(() => vi.useRealTimers())

  it('links each page from the sidebar and shows only the page of the route', async () => {
    mockFetch(routes())
    render(<ServerApp version="" />)
    const nav = screen.getByRole('navigation', { name: t.navLabel })
    expect(within(nav).getAllByRole('link').map((a) => a.getAttribute('href'))).toEqual([
      '#/uebersicht',
      '#/zeiten',
      '#/apps',
      '#/nutzung',
      '#/pcs',
      '#/telegram',
      '#/einstellungen',
    ])
    expect(await screen.findByRole('article', { name: 'Kid' })).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: named(t.devicesTitle) })).toBeNull()
    expect(screen.queryByRole('region', { name: named(t.categoriesTitle) })).toBeNull()
    await clickNav(t.navTelegram)
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent(t.navTelegram)
    expect(screen.queryByRole('article', { name: 'Kid' })).toBeNull()
    expect(within(nav).getByRole('link', { name: t.navTelegram })).toHaveAttribute('aria-current', 'page')
  })

  it('shows each child with the minutes of today, the Break Rule and the quick actions on the overview', async () => {
    const today = isoDate(new Date())
    const day: UsageDayItem = {
      sid: 'S-1-5-21-1-1001',
      userId: 7,
      username: 'Kid',
      date: today,
      minutesUsed: 50,
      bonusMinutes: 15,
      receivedAt: new Date().toISOString(),
      summary: { categoryUsage: {}, appActivity: [], blockedStarts: [], graceRequests: [] },
    }
    const calls = mockFetch(routes({ [`GET ${DEV}/usage`]: usage({ days: [day] }), [`POST ${DEV}/commands`]: command() }))
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(<ServerApp version="" />)
    const tile = await screen.findByRole('article', { name: 'Kid' })
    // 120 minutes of the schedule plus 15 Bonus Minutes, 50 used.
    expect(await within(tile).findByText(t.overviewLeft(85))).toBeInTheDocument()
    expect(within(tile).getByText(new RegExp(t.overviewUsed(50)))).toBeInTheDocument()
    expect(within(tile).getByText(t.nextBreakRule(45, 10))).toBeInTheDocument()
    // The server has no live state of the child.
    expect(within(tile).queryByText(t.stateActive)).toBeNull()
    expect(screen.getByText(t.overviewServerHint)).toBeInTheDocument()
    expect(screen.queryByRole('article', { name: 'Parent' })).toBeNull()
    const usageQuery = last(calls, `GET ${DEV}/usage`)!.search
    expect(usageQuery.get('from')).toBe(today)
    expect(usageQuery.get('to')).toBe(today)

    const actions = within(tile).getByRole('group', { name: t.childActionsLabel('Kid') })
    await userEvent.click(within(actions).getByRole('button', { name: t.actionLock }))
    await userEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: t.lockConfirm }))
    expect(last(calls, `POST ${DEV}/commands`)?.body).toEqual({ kind: 'lock', userId: 7, seconds: 15 })
    expect(await screen.findByText(t.commandQueued(t.commandKind('lock'), 'Kid'))).toBeInTheDocument()
  })

  it('keeps a deep link to a page of a PC while the device list loads', async () => {
    openPage('nutzung')
    let release: () => void = () => {}
    const gate = new Promise<void>((resolve) => (release = resolve))
    mockFetch(
      routes({
        'GET /api/admin/devices': async () => {
          await gate
          return json({ devices: [device()] })
        },
      }),
    )
    render(<ServerApp version="" />)
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent(t.navUsage)
    expect(window.location.hash).toBe('#/nutzung')
    await act(async () => release())
    expect(await screen.findByRole('region', { name: named(t.usageTitle) })).toBeInTheDocument()
    expect(window.location.hash).toBe('#/nutzung')
  })

  it('opens the overview for an unknown route', async () => {
    openPage('gibtsnicht')
    mockFetch(routes())
    render(<ServerApp version="" />)
    expect(await screen.findByRole('article', { name: 'Kid' })).toBeInTheDocument()
    expect(window.location.hash).toBe('#/uebersicht')
  })

  it('stops the polls of the overview after the parent leaves it', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const calls = mockFetch(routes())
    render(<ServerApp version="" />)
    await screen.findByRole('article', { name: 'Kid' })
    await act(async () => {
      await vi.advanceTimersByTimeAsync(10_100)
    })
    const usageBefore = count(calls, `GET ${DEV}/usage`)
    const breaksBefore = count(calls, `GET ${DEV}/breaks`)
    expect(usageBefore).toBeGreaterThanOrEqual(2)
    await clickNav(t.navTelegram)
    await act(async () => {
      await vi.advanceTimersByTimeAsync(30_000)
    })
    expect(count(calls, `GET ${DEV}/usage`)).toBe(usageBefore)
    expect(count(calls, `GET ${DEV}/breaks`)).toBe(breaksBefore)
    expect(count(calls, `GET ${DEV}/dashboard`)).toBe(0)
  })

  it('shows an empty overview with "PC hinzufügen" when no PC is paired', async () => {
    mockFetch(routes({ 'GET /api/admin/devices': { devices: [] } }))
    render(<ServerApp version="" />)
    expect(await screen.findByText(t.overviewNoDevices)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: named(t.addPc) })).toBeInTheDocument()
    const nav = screen.getByRole('navigation', { name: t.navLabel })
    expect(within(nav).getAllByRole('link').map((a) => a.getAttribute('href'))).toEqual(['#/uebersicht', '#/pcs', '#/telegram'])
    await clickNav(t.navPcs)
    expect(await screen.findByText(t.devicesEmpty)).toBeInTheDocument()
  })
})
