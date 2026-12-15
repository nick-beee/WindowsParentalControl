import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { setUnauthorizedHandler } from '../api/client'
import type { AppRule, UpdateCheck } from '../api/types'
import { NoticeProvider } from '../components/notices'
import { t } from '../i18n'
import { SaveScope } from '../save/SaveScope'
import { json, mockFetch, type Call } from '../test/fetchMock'
import { categories, rules, schedule, XSS } from '../test/fixtures'
import { CategoriesPanel } from '../views/CategoriesPanel'
import { LOCK_DELAYS } from './LockDialog'
import { ScheduleDialog, applyPreset } from './ScheduleDialog'
import { SettingsPanel } from '../views/SettingsPanel'
import { UpdatePanel, releaseNoteLines } from '../views/UpdatePanel'

function last(calls: Call[], key: string): Call | undefined {
  return calls.filter((c) => `${c.method} ${c.path}` === key).at(-1)
}

beforeEach(() => setUnauthorizedHandler(vi.fn()))

describe('CategoriesPanel', () => {
  const exceptionOf = (pattern: string) => screen.getByLabelText(`${t.colException}: ${pattern}`)

  function renderPanel(shown: AppRule[] = rules) {
    const reload = vi.fn(async () => {})
    render(
      <NoticeProvider>
        <SaveScope>
          <CategoriesPanel categories={categories} rules={shown} loadError={null} reload={reload} reloadDashboard={vi.fn()} />
        </SaveScope>
      </NoticeProvider>,
    )
    return reload
  }

  it('saves a Category Limit; an empty field means no limit', async () => {
    const calls = mockFetch({ 'PUT /api/admin/categories': { success: true } })
    const reload = renderPanel()
    const weekday = screen.getByLabelText(`${t.categoryName('Games')} ${t.colWeekday}`)
    await userEvent.clear(weekday)
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(last(calls, 'PUT /api/admin/categories')?.body).toEqual({ category: 'Games', weekdayMinutes: null, weekendMinutes: 120 })
    expect(reload).toHaveBeenCalled()
  })

  it('does not let the parent limit System', () => {
    mockFetch({})
    renderPanel()
    expect(screen.getByLabelText(`${t.categoryName('System')} ${t.colWeekday}`)).toBeDisabled()
    expect(screen.getByText('Kid: 25 Min.')).toBeInTheDocument()
  })

  it('changes an App Rule with its App Limit', async () => {
    const calls = mockFetch({ 'PUT /api/admin/app-rules/3': { success: true } })
    renderPanel()
    await userEvent.selectOptions(screen.getByLabelText(`${t.colCategory}: Minecraft.exe`), 'Creative')
    await userEvent.type(screen.getByLabelText(`${t.colAppLimitWeekend}: Minecraft.exe`), '150')
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(last(calls, 'PUT /api/admin/app-rules/3')?.body).toEqual({
      matchType: 'file',
      pattern: 'Minecraft.exe',
      category: 'Creative',
      weekdayMinutes: 90,
      weekendMinutes: 150,
    })
  })

  it('shows the server error when a new rule is refused', async () => {
    mockFetch({ 'POST /api/admin/app-rules': () => new Response(JSON.stringify({ error: 'A rule for this file exists.' }), { status: 409 }) })
    renderPanel()
    await userEvent.type(screen.getByLabelText(t.colPattern), 'minecraft.exe')
    await userEvent.click(screen.getByRole('button', { name: /Regel hinzufügen/ }))
    expect(await screen.findByRole('alert')).toHaveTextContent('A rule for this file exists.')
  })

  it('saves a block with the other fields of the rule, not at once', async () => {
    const calls = mockFetch({ 'PUT /api/admin/app-rules/3': { success: true } })
    const reload = renderPanel()
    await userEvent.selectOptions(screen.getByLabelText(`${t.colCategory}: Minecraft.exe`), 'Creative')
    await userEvent.selectOptions(exceptionOf('Minecraft.exe'), 'block')
    // The exception is a field of the draft: the page sends nothing before the parent saves.
    expect(calls).toHaveLength(0)
    expect(screen.getByText(t.unsavedChanges(1))).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(last(calls, 'PUT /api/admin/app-rules/3')?.body).toEqual({
      matchType: 'file',
      pattern: 'Minecraft.exe',
      category: 'Creative',
      weekdayMinutes: 90,
      weekendMinutes: null,
      exception: 'block',
    })
    expect(reload).toHaveBeenCalled()
  })

  it('allows one browser while Browser stays blocked', async () => {
    const calls = mockFetch({ 'PUT /api/admin/app-rules/4': { success: true } })
    renderPanel()
    const select = exceptionOf('chrome.exe')
    expect(select).toHaveValue('inherit')
    const row = select.closest('tr')!
    expect(within(row).getByText(t.effectiveBlocked)).toBeInTheDocument()
    await userEvent.selectOptions(select, 'allow')
    expect(within(row).queryByText(t.effectiveBlocked)).toBeNull()
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(last(calls, 'PUT /api/admin/app-rules/4')?.body).toMatchObject({ pattern: 'chrome.exe', category: 'Browser', exception: 'allow' })
  })

  it('shows the server error when a block is refused, and the change stays in the draft', async () => {
    mockFetch({
      'PUT /api/admin/app-rules/5': () => new Response(JSON.stringify({ error: 'A System rule cannot be blocked.' }), { status: 400 }),
    })
    const reload = renderPanel()
    const select = exceptionOf('explorer.exe')
    await userEvent.selectOptions(select, 'block')
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(await screen.findByRole('alert')).toHaveTextContent(`${t.partRule('explorer.exe')}: A System rule cannot be blocked.`)
    expect(reload).not.toHaveBeenCalled()
    // "Verwerfen" drops the refused change.
    await userEvent.click(screen.getByRole('button', { name: t.discard }))
    expect(select).toHaveValue('inherit')
    expect(screen.queryByRole('region', { name: t.saveBarLabel })).toBeNull()
  })

  it('saves all changed parts with one click and names the part that the host refuses', async () => {
    const calls = mockFetch({
      'PUT /api/admin/categories': { success: true },
      'PUT /api/admin/app-rules/3': { success: true },
      'PUT /api/admin/app-rules/5': () => new Response(JSON.stringify({ error: 'A System rule cannot be blocked.' }), { status: 400 }),
    })
    renderPanel()
    await userEvent.clear(screen.getByLabelText(`${t.categoryName('Games')} ${t.colWeekday}`))
    await userEvent.type(screen.getByLabelText(`${t.colAppLimitWeekend}: Minecraft.exe`), '150')
    await userEvent.selectOptions(exceptionOf('explorer.exe'), 'block')
    expect(screen.getByText(t.unsavedChanges(3))).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(await screen.findByText(t.changesSavedPartly(2, 3))).toBeInTheDocument()
    expect(calls.filter((c) => c.method === 'PUT').map((c) => c.path)).toEqual([
      '/api/admin/categories',
      '/api/admin/app-rules/3',
      '/api/admin/app-rules/5',
    ])
    // Only the refused part stays.
    expect(screen.getByText(t.unsavedChanges(1))).toBeInTheDocument()
    expect(screen.getByRole('region', { name: t.saveBarLabel })).toHaveTextContent(t.partRule('explorer.exe'))
  })

  // category-allow-deny, design D13.
  const modeOf = (category: 'Games' | 'System' | 'Unknown' | 'Browser') => screen.getByLabelText(`${t.categoryName(category)} ${t.colMode}`)

  it('shows the mode of each category; System and Unknown are always allowed', () => {
    mockFetch({})
    renderPanel()
    expect(modeOf('Browser')).toHaveValue('blocked')
    expect(modeOf('Browser')).toBeEnabled()
    expect(modeOf('Games')).toHaveValue('allowed')
    for (const category of ['System', 'Unknown'] as const) {
      expect(modeOf(category)).toHaveValue('allowed')
      expect(modeOf(category)).toBeDisabled()
      expect(modeOf(category)).toHaveAttribute('title', t.modeLockedHint)
    }
  })

  it('saves a mode as its own part, and the badge of the rules follows the draft', async () => {
    const calls = mockFetch({ 'PUT /api/admin/categories/Games/mode': { success: true } })
    const reload = renderPanel()
    const row = exceptionOf('Minecraft.exe').closest('tr')!
    expect(within(row).queryByText(t.effectiveBlocked)).toBeNull()
    await userEvent.selectOptions(modeOf('Games'), 'blocked')
    expect(within(row).getByText(t.effectiveBlocked)).toBeInTheDocument()
    expect(calls).toHaveLength(0)
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(calls.map((c) => `${c.method} ${c.path}`)).toEqual(['PUT /api/admin/categories/Games/mode'])
    expect(last(calls, 'PUT /api/admin/categories/Games/mode')?.body).toEqual({ mode: 'blocked' })
    expect(reload).toHaveBeenCalled()
  })

  it('saves the exceptions before the modes', async () => {
    const calls = mockFetch({ 'PUT /api/admin/categories/Games/mode': { success: true }, 'PUT /api/admin/app-rules/3': { success: true } })
    renderPanel()
    await userEvent.selectOptions(modeOf('Games'), 'blocked')
    await userEvent.selectOptions(exceptionOf('Minecraft.exe'), 'allow')
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(calls.map((c) => c.path)).toEqual(['/api/admin/app-rules/3', '/api/admin/categories/Games/mode'])
  })

  it('shows each exception with its effect in a blocked category', () => {
    mockFetch({})
    const rule = (id: number, exception: AppRule['exception']): AppRule => ({ ...rules[1]!, id, pattern: `${exception}.exe`, exception })
    renderPanel([rule(21, 'inherit'), rule(22, 'allow'), rule(23, 'block')])
    const blocked = (['inherit', 'allow', 'block'] as const).map((x) => {
      expect(exceptionOf(`${x}.exe`)).toHaveDisplayValue(t.exceptionName(x))
      return within(exceptionOf(`${x}.exe`).closest('tr')!).queryByText(t.effectiveBlocked) !== null
    })
    expect(blocked).toEqual([true, false, true])
  })

  it('shows the 409 text of the server when an older PC cannot enforce a mode', async () => {
    const error = 'Der PC „Kinder-PC“ kennt die Kategorie-Modi noch nicht. Bitte aktualisiere ihn zuerst.'
    mockFetch({ 'PUT /api/admin/categories/Browser/mode': () => new Response(JSON.stringify({ error }), { status: 409 }) })
    renderPanel()
    await userEvent.selectOptions(modeOf('Browser'), 'allowed')
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(await screen.findByRole('alert')).toHaveTextContent(error)
    expect(modeOf('Browser')).toHaveValue('allowed') // the change stays in the draft
  })

  it('marks only the default browser rules with the badge, and shows the Edge PDF hint', () => {
    mockFetch({})
    renderPanel()
    const badges = screen.getAllByText((_, el) => !!el?.classList.contains('badge') && el.textContent === t.defaultBrowserBadge)
    expect(badges).toHaveLength(1)
    expect(badges[0]!.closest('tr')).toHaveTextContent('chrome.exe')
    expect(screen.getByText(t.edgePdfHint)).toBeInTheDocument()
  })

  it('adds a new rule with the exception "Immer sperren"', async () => {
    const calls = mockFetch({ 'POST /api/admin/app-rules': { success: true, id: 9 } })
    renderPanel()
    await userEvent.type(screen.getByLabelText(t.colPattern), 'game2.exe')
    await userEvent.selectOptions(screen.getByLabelText(t.colException), 'block')
    await userEvent.click(screen.getByRole('button', { name: /Regel hinzufügen/ }))
    expect(last(calls, 'POST /api/admin/app-rules')?.body).toMatchObject({ pattern: 'game2.exe', exception: 'block' })
    expect(screen.getByLabelText(t.colException)).toHaveValue('inherit')
  })

  // store-package-rules, design D8: a Package Rule shows as a Store app. Since category-allow-deny it can have each exception.
  const widgets = 'MicrosoftWindows.Client.WebExperience_cw5n1h2txyewy'

  it('shows a Package Rule as a Store app with an exception', () => {
    mockFetch({})
    renderPanel()
    const row = screen.getByText(widgets).closest('tr')!
    expect(within(row).getByText(t.matchPackage)).toBeInTheDocument()
    expect(exceptionOf(widgets)).toHaveValue('inherit')
  })

  it('changes the category of a Package Rule with its match type', async () => {
    const calls = mockFetch({ 'PUT /api/admin/app-rules/6': { success: true } })
    renderPanel()
    await userEvent.selectOptions(screen.getByLabelText(`${t.colCategory}: ${widgets}`), 'Unknown')
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(last(calls, 'PUT /api/admin/app-rules/6')?.body).toEqual({
      matchType: 'package',
      pattern: widgets,
      category: 'Unknown',
      weekdayMinutes: null,
      weekendMinutes: null,
    })
  })

  it('adds a Package Rule with a block', async () => {
    const calls = mockFetch({ 'POST /api/admin/app-rules': { success: true, id: 10 } })
    renderPanel()
    await userEvent.selectOptions(screen.getByLabelText(t.colType), 'package')
    await userEvent.selectOptions(screen.getByLabelText(t.colException), 'block')
    expect(screen.getByLabelText(t.colPattern)).toHaveAttribute('placeholder', t.packagePlaceholder)
    await userEvent.type(screen.getByLabelText(t.colPattern), 'Microsoft.MinecraftUWP_8wekyb3d8bbwe')
    await userEvent.click(screen.getByRole('button', { name: /Regel hinzufügen/ }))
    expect(last(calls, 'POST /api/admin/app-rules')?.body).toEqual({
      matchType: 'package',
      pattern: 'Microsoft.MinecraftUWP_8wekyb3d8bbwe',
      category: 'Games',
      weekdayMinutes: null,
      weekendMinutes: null,
      exception: 'block',
    })
  })

  it('deletes a rule after the confirmation', async () => {
    const calls = mockFetch({ 'DELETE /api/admin/app-rules/3': { success: true } })
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    renderPanel()
    await userEvent.click(screen.getByRole('button', { name: t.deleteRule('Minecraft.exe') }))
    expect(last(calls, 'DELETE /api/admin/app-rules/3')).toBeDefined()
  })
})

