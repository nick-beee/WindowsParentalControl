import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { setUnauthorizedHandler } from '../api/client'
import { t } from '../i18n'
import { categories, dashboard, rules, XSS } from '../test/fixtures'
import { mockFetch, type Call } from '../test/fetchMock'
import { AdminApp } from './AdminApp'

function routes(overrides: Record<string, unknown> = {}) {
  return {
    'GET /api/admin/dashboard': dashboard(),
    'GET /api/admin/categories': categories,
    'GET /api/admin/app-rules': { rules },
    'GET /api/admin/captures/latest': { capture: null },
    'GET /api/admin/captures/recent': { captures: [] },
    'GET /api/admin/breaks': [
      { userId: 7, username: 'Kid', enabled: true, useMinutes: 45, breakMinutes: 10, continuousUseMinutes: 12, breakEndsAt: null },
    ],
    'GET /api/admin/blocked-starts': { date: '2026-11-26', starts: [] },
    ...overrides,
  }
}

function last(calls: Call[], key: string): Call | undefined {
  return calls.filter((c) => `${c.method} ${c.path}` === key).at(-1)
}

describe('AdminApp', () => {
  beforeEach(() => setUnauthorizedHandler(vi.fn()))

  it('shows sessions, Grace Requests, users and app usage from the dashboard', async () => {
    mockFetch(routes())
    render(<AdminApp version="v1.6.0" />)
    const sessions = await screen.findByRole('region', { name: /Aktive Sitzungen/ })
    expect(await within(sessions).findByText('minecraft.exe — Minecraft')).toBeInTheDocument()
    expect(within(sessions).getByText(t.remaining(45, 120))).toBeInTheDocument()
    expect(within(sessions).getByText(t.adminBadge)).toBeInTheDocument()
    const requests = screen.getByRole('region', { name: /Anfragen/ })
    expect(within(requests).getByText('Hausaufgaben')).toBeInTheDocument()
    expect(within(requests).getByText(t.requestStatus('DECLINED'))).toBeInTheDocument()
    expect(screen.getByText(t.customDays(2))).toBeInTheDocument()
    expect(screen.getByText('roblox')).toBeInTheDocument()
    expect(screen.getByText('v1.6.0')).toBeInTheDocument()
    const breaks = screen.getByRole('region', { name: new RegExp(t.breaksTitle) })
    expect(await within(breaks).findByText(t.breakUse(12, 45))).toBeInTheDocument()
  })

  it('renders untrusted text as text, not as HTML', async () => {
    const data = dashboard()
    data.sessions[0]!.username = XSS
    data.requests[0]!.reason = XSS
    data.appUsage[0]!.windowTitle = XSS
    mockFetch(routes({ 'GET /api/admin/dashboard': data }))
    const { container } = render(<AdminApp version="" />)
    expect((await screen.findAllByText(XSS)).length).toBeGreaterThanOrEqual(3)
    expect(container.querySelector('img[src="x"]')).toBeNull()
  })

  it('grants bonus minutes after the confirmation', async () => {
    const calls = mockFetch(routes({ 'POST /api/admin/grant': { success: true } }))
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(<AdminApp version="" />)
    await userEvent.click(await screen.findByRole('button', { name: t.actionGrant(30) }))
    expect(last(calls, 'POST /api/admin/grant')?.body).toEqual({ userId: 7, minutes: 30 })
  })

  it('does not grant when the parent cancels', async () => {
    const calls = mockFetch(routes())
    vi.spyOn(window, 'confirm').mockReturnValue(false)
    render(<AdminApp version="" />)
    await userEvent.click(await screen.findByRole('button', { name: t.actionGrant(15) }))
    expect(last(calls, 'POST /api/admin/grant')).toBeUndefined()
  })

  it('approves a Grace Request with its minutes', async () => {
    const calls = mockFetch(routes({ 'POST /api/admin/resolve-request': { success: true } }))
    render(<AdminApp version="" />)
    await userEvent.click(await screen.findByRole('button', { name: t.approve }))
    expect(last(calls, 'POST /api/admin/resolve-request')?.body).toEqual({ requestId: 11, action: 'approve', minutes: 30 })
  })

  it('locks a session with the selected warning time', async () => {
    const calls = mockFetch(routes({ 'POST /api/admin/lock-session': { success: true, message: 'ok' } }))
    render(<AdminApp version="" />)
    const kidRow = (await screen.findByText(t.sessionLabel(2))).closest('tr')!
    await userEvent.click(within(kidRow).getByRole('button', { name: /Sperren/ }))
    const dialog = screen.getByRole('dialog')
    await userEvent.selectOptions(within(dialog).getByLabelText(t.lockDelayLabel), '5')
    await userEvent.click(within(dialog).getByRole('button', { name: t.lockConfirm }))
    expect(last(calls, 'POST /api/admin/lock-session')?.body).toEqual({ sessionId: 2, seconds: 5 })
  })

  it('sends an Interactive Session Prompt', async () => {
    const calls = mockFetch(routes({ 'POST /api/admin/prompt/send': { success: true, promptId: 1 } }))
    render(<AdminApp version="" />)
    const kidRow = (await screen.findByText(t.sessionLabel(2))).closest('tr')!
    await userEvent.click(within(kidRow).getByRole('button', { name: /Nachricht/ }))
    const dialog = screen.getByRole('dialog')
    await userEvent.type(within(dialog).getByLabelText(t.promptMessageLabel), 'Essen!')
    await userEvent.selectOptions(within(dialog).getByLabelText(t.promptUrgencyLabel), 'URGENT')
    await userEvent.click(within(dialog).getByRole('button', { name: /Senden/ }))
    expect(last(calls, 'POST /api/admin/prompt/send')?.body).toEqual({
      username: 'Kid',
      message: 'Essen!',
      urgency: 'URGENT',
      targetDisplay: -1,
      customOptions: null,
    })
    expect(await screen.findByText(t.promptSent('Kid'))).toBeInTheDocument()
  })

  it('assigns an app of the usage table to a category with a new file rule', async () => {
    const calls = mockFetch(routes({ 'POST /api/admin/app-rules': { success: true, id: 4 } }))
    render(<AdminApp version="" />)
    await userEvent.selectOptions(await screen.findByLabelText(t.assignCategory('roblox')), 'Games')
    expect(last(calls, 'POST /api/admin/app-rules')?.body).toEqual({ matchType: 'file', pattern: 'roblox.exe', category: 'Games' })
  })

  // app-identity task 4.2: the App Name first, the exe name next to it, the path as a tooltip, the rule of the row.
  const STEAM = 'C:\\Program Files (x86)\\Steam\\steamapps\\common\\Beach Buggy Racing 2\\Game_x64.exe'
  const STEAM_FOLDER = 'C:\\Program Files (x86)\\Steam\\steamapps\\common\\Beach Buggy Racing 2\\'
  function gameRows() {
    const data = dashboard()
    data.appUsage = [
      {
        userId: 7,
        username: 'Kid',
        processName: 'Game_x64.exe',
        appName: 'Beach Buggy Racing 2',
        exePath: STEAM,
        windowTitle: 'Beach Buggy Racing 2: Island Adventure',
        minutes: 76,
        percentage: 80,
        ruleTarget: { matchType: 'folder', pattern: STEAM_FOLDER },
        ruleCategory: null,
      },
      {
        userId: 7,
        username: 'Kid',
        processName: 'Game_x64.exe',
        appName: 'OtherGame',
        exePath: 'C:\\Program Files\\Epic Games\\OtherGame\\Game_x64.exe',
        windowTitle: null,
        minutes: 10,
        percentage: 10,
        ruleTarget: { matchType: 'folder', pattern: 'C:\\Program Files\\Epic Games\\OtherGame\\' },
        ruleCategory: 'Video',
      },
      ...data.appUsage,
    ]
    return data
  }

  it('shows the App Name with the exe name and the path as a tooltip', async () => {
    mockFetch(routes({ 'GET /api/admin/dashboard': gameRows() }))
    render(<AdminApp version="" />)
    const cell = (await screen.findByText('Beach Buggy Racing 2')).closest('td')!
    expect(within(cell).getByText('Game_x64.exe').tagName).toBe('CODE')
    expect(cell).toHaveAttribute('title', t.exePathTooltip(STEAM))
    // Two games with the same exe name are two rows, each with its own category.
    expect(screen.getAllByText('Game_x64.exe')).toHaveLength(2)
    expect(screen.getByLabelText(t.assignCategory(t.appLabel('OtherGame', 'Game_x64.exe')))).toHaveValue('Video')
    expect(screen.getByLabelText(t.assignCategory(t.appLabel('Beach Buggy Racing 2', 'Game_x64.exe')))).toHaveValue('')
  })

  it('shows the exe name only for a row without an App Name', async () => {
    mockFetch(routes())
    render(<AdminApp version="" />)
    const cell = (await screen.findByText('roblox')).closest('td')!
    expect(cell.querySelector('strong')).toBeNull()
    expect(cell).toHaveAttribute('title', t.exePathTooltip(null))
    expect(screen.getByLabelText(t.assignCategory('roblox'))).toBeInTheDocument()
  })

  it('renders an App Name with markup as text', async () => {
    const data = gameRows()
    data.appUsage[0]!.appName = XSS
    data.appUsage[0]!.exePath = `C:\\${XSS}\\x.exe`
    mockFetch(routes({ 'GET /api/admin/dashboard': data }))
    const { container } = render(<AdminApp version="" />)
    expect(await screen.findByText(XSS)).toBeInTheDocument()
    expect(container.querySelector('img[src="x"]')).toBeNull()
  })

  it('assigns a Steam row with a folder rule for its game folder', async () => {
    const calls = mockFetch(routes({ 'GET /api/admin/dashboard': gameRows(), 'POST /api/admin/app-rules': { success: true, id: 9 } }))
    render(<AdminApp version="" />)
    await userEvent.selectOptions(await screen.findByLabelText(t.assignCategory(t.appLabel('Beach Buggy Racing 2', 'Game_x64.exe'))), 'Games')
    expect(last(calls, 'POST /api/admin/app-rules')?.body).toEqual({ matchType: 'folder', pattern: STEAM_FOLDER, category: 'Games' })
  })

  it('changes the existing rule with the same match type and pattern', async () => {
    const folderRule = { id: 12, matchType: 'folder' as const, pattern: 'C:\\Program Files\\Epic Games\\OtherGame\\', category: 'Video' as const, weekdayMinutes: 30, weekendMinutes: null, isDefault: false, blocked: false, defaultBrowser: false }
    const calls = mockFetch(routes({
      'GET /api/admin/dashboard': gameRows(),
      'GET /api/admin/app-rules': { rules: [...rules, folderRule] },
      'PUT /api/admin/app-rules/12': { success: true },
    }))
    render(<AdminApp version="" />)
    await userEvent.selectOptions(await screen.findByLabelText(t.assignCategory(t.appLabel('OtherGame', 'Game_x64.exe'))), 'Games')
    expect(last(calls, 'PUT /api/admin/app-rules/12')?.body).toEqual({
      matchType: 'folder', pattern: folderRule.pattern, category: 'Games', weekdayMinutes: 30, weekendMinutes: null,
    })
    expect(last(calls, 'POST /api/admin/app-rules')).toBeUndefined()
  })

  it('changes the file rule that decides the category of a Store row', async () => {
    // The host sends the deciding file rule as the target (app-identity, design D6): no new Package Rule.
    const data = dashboard()
    data.appUsage = [{
      userId: 7,
      username: 'Kid',
      processName: 'Minecraft.Windows.exe',
      appName: 'Minecraft',
      exePath: 'C:\\Program Files\\WindowsApps\\Microsoft.MinecraftUWP_1.21.4401.0_x64__8wekyb3d8bbwe\\Minecraft.Windows.exe',
      windowTitle: null,
      minutes: 30,
      percentage: 100,
      ruleTarget: { matchType: 'file', pattern: 'Minecraft.Windows.exe' },
      ruleCategory: 'Games',
    }]
    const fileRule = { id: 21, matchType: 'file' as const, pattern: 'Minecraft.Windows.exe', category: 'Games' as const, weekdayMinutes: null, weekendMinutes: null, isDefault: true, blocked: false, defaultBrowser: false }
    const calls = mockFetch(routes({
      'GET /api/admin/dashboard': data,
      'GET /api/admin/app-rules': { rules: [...rules, fileRule] },
      'PUT /api/admin/app-rules/21': { success: true },
    }))
    render(<AdminApp version="" />)
    const select = await screen.findByLabelText(t.assignCategory(t.appLabel('Minecraft', 'Minecraft.Windows.exe')))
    expect(select).toHaveValue('Games')
    await userEvent.selectOptions(select, 'Video')
    expect(last(calls, 'PUT /api/admin/app-rules/21')?.body).toEqual({
      matchType: 'file', pattern: 'Minecraft.Windows.exe', category: 'Video', weekdayMinutes: null, weekendMinutes: null,
    })
    expect(last(calls, 'POST /api/admin/app-rules')).toBeUndefined()
  })

  it('reloads the dashboard with the user and date filters', async () => {
    const calls = mockFetch(routes())
    render(<AdminApp version="" />)
    await userEvent.click(await screen.findByRole('button', { name: t.pastWeek }))
    await userEvent.click(screen.getByRole('button', { name: 'Kid' }))
    const query = last(calls, 'GET /api/admin/dashboard')!.search
    expect(query.get('range')).toBe('week')
    expect(query.get('user')).toBe('Kid')
  })

  it('requests a screen capture of a session', async () => {
    const calls = mockFetch(routes({ 'POST /api/admin/capture/request': { success: true } }))
    render(<AdminApp version="" />)
    const kidRow = (await screen.findByText(t.sessionLabel(2))).closest('tr')!
    await userEvent.click(within(kidRow).getByRole('button', { name: /Bildschirm/ }))
    expect(last(calls, 'POST /api/admin/capture/request')?.body).toEqual({ username: 'Kid', mode: 'single' })
  })

  it('shows the latest capture from the client-built URL', async () => {
    const capture = { id: 9, userId: 7, username: 'Kid', timestamp: '2026-11-26 15:00:00', width: 1920, height: 1080, fileSizeBytes: 204800, triggerType: 'MANUAL', url: 'javascript:alert(1)' }
    mockFetch(routes({ 'GET /api/admin/captures/latest': { capture }, 'GET /api/admin/captures/recent': { captures: [capture] } }))
    render(<AdminApp version="" />)
    const images = await screen.findAllByAltText(t.captureAlt)
    expect(images[0]).toHaveAttribute('src', '/api/admin/captures/9')
  })

  it('shows the blocked starts of the day below the App Rules', async () => {
    const start = { username: 'Kid', fileName: 'chrome.exe', exePath: 'C:\\Chrome\\chrome.exe', closedCount: 3, suspendedCount: 0, firstAt: '2026-11-26T14:00:00Z', lastAt: '2026-11-26T14:05:00Z' }
    mockFetch(routes({ 'GET /api/admin/blocked-starts': { date: '2026-11-26', starts: [start] } }))
    render(<AdminApp version="" />)
    const panel = await screen.findByRole('region', { name: new RegExp(t.blockedStartsTitle) })
    expect(await within(panel).findByText('chrome.exe')).toBeInTheDocument()
  })

  it('logs out and reloads the page', async () => {
    const calls = mockFetch(routes({ 'POST /api/admin/logout': () => new Response('', { status: 302 }) }))
    const assign = vi.fn()
    vi.stubGlobal('location', { ...window.location, assign })
    render(<AdminApp version="" />)
    await screen.findByText(t.sessionLabel(2))
    await userEvent.click(screen.getByRole('button', { name: `🚪 ${t.logout}` }))
    expect(last(calls, 'POST /api/admin/logout')).toBeDefined()
    expect(assign).toHaveBeenCalledWith('/admin')
  })
})
