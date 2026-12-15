import { act, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { setUnauthorizedHandler } from '../api/client'
import { t } from '../i18n'
import { categories, dashboard, rules, XSS } from '../test/fixtures'
import { mockFetch, type Call } from '../test/fetchMock'
import { AdminApp, DASHBOARD_REFRESH_MS } from './AdminApp'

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

function count(calls: Call[], key: string): number {
  return calls.filter((c) => `${c.method} ${c.path}` === key).length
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

async function kidTile() {
  return screen.findByRole('group', { name: t.childActionsLabel('Kid') })
}

describe('AdminApp', () => {
  beforeEach(() => setUnauthorizedHandler(vi.fn()))

  it('shows the tiles of the children, the sessions and the Grace Requests on the overview', async () => {
    mockFetch(routes())
    render(<AdminApp version="v1.6.0" />)
    const sessions = await screen.findByRole('region', { name: /Aktive Sitzungen/ })
    expect(await within(sessions).findByText('minecraft.exe — Minecraft')).toBeInTheDocument()
    expect(within(sessions).getByText(t.remaining(45, 120))).toBeInTheDocument()
    expect(within(sessions).getByText(t.adminBadge)).toBeInTheDocument()
    const requests = screen.getByRole('region', { name: /Anfragen/ })
    expect(within(requests).getByText('Hausaufgaben')).toBeInTheDocument()
    expect(within(requests).getByText(t.requestStatus('DECLINED'))).toBeInTheDocument()
    expect(screen.getByText('v1.6.0')).toBeInTheDocument()
    // The tile of the child: 75 of 120 minutes used, 45 left, active, the next Break after 33 more minutes of use.
    const tile = await screen.findByRole('article', { name: 'Kid' })
    expect(within(tile).getByText(t.overviewLeft(45))).toBeInTheDocument()
    expect(within(tile).getByText(new RegExp(t.overviewUsed(75)))).toBeInTheDocument()
    expect(within(tile).getByText(t.stateActive)).toBeInTheDocument()
    expect(await within(tile).findByText(t.nextBreakIn(33))).toBeInTheDocument()
    expect(within(tile).getByRole('meter')).toHaveAttribute('aria-valuenow', '75')
    // Only the overview: no card of another page.
    expect(screen.queryByRole('region', { name: new RegExp(t.breaksTitle) })).toBeNull()
    expect(screen.queryByText('roblox')).toBeNull()
  })

  it('shows a running Break in the tile and ends it after the confirmation', async () => {
    const endsAt = new Date(Date.now() + 5 * 60_000).toISOString()
    const calls = mockFetch(
      routes({
        'GET /api/admin/breaks': [
          { userId: 7, username: 'Kid', enabled: true, useMinutes: 45, breakMinutes: 10, continuousUseMinutes: 0, breakEndsAt: endsAt },
        ],
        'POST /api/admin/breaks/7/end': { ended: true },
      }),
    )
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(<AdminApp version="" />)
    const tile = await screen.findByRole('article', { name: 'Kid' })
    expect(await within(tile).findByText(/^Pause bis/)).toBeInTheDocument()
    await userEvent.click(within(await kidTile()).getByRole('button', { name: t.breakEnd }))
    expect(last(calls, 'POST /api/admin/breaks/7/end')).toBeDefined()
    expect(await screen.findByText(t.breakEnded('Kid'))).toBeInTheDocument()
  })

  it('shows the daily times and the Breaks on the page Zeiten & Pausen', async () => {
    openPage('zeiten')
    mockFetch(routes())
    render(<AdminApp version="" />)
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent(t.navTimes)
    expect(await screen.findByText(t.customDays(2))).toBeInTheDocument()
    const breaks = screen.getByRole('region', { name: new RegExp(t.breaksTitle) })
    expect(await within(breaks).findByText(t.breakUse(12, 45))).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: /Aktive Sitzungen/ })).toBeNull()
  })

  it('renders untrusted text as text, not as HTML', async () => {
    const data = dashboard()
    data.sessions[0]!.username = XSS
    data.requests[0]!.reason = XSS
    mockFetch(routes({ 'GET /api/admin/dashboard': data }))
    const { container } = render(<AdminApp version="" />)
    // The session, the tile and the Grace Request.
    expect((await screen.findAllByText(XSS)).length).toBeGreaterThanOrEqual(3)
    expect(container.querySelector('img[src="x"]')).toBeNull()
  })

  it('grants bonus minutes after the confirmation', async () => {
    const calls = mockFetch(routes({ 'POST /api/admin/grant': { success: true } }))
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(<AdminApp version="" />)
    await userEvent.click(within(await kidTile()).getByRole('button', { name: t.actionGrant(30) }))
    expect(last(calls, 'POST /api/admin/grant')?.body).toEqual({ userId: 7, minutes: 30 })
    // The same action in the row of the session.
    const kidRow = screen.getByText(t.sessionLabel(2)).closest('tr')!
    await userEvent.click(within(kidRow).getByRole('button', { name: t.actionGrant(15) }))
    expect(last(calls, 'POST /api/admin/grant')?.body).toEqual({ userId: 7, minutes: 15 })
  })

  it('does not grant when the parent cancels', async () => {
    const calls = mockFetch(routes())
    vi.spyOn(window, 'confirm').mockReturnValue(false)
    render(<AdminApp version="" />)
    await userEvent.click(within(await kidTile()).getByRole('button', { name: t.actionGrant(15) }))
    expect(last(calls, 'POST /api/admin/grant')).toBeUndefined()
  })

  it('approves a Grace Request with its minutes', async () => {
    const calls = mockFetch(routes({ 'POST /api/admin/resolve-request': { success: true } }))
    render(<AdminApp version="" />)
    await userEvent.click(await screen.findByRole('button', { name: t.approve }))
    expect(last(calls, 'POST /api/admin/resolve-request')?.body).toEqual({ requestId: 11, action: 'approve', minutes: 30 })
  })

  it('approves a Grace Request whose time does not fit with one button that names the end', async () => {
    const data = dashboard()
    data.requests[0]!.fitEnd = '20:15'
    const calls = mockFetch(routes({ 'GET /api/admin/dashboard': data, 'POST /api/admin/resolve-request': { success: true, todayEnd: '20:15' } }))
    render(<AdminApp version="" />)
    await userEvent.click(await screen.findByRole('button', { name: t.approveUntil('20:15') }))
    // bonus-moves-today-end: no extendEnd; the service moves the end itself.
    expect(last(calls, 'POST /api/admin/resolve-request')?.body).toEqual({ requestId: 11, action: 'approve', minutes: 30 })
    // No second approve button.
    expect(screen.queryByRole('button', { name: t.approve })).toBeNull()
    expect(await screen.findByText(t.todayMoved('Kid', '20:15'))).toBeInTheDocument()
  })

  it('names the moved end after a grant and loads the block Heute again', async () => {
    const today = { userId: 7, username: 'Kid', date: '2026-12-08', scheduleStart: '08:00', scheduleEnd: '20:00', normalEnd: '20:00', extended: false, breaksOff: false, breaksFeature: true }
    const calls = mockFetch(routes({
      'GET /api/admin/today': [today],
      'POST /api/admin/grant': { success: true, todayEnd: '20:30' },
    }))
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(<AdminApp version="" />)
    await screen.findByRole('group', { name: t.todayGroupLabel('Kid') })
    const loads = calls.filter((c) => c.method === 'GET' && c.path === '/api/admin/today').length
    await userEvent.click(within(await kidTile()).getByRole('button', { name: t.actionGrant(30) }))
    expect(await screen.findByText(t.todayMoved('Kid', '20:30'))).toBeInTheDocument()
    expect(calls.filter((c) => c.method === 'GET' && c.path === '/api/admin/today').length).toBeGreaterThan(loads)
  })

  it('shows the block Heute in the tile of a child and moves the end at once', async () => {
    const today = { userId: 7, username: 'Kid', date: '2026-12-08', scheduleStart: '08:00', scheduleEnd: '20:00', normalEnd: '20:00', extended: false, breaksOff: false, breaksFeature: true }
    const calls = mockFetch(routes({
      'GET /api/admin/today': [today],
      'POST /api/admin/today/7/bedtime': { ...today, scheduleEnd: '21:00', extended: true },
    }))
    render(<AdminApp version="" />)
    const block = await screen.findByRole('group', { name: t.todayGroupLabel('Kid') })
    expect(within(block).getByText(t.todayEnd('20:00'))).toBeInTheDocument()
    await userEvent.click(within(block).getByRole('button', { name: t.todayPlusLabel(60, 'Kid') }))
    expect(last(calls, 'POST /api/admin/today/7/bedtime')?.body).toEqual({ addMinutes: 60 })
    expect(await within(block).findByText(t.todayEnd('21:00'))).toBeInTheDocument()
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

  it('locks the session of a child from its tile', async () => {
    const calls = mockFetch(routes({ 'POST /api/admin/lock-session': { success: true } }))
    render(<AdminApp version="" />)
    await userEvent.click(within(await kidTile()).getByRole('button', { name: t.actionLock }))
    await userEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: t.lockConfirm }))
    expect(last(calls, 'POST /api/admin/lock-session')?.body).toMatchObject({ sessionId: 2 })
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
    openPage('nutzung')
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
    openPage('nutzung')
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
    openPage('nutzung')
    mockFetch(routes())
    render(<AdminApp version="" />)
    const cell = (await screen.findByText('roblox')).closest('td')!
    expect(cell.querySelector('strong')).toBeNull()
    expect(cell).toHaveAttribute('title', t.exePathTooltip(null))
    expect(screen.getByLabelText(t.assignCategory('roblox'))).toBeInTheDocument()
  })

  it('renders an App Name with markup as text', async () => {
    openPage('nutzung')
    const data = gameRows()
    data.appUsage[0]!.appName = XSS
    data.appUsage[0]!.exePath = `C:\\${XSS}\\x.exe`
    mockFetch(routes({ 'GET /api/admin/dashboard': data }))
    const { container } = render(<AdminApp version="" />)
    expect(await screen.findByText(XSS)).toBeInTheDocument()
    expect(container.querySelector('img[src="x"]')).toBeNull()
  })

  it('assigns a Steam row with a folder rule for its game folder', async () => {
    openPage('nutzung')
    const calls = mockFetch(routes({ 'GET /api/admin/dashboard': gameRows(), 'POST /api/admin/app-rules': { success: true, id: 9 } }))
    render(<AdminApp version="" />)
    await userEvent.selectOptions(await screen.findByLabelText(t.assignCategory(t.appLabel('Beach Buggy Racing 2', 'Game_x64.exe'))), 'Games')
    expect(last(calls, 'POST /api/admin/app-rules')?.body).toEqual({ matchType: 'folder', pattern: STEAM_FOLDER, category: 'Games' })
  })

  it('changes the existing rule with the same match type and pattern', async () => {
    openPage('nutzung')
    const folderRule = { id: 12, matchType: 'folder' as const, pattern: 'C:\\Program Files\\Epic Games\\OtherGame\\', category: 'Video' as const, weekdayMinutes: 30, weekendMinutes: null, isDefault: false, blocked: false, exception: 'inherit' as const, defaultBrowser: false }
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
    openPage('nutzung')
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
    const fileRule = { id: 21, matchType: 'file' as const, pattern: 'Minecraft.Windows.exe', category: 'Games' as const, weekdayMinutes: null, weekendMinutes: null, isDefault: true, blocked: false, exception: 'inherit' as const, defaultBrowser: false }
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
    openPage('nutzung')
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
    act(() => window.dispatchEvent(new HashChangeEvent('hashchange')))
    // The page "Bildschirm" opens and sends the capture.
    expect(await screen.findByRole('region', { name: new RegExp(t.capturesTitle) })).toBeInTheDocument()
    expect(window.location.hash).toBe('#/bildschirm')
    expect(last(calls, 'POST /api/admin/capture/request')?.body).toEqual({ username: 'Kid', mode: 'single' })
    expect(calls.filter((c) => c.path === '/api/admin/capture/request')).toHaveLength(1)
  })

  it('shows the latest capture from the client-built URL', async () => {
    openPage('bildschirm')
    const capture = { id: 9, userId: 7, username: 'Kid', timestamp: '2026-11-26 15:00:00', width: 1920, height: 1080, fileSizeBytes: 204800, triggerType: 'MANUAL', url: 'javascript:alert(1)' }
    mockFetch(routes({ 'GET /api/admin/captures/latest': { capture }, 'GET /api/admin/captures/recent': { captures: [capture] } }))
    render(<AdminApp version="" />)
    const images = await screen.findAllByAltText(t.captureAlt)
    expect(images[0]).toHaveAttribute('src', '/api/admin/captures/9')
  })

  it('shows the blocked starts of the day below the App Rules', async () => {
    openPage('apps')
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
    await userEvent.click(screen.getByRole('button', { name: t.logout }))
    expect(last(calls, 'POST /api/admin/logout')).toBeDefined()
    expect(assign).toHaveBeenCalledWith('/admin')
  })

  it('opens the pages of the sidebar, keeps the filter of Nutzung, and shows the settings and the update as pages', async () => {
    const calls = mockFetch(
      routes({
        'GET /api/admin/settings': { telegramConfigured: true },
        'GET /api/admin/update/check': {
          currentVersion: 'v1.7.0',
          latestVersion: '1.8.0',
          hasUpdate: true,
          releaseTitle: 'v1.8.0',
          releaseNotes: '',
          downloadUrl: null,
          error: null,
        },
      }),
    )
    render(<AdminApp version="" />)
    const nav = screen.getByRole('navigation', { name: t.navLabel })
    expect(within(nav).getAllByRole('link').map((a) => a.getAttribute('href'))).toEqual([
      '#/uebersicht',
      '#/zeiten',
      '#/bildschirm',
      '#/apps',
      '#/nutzung',
      '#/einstellungen',
      '#/update',
    ])
    await clickNav(t.navUsage)
    await userEvent.click(await screen.findByRole('button', { name: t.pastWeek }))
    await clickNav(t.navSettings)
    expect(await screen.findByRole('region', { name: t.settingsTitle })).toBeInTheDocument()
    expect(screen.queryByRole('dialog')).toBeNull()
    await clickNav(t.navUpdate)
    expect(await screen.findByText(t.updateNew)).toBeInTheDocument()
    // The update badge in the top bar after the check, on the other pages.
    await clickNav(t.navUsage)
    expect(screen.getByRole('link', { name: new RegExp(t.updateAvailableBadge('v1.8.0')) })).toHaveAttribute('href', '#/update')
    // The filter of Nutzung stays.
    await screen.findByText('roblox')
    expect(last(calls, 'GET /api/admin/dashboard')!.search.get('range')).toBe('week')
  })

  it('opens the overview for an unknown route', async () => {
    openPage('gibtsnicht')
    mockFetch(routes())
    render(<AdminApp version="" />)
    expect(await screen.findByRole('region', { name: /Aktive Sitzungen/ })).toBeInTheDocument()
    expect(window.location.hash).toBe('#/uebersicht')
    expect(screen.getByRole('link', { name: t.navOverview })).toHaveAttribute('aria-current', 'page')
  })

  describe('polling of the open page only', () => {
    afterEach(() => vi.useRealTimers())

    it('stops the dashboard poll of a page after the parent leaves it', async () => {
      vi.useFakeTimers({ shouldAdvanceTime: true })
      const calls = mockFetch(routes({ 'GET /api/admin/settings': { telegramConfigured: true } }))
      render(<AdminApp version="" />)
      await screen.findByRole('region', { name: /Aktive Sitzungen/ })
      await act(async () => {
        await vi.advanceTimersByTimeAsync(DASHBOARD_REFRESH_MS + 100)
      })
      const before = count(calls, 'GET /api/admin/dashboard')
      expect(before).toBeGreaterThanOrEqual(2)
      act(() => {
        window.location.hash = '#/einstellungen'
        window.dispatchEvent(new HashChangeEvent('hashchange'))
      })
      await screen.findByRole('region', { name: t.settingsTitle })
      await act(async () => {
        await vi.advanceTimersByTimeAsync(3 * DASHBOARD_REFRESH_MS)
      })
      expect(count(calls, 'GET /api/admin/dashboard')).toBe(before)
      expect(count(calls, 'GET /api/admin/breaks')).toBe(before)
    })

    it('loads no dashboard on the settings page', async () => {
      openPage('einstellungen')
      const calls = mockFetch(routes({ 'GET /api/admin/settings': { telegramConfigured: true } }))
      render(<AdminApp version="" />)
      await screen.findByRole('region', { name: t.settingsTitle })
      expect(count(calls, 'GET /api/admin/dashboard')).toBe(0)
      expect(count(calls, 'GET /api/admin/categories')).toBe(0)
      expect(count(calls, 'GET /api/admin/captures/latest')).toBe(0)
    })

    it('ends the watch mode when the parent leaves the page Bildschirm', async () => {
      openPage('bildschirm')
      const calls = mockFetch(routes({ 'POST /api/admin/capture/request': { success: true } }))
      render(<AdminApp version="" />)
      await userEvent.click(await screen.findByRole('button', { name: t.watchStart }))
      await screen.findByText(t.watchActive)
      await clickNav(t.navOverview)
      await screen.findByRole('region', { name: /Aktive Sitzungen/ })
      expect(last(calls, 'POST /api/admin/capture/request')?.body).toEqual({ username: 'Kid', mode: 'watch', enableWatch: false })
    })
  })
})