describe('ScheduleDialog', () => {
  it('applies the school preset to Monday to Friday only', () => {
    const days = applyPreset(schedule.days, 'school', { minutes: '120', start: '08:00', end: '20:00' })
    expect(days.filter((d) => d.isCustom).map((d) => d.dayOfWeek)).toEqual([1, 2, 3, 4, 5])
    expect(days[0]).toMatchObject({ dailyMinutes: 90, scheduleStart: '15:00', scheduleEnd: '20:00' })
  })

  it('shows German day names and saves the week', async () => {
    const calls = mockFetch({ 'GET /api/admin/schedule': schedule, 'POST /api/admin/schedule': { success: true } })
    const onSaved = vi.fn()
    render(
      <NoticeProvider>
        <ScheduleDialog userId={7} username="Kid" onClose={vi.fn()} onSaved={onSaved} />
      </NoticeProvider>,
    )
    expect(await screen.findByText('Montag')).toBeInTheDocument()
    expect(screen.getByText('2026-12-24')).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: /Wochenende/ }))
    await userEvent.click(screen.getByRole('button', { name: /Zeitplan speichern/ }))
    const body = last(calls, 'POST /api/admin/schedule')?.body as { days: { dayOfWeek: number; isCustom: boolean }[] }
    expect(body).toMatchObject({ userId: 7, baseDailyMinutes: 120, baseScheduleStart: '08:00', baseScheduleEnd: '20:00' })
    expect(body.days.filter((d) => d.isCustom).map((d) => d.dayOfWeek)).toEqual([6, 0])
    expect(onSaved).toHaveBeenCalled()
  })

  it('refuses a window that ends before it starts', async () => {
    const calls = mockFetch({ 'GET /api/admin/schedule': schedule })
    render(
      <NoticeProvider>
        <ScheduleDialog userId={7} username="Kid" onClose={vi.fn()} onSaved={vi.fn()} />
      </NoticeProvider>,
    )
    const end = await screen.findByLabelText(t.baseEnd)
    await userEvent.clear(end)
    await userEvent.type(end, '07:00')
    await userEvent.click(screen.getByRole('button', { name: /Zeitplan speichern/ }))
    expect(screen.getByRole('alert')).toHaveTextContent(t.invalidBaseWindow)
    expect(last(calls, 'POST /api/admin/schedule')).toBeUndefined()
  })

  it('adds a schedule exception', async () => {
    const calls = mockFetch({ 'GET /api/admin/schedule': schedule, 'POST /api/admin/schedule-exception': { success: true } })
    render(
      <NoticeProvider>
        <ScheduleDialog userId={7} username="Kid" onClose={vi.fn()} onSaved={vi.fn()} />
      </NoticeProvider>,
    )
    const date = await screen.findByLabelText(t.exceptionDate)
    await userEvent.clear(date)
    await userEvent.type(date, '2026-12-31')
    await userEvent.click(screen.getByRole('button', { name: /Ausnahme hinzufügen/ }))
    expect(last(calls, 'POST /api/admin/schedule-exception')?.body).toEqual({
      userId: 7,
      date: '2026-12-31',
      dailyMinutes: 120,
      scheduleStart: '08:00',
      scheduleEnd: '22:00',
    })
  })
})

describe('UpdatePanel (page Update)', () => {
  const update: UpdateCheck = {
    currentVersion: 'v1.6.0',
    latestVersion: '1.7.0',
    hasUpdate: true,
    releaseTitle: 'v1.7.0',
    releaseNotes: `## What's Changed\n* feat: new ${XSS}\n\n**Full Changelog**: x`,
    downloadUrl: 'https://example.invalid/setup.exe',
    error: null,
  }

  it('formats the release notes as plain lines', () => {
    expect(releaseNoteLines(update.releaseNotes)).toEqual([`• feat: new ${XSS}`])
  })

  it('shows the new version and installs it without a request body', async () => {
    const calls = mockFetch({ 'GET /api/admin/update/check': update, 'POST /api/admin/update/apply': { success: true, message: 'läuft' } })
    const onChecked = vi.fn()
    const { container } = render(
      <NoticeProvider>
        <UpdatePanel onChecked={onChecked} />
      </NoticeProvider>,
    )
    expect(await screen.findByText(`• feat: new ${XSS}`)).toBeInTheDocument()
    expect(container.ownerDocument.querySelector('img[src="x"]')).toBeNull()
    expect(onChecked).toHaveBeenCalledWith(update)
    await userEvent.click(screen.getByRole('button', { name: /installieren/ }))
    expect(last(calls, 'POST /api/admin/update/apply')?.body).toBeUndefined()
  })

  it('shows the error of the check', async () => {
    mockFetch({ 'GET /api/admin/update/check': { ...update, hasUpdate: false, error: 'GitHub nicht erreichbar' } })
    render(
      <NoticeProvider>
        <UpdatePanel onChecked={vi.fn()} />
      </NoticeProvider>,
    )
    expect(await screen.findByText(t.updateFailed('GitHub nicht erreichbar'))).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /installieren/ })).toBeNull()
  })
})

describe('SettingsPanel (page Einstellungen)', () => {
  it('loads and saves the settings', async () => {
    const calls = mockFetch({
      'GET /api/admin/settings': {
        telegramConfigured: false,
        telegramNotifySignIn: true,
        telegramNotifySignOut: false,
        telegramNotifyAdminLogon: true,
        promptResponsePresets: 'Ja\nNein',
        msgCategoryWarn: 'Noch {minutes} Minuten {name}',
        msgCategorySuspended: '{name} pausiert',
        telegramNotifyBreak: false,
        msgBreakWarn: 'In {minutes} Minuten ist Pause.',
        msgBreakStart: 'Pause bis {break_end}',
        msgBreakRunning: 'Noch {minutes} Minuten bis {break_end}',
        msgProgramBlocked: '{name} ist gesperrt.',
        notifyBlockedTelegram: true,
        probeLocksEnforced: false,
        probeWouldLockEvents: 4,
        maxDailyRequests: 1,
        alertIntervals: '15,5,1',
        languagePreset: 'de',
      },
      'POST /api/admin/settings': { success: true },
    })
    render(
      <NoticeProvider>
        <SettingsPanel />
      </NoticeProvider>,
    )
    const dialog = await screen.findByRole('region', { name: t.settingsTitle })
    expect(await within(dialog).findByText(/Telegram sind noch nicht eingerichtet/)).toBeInTheDocument()
    await userEvent.click(within(dialog).getByLabelText(t.notifySignOut))
    await userEvent.click(within(dialog).getByLabelText(t.notifyBreak))
    const start = within(dialog).getByLabelText(t.msgBreakStartLabel)
    await userEvent.clear(start)
    await userEvent.type(start, 'Pause bis {{break_end} Uhr')
    await userEvent.click(within(dialog).getByLabelText(t.notifyBlockedTelegram))
    expect(within(dialog).getByText(t.probeWouldLockEvents(4))).toBeInTheDocument()
    await userEvent.click(within(dialog).getByLabelText(t.probeLocksEnforced))
    const blockedText = within(dialog).getByLabelText(t.msgProgramBlockedLabel)
    await userEvent.clear(blockedText)
    await userEvent.type(blockedText, '{{name} ist hier gesperrt.')
    // server-settings-editor (#100): the request limit, the warning intervals and the Language Preset.
    const maxRequests = within(dialog).getByLabelText(t.maxDailyRequestsLabel)
    expect(maxRequests).toHaveValue(1)
    await userEvent.clear(maxRequests)
    await userEvent.type(maxRequests, '3')
    const alerts = within(dialog).getByLabelText(t.alertIntervalsLabel)
    await userEvent.clear(alerts)
    await userEvent.type(alerts, '10,2')
    const language = within(dialog).getByLabelText(t.languagePresetLabel)
    expect(within(language).getAllByRole('option').map((o) => o.textContent)).toEqual(['Deutsch', 'Englisch'])
    await userEvent.selectOptions(language, 'en')
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(last(calls, 'POST /api/admin/settings')?.body).toEqual({
      telegramNotifySignIn: true,
      telegramNotifySignOut: true,
      telegramNotifyAdminLogon: true,
      promptResponsePresets: 'Ja\nNein',
      msgCategoryWarn: 'Noch {minutes} Minuten {name}',
      msgCategorySuspended: '{name} pausiert',
      telegramNotifyBreak: true,
      msgBreakWarn: 'In {minutes} Minuten ist Pause.',
      msgBreakStart: 'Pause bis {break_end} Uhr',
      msgBreakRunning: 'Noch {minutes} Minuten bis {break_end}',
      msgProgramBlocked: '{name} ist hier gesperrt.',
      notifyBlockedTelegram: false,
      probeLocksEnforced: true,
      maxDailyRequests: 3,
      alertIntervals: '10,2',
      languagePreset: 'en',
    })
    expect(await screen.findByText(t.changesSaved(1))).toBeInTheDocument()
  })

  it('uses the values of the service for a host that does not send the three values', async () => {
    const calls = mockFetch({
      'GET /api/admin/settings': { telegramConfigured: true, telegramNotifySignIn: true, telegramNotifySignOut: true, telegramNotifyAdminLogon: true },
      'POST /api/admin/settings': { success: true },
    })
    render(
      <NoticeProvider>
        <SettingsPanel />
      </NoticeProvider>,
    )
    const dialog = await screen.findByRole('region', { name: t.settingsTitle })
    expect(await within(dialog).findByLabelText(t.maxDailyRequestsLabel)).toHaveValue(1)
    expect(within(dialog).getByLabelText(t.alertIntervalsLabel)).toHaveValue('15,5,1')
    expect(within(dialog).getByLabelText(t.languagePresetLabel)).toHaveValue('de')
    // Without a change the page has no save bar.
    expect(screen.queryByRole('button', { name: t.save })).toBeNull()
    await userEvent.click(within(dialog).getByLabelText(t.notifyBreak))
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(last(calls, 'POST /api/admin/settings')?.body).toMatchObject({ maxDailyRequests: 1, alertIntervals: '15,5,1', languagePreset: 'de' })
  })

  it.each([['-1'], ['101'], ['']])('does not send the request limit %s', async (typed) => {
    const calls = mockFetch({
      'GET /api/admin/settings': { telegramConfigured: true, maxDailyRequests: 2, alertIntervals: '', languagePreset: 'en' },
      'POST /api/admin/settings': { success: true },
    })
    render(
      <NoticeProvider>
        <SettingsPanel />
      </NoticeProvider>,
    )
    const dialog = await screen.findByRole('region', { name: t.settingsTitle })
    const maxRequests = await within(dialog).findByLabelText(t.maxDailyRequestsLabel)
    await userEvent.clear(maxRequests)
    if (typed) await userEvent.type(maxRequests, typed)
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(await screen.findByRole('alert')).toHaveTextContent(t.maxDailyRequestsInvalid)
    expect(last(calls, 'POST /api/admin/settings')).toBeUndefined()
  })

  it('shows the error of the host for bad warning intervals', async () => {
    mockFetch({
      'GET /api/admin/settings': { telegramConfigured: true, maxDailyRequests: 1, alertIntervals: '15,5,1', languagePreset: 'de' },
      'POST /api/admin/settings': () => json({ error: 'Die Warnzeiten sind nicht gültig.' }, 400),
    })
    render(
      <NoticeProvider>
        <SettingsPanel />
      </NoticeProvider>,
    )
    const dialog = await screen.findByRole('region', { name: t.settingsTitle })
    const alerts = await within(dialog).findByLabelText(t.alertIntervalsLabel)
    await userEvent.clear(alerts)
    await userEvent.type(alerts, 'abc')
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(await screen.findByText(/Die Warnzeiten sind nicht gültig/)).toBeInTheDocument()
  })
})

it('offers only lock delays that the service accepts (5 to 60 seconds)', () => {
  expect(LOCK_DELAYS.every((s) => s >= 5 && s <= 60)).toBe(true)
})
