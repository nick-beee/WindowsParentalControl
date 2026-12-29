import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createApi, setUnauthorizedHandler } from '../api/client'
import { ApiProvider } from '../api/context'
import type { BreakStatus, CategoryBreakItem, CategoryBreakUser } from '../api/types'
import { NoticeProvider } from '../components/notices'
import { breakPlanText, clockTime } from '../format'
import { t } from '../i18n'
import { json, mockFetch, type Call } from '../test/fetchMock'
import { XSS } from '../test/fixtures'
import { SaveScope } from '../save/SaveScope'
import { BreaksCard } from './BreaksCard'

const END = '2026-11-26T14:40:00.0000000Z'

function item(overrides: Partial<BreakStatus> = {}): BreakStatus {
  return {
    userId: 7,
    username: 'Kid',
    enabled: true,
    useMinutes: 45,
    breakMinutes: 10,
    continuousUseMinutes: 31,
    breakEndsAt: null,
    ...overrides,
  }
}

function last(calls: Call[], key: string): Call | undefined {
  return calls.filter((c) => `${c.method} ${c.path}` === key).at(-1)
}

function renderCard(tick = 0) {
  return render(
    <NoticeProvider>
      <SaveScope>
        <BreaksCard tick={tick} />
      </SaveScope>
    </NoticeProvider>,
  )
}

beforeEach(() => setUnauthorizedHandler(vi.fn()))

describe('BreaksCard', () => {
  it('shows the rule and the Continuous Use of each Restricted User', async () => {
    mockFetch({ 'GET /api/admin/breaks': [item()] })
    renderCard()
    const card = await screen.findByRole('region', { name: new RegExp(t.breaksTitle) })
    expect(await within(card).findByText(t.breakUse(31, 45))).toBeInTheDocument()
    expect(within(card).getByLabelText(t.breakOnLabel('Kid'))).toBeChecked()
    expect(within(card).getByLabelText(t.useMinutesLabel('Kid'))).toHaveValue(45)
    expect(within(card).getByLabelText(t.breakMinutesLabel('Kid'))).toHaveValue(10)
    expect(within(card).queryByRole('button', { name: t.breakEndLabel('Kid') })).toBeNull()
  })

  it('shows a running Break with its local end time and an end button', async () => {
    mockFetch({ 'GET /api/admin/breaks': [item({ continuousUseMinutes: 0, breakEndsAt: END })] })
    renderCard()
    expect(await screen.findByText(new RegExp(t.breakRunning(clockTime(END))))).toBeInTheDocument()
    expect(screen.getByRole('button', { name: t.breakEndLabel('Kid') })).toBeInTheDocument()
  })

  it('marks a rule that is off for today only', async () => {
    mockFetch({ 'GET /api/admin/breaks': [item({ offToday: true })] })
    renderCard()
    expect(await screen.findByText(t.offTodayBadge)).toBeInTheDocument()
    // The stored rule stays on.
    expect(screen.getByLabelText(t.breakOnLabel('Kid'))).toBeChecked()
  })

  it('shows a rule that is off', async () => {
    mockFetch({ 'GET /api/admin/breaks': [item({ enabled: false })] })
    renderCard()
    expect(await screen.findByText(t.breakOff)).toBeInTheDocument()
    expect(screen.getByLabelText(t.breakOnLabel('Kid'))).not.toBeChecked()
  })

  it('saves the rule with all three fields', async () => {
    const calls = mockFetch({
      'GET /api/admin/breaks': [item()],
      'PUT /api/admin/breaks/7': item({ useMinutes: 30, breakMinutes: 5, enabled: false }),
    })
    renderCard()
    const useField = await screen.findByLabelText(t.useMinutesLabel('Kid'))
    await userEvent.clear(useField)
    await userEvent.type(useField, '30')
    const breakField = screen.getByLabelText(t.breakMinutesLabel('Kid'))
    await userEvent.clear(breakField)
    await userEvent.type(breakField, '5')
    await userEvent.click(screen.getByLabelText(t.breakOnLabel('Kid')))
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(last(calls, 'PUT /api/admin/breaks/7')?.body).toEqual({ enabled: false, useMinutes: 30, breakMinutes: 5 })
    expect(await screen.findByText(t.changesSaved(1))).toBeInTheDocument()
    expect(calls.filter((c) => c.method === 'GET').length).toBeGreaterThanOrEqual(2)
  })

  it('sends no request for a value out of range', async () => {
    const calls = mockFetch({ 'GET /api/admin/breaks': [item()] })
    renderCard()
    const useField = await screen.findByLabelText(t.useMinutesLabel('Kid'))
    await userEvent.clear(useField)
    await userEvent.type(useField, '5')
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(await screen.findByRole('alert')).toHaveTextContent(t.breakRangeError(10, 240, 5, 120))
    expect(calls.some((c) => c.method === 'PUT')).toBe(false)
  })

  it('shows the error text of the server if the PUT fails', async () => {
    mockFetch({
      'GET /api/admin/breaks': [item()],
      'PUT /api/admin/breaks/7': () => json({ error: 'Die Nutzungszeit muss 10 bis 240 Minuten haben' }, 400),
    })
    renderCard()
    await userEvent.click(await screen.findByLabelText(t.breakOnLabel('Kid')))
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent(`${t.partBreak('Kid')}: Die Nutzungszeit muss 10 bis 240 Minuten haben`)
    // The refused part stays in the draft and in the bar.
    expect(screen.getByText(t.unsavedChanges(1))).toBeInTheDocument()
    expect(screen.getByLabelText(t.breakOnLabel('Kid'))).not.toBeChecked()
  })

  it('ends a running Break after the confirmation', async () => {
    let running = true
    const calls = mockFetch({
      'GET /api/admin/breaks': () => json([item({ continuousUseMinutes: 0, breakEndsAt: running ? END : null })]),
      'POST /api/admin/breaks/7/end': () => {
        running = false
        return json({ ended: true })
      },
    })
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true)
    renderCard()
    await userEvent.click(await screen.findByRole('button', { name: t.breakEndLabel('Kid') }))
    expect(confirm).toHaveBeenCalledWith(t.confirmEndBreak('Kid'))
    expect(last(calls, 'POST /api/admin/breaks/7/end')).toBeDefined()
    expect(await screen.findByText(t.breakEnded('Kid'))).toBeInTheDocument()
    expect(await screen.findByText(t.breakUse(0, 45))).toBeInTheDocument()
  })

  it('sends nothing if the parent cancels the confirmation', async () => {
    const calls = mockFetch({ 'GET /api/admin/breaks': [item({ breakEndsAt: END })] })
    vi.spyOn(window, 'confirm').mockReturnValue(false)
    renderCard()
    await userEvent.click(await screen.findByRole('button', { name: t.breakEndLabel('Kid') }))
    expect(calls.some((c) => c.method === 'POST')).toBe(false)
  })

  it('says so if the Break already ended (409)', async () => {
    mockFetch({
      'GET /api/admin/breaks': [item({ breakEndsAt: END })],
      'POST /api/admin/breaks/7/end': () => json({ error: 'Bei diesem Benutzer läuft keine Pause.' }, 409),
    })
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    renderCard()
    await userEvent.click(await screen.findByRole('button', { name: t.breakEndLabel('Kid') }))
    expect(await screen.findByText(t.breakNotRunning)).toBeInTheDocument()
  })

  it('loads the state again when the tick changes', async () => {
    const calls = mockFetch({ 'GET /api/admin/breaks': [item()] })
    const view = renderCard(0)
    await screen.findByText(t.breakUse(31, 45))
    view.rerender(
      <NoticeProvider>
        <SaveScope>
          <BreaksCard tick={1} />
        </SaveScope>
      </NoticeProvider>,
    )
    await vi.waitFor(() => expect(calls.filter((c) => c.path === '/api/admin/breaks').length).toBe(2))
  })

  it('shows a load error and an empty list', async () => {
    mockFetch({ 'GET /api/admin/breaks': () => json({ error: 'kaputt' }, 500) })
    renderCard()
    expect(await screen.findByText(`${t.breaksLoadFailed} kaputt`)).toBeInTheDocument()
  })

  it('renders the user name as text, not as HTML', async () => {
    mockFetch({ 'GET /api/admin/breaks': [item({ username: XSS })] })
    const { container } = renderCard()
    expect(await screen.findByText(XSS)).toBeInTheDocument()
    expect(container.querySelector('img[src="x"]')).toBeNull()
  })
})

describe('clockTime', () => {
  it('formats the local time as HH:mm', () => {
    const local = new Date(2026, 10, 26, 9, 5)
    expect(clockTime(local.toISOString())).toBe('09:05')
  })

  it('reads the 7 digits after the seconds that .NET sends', () => {
    const local = new Date(2026, 10, 26, 14, 40)
    expect(clockTime(local.toISOString().replace(/\.\d{3}Z$/, '.1234567Z'))).toBe('14:40')
  })
})

// ── category-breaks, task 7.1 ──

function categoryItem(overrides: Partial<CategoryBreakItem> = {}): CategoryBreakItem {
  return { category: 'Games', enabled: true, useMinutes: 60, breakMinutes: 15, playMinutes: 12, breakEndsAt: null, ...overrides }
}

function categoryUser(categories: CategoryBreakItem[], overrides: Partial<CategoryBreakUser> = {}): CategoryBreakUser {
  return { userId: 7, username: 'Kid', deviceSupported: true, categories, ...overrides }
}

describe('Category Breaks in the card "Pausen"', () => {
  const games = t.categoryName('Games')

  it('shows a row per category with the play time and the form values of a category without a rule', async () => {
    mockFetch({
      'GET /api/admin/breaks': [item()],
      'GET /api/admin/category-breaks': [
        categoryUser([categoryItem(), categoryItem({ category: 'Video', enabled: false, useMinutes: 45, breakMinutes: 10, playMinutes: 0 })]),
      ],
    })
    renderCard()
    const section = await screen.findByRole('group', { name: t.categoryBreaksTitle })
    expect(await within(section).findByText(t.categoryBreakPlay(12, 60))).toBeInTheDocument()
    expect(within(section).getByLabelText(t.categoryBreakOnLabel(games, 'Kid'))).toBeChecked()
    expect(within(section).getByLabelText(t.categoryBreakOnLabel(t.categoryName('Video'), 'Kid'))).not.toBeChecked()
    expect(within(section).getByLabelText(t.categoryBreakUseLabel(t.categoryName('Video'), 'Kid'))).toHaveValue(45)
    expect(within(section).queryByRole('button', { name: t.categoryBreakEndLabel(games, 'Kid') })).toBeNull()
  })

  it('saves a Games break with the three fields', async () => {
    // Spec scenario "Parent sets a Games break".
    const calls = mockFetch({
      'GET /api/admin/breaks': [item()],
      'GET /api/admin/category-breaks': [categoryUser([categoryItem({ enabled: false, useMinutes: 45, breakMinutes: 10 })])],
      'PUT /api/admin/category-breaks/7/Games': categoryItem(),
    })
    renderCard()
    const useField = await screen.findByLabelText(t.categoryBreakUseLabel(games, 'Kid'))
    await userEvent.clear(useField)
    await userEvent.type(useField, '60')
    const breakField = screen.getByLabelText(t.categoryBreakMinutesLabel(games, 'Kid'))
    await userEvent.clear(breakField)
    await userEvent.type(breakField, '15')
    await userEvent.click(screen.getByLabelText(t.categoryBreakOnLabel(games, 'Kid')))
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(last(calls, 'PUT /api/admin/category-breaks/7/Games')?.body).toEqual({ enabled: true, useMinutes: 60, breakMinutes: 15 })
    expect(await screen.findByText(t.changesSaved(1))).toBeInTheDocument()
  })

  it('sends no request for a value out of range', async () => {
    const calls = mockFetch({
      'GET /api/admin/breaks': [item()],
      'GET /api/admin/category-breaks': [categoryUser([categoryItem()])],
    })
    renderCard()
    const breakField = await screen.findByLabelText(t.categoryBreakMinutesLabel(games, 'Kid'))
    await userEvent.clear(breakField)
    await userEvent.type(breakField, '3')
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(await screen.findByRole('alert')).toHaveTextContent(t.breakRangeError(10, 240, 5, 120))
    expect(calls.some((c) => c.method === 'PUT')).toBe(false)
  })

  it('ends a running Games break after the confirmation', async () => {
    // Spec scenario "Parent ends a Games break".
    let running = true
    const calls = mockFetch({
      'GET /api/admin/breaks': [item()],
      'GET /api/admin/category-breaks': () => json([categoryUser([categoryItem({ playMinutes: 0, breakEndsAt: running ? END : null })])]),
      'POST /api/admin/category-breaks/7/Games/end': () => {
        running = false
        return json({ ended: true })
      },
    })
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(true)
    renderCard()
    expect(await screen.findByText(new RegExp(t.categoryBreakRunning(clockTime(END))))).toBeInTheDocument()
    await userEvent.click(screen.getByRole('button', { name: t.categoryBreakEndLabel(games, 'Kid') }))
    expect(confirm).toHaveBeenCalledWith(t.confirmEndCategoryBreak(games, 'Kid'))
    expect(last(calls, 'POST /api/admin/category-breaks/7/Games/end')).toBeDefined()
    expect(await screen.findByText(t.categoryBreakEnded(games, 'Kid'))).toBeInTheDocument()
  })

  it('names the end button of a Category Break apart from the one of the session Break (#136)', async () => {
    mockFetch({
      'GET /api/admin/breaks': [item({ continuousUseMinutes: 0, breakEndsAt: END })],
      'GET /api/admin/category-breaks': [categoryUser([categoryItem({ breakEndsAt: END })])],
    })
    renderCard()
    const sessionEnd = await screen.findByRole('button', { name: t.breakEndLabel('Kid') })
    const categoryEnd = await screen.findByRole('button', { name: t.categoryBreakEndLabel(games, 'Kid') })
    expect(sessionEnd).toHaveTextContent(t.breakEnd)
    expect(categoryEnd).toHaveTextContent('Pause für Spiele beenden')
    expect(categoryEnd.textContent).not.toBe(sessionEnd.textContent)
  })

  it('says so if the Category Break already ended (409)', async () => {
    mockFetch({
      'GET /api/admin/breaks': [item()],
      'GET /api/admin/category-breaks': [categoryUser([categoryItem({ breakEndsAt: END })])],
      'POST /api/admin/category-breaks/7/Games/end': () => json({ error: 'Für diese Kategorie läuft keine Pause.' }, 409),
    })
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    renderCard()
    await userEvent.click(await screen.findByRole('button', { name: t.categoryBreakEndLabel(games, 'Kid') }))
    expect(await screen.findByText(t.categoryBreakNotRunning)).toBeInTheDocument()
  })

  it('on the server: a PC without the feature shows the text and cannot turn a rule on', async () => {
    // Spec scenario "Older PC selected".
    const calls = mockFetch({
      'GET /api/admin/devices/dev-1/breaks': [item()],
      'GET /api/admin/devices/dev-1/category-breaks': [categoryUser([categoryItem({ enabled: false })], { deviceSupported: false })],
      'PUT /api/admin/devices/dev-1/category-breaks/7/Games': categoryItem({ enabled: false }),
    })
    render(
      <ApiProvider value={createApi('/api/admin/devices/dev-1')} host="server">
        <NoticeProvider>
          <SaveScope>
            <BreaksCard tick={0} />
          </SaveScope>
        </NoticeProvider>
      </ApiProvider>,
    )
    expect(await screen.findByText(new RegExp(t.categoryBreakUnsupported))).toBeInTheDocument()
    const box = screen.getByLabelText(t.categoryBreakOnLabel(games, 'Kid'))
    expect(box).toBeDisabled()
    expect(box).not.toBeChecked()
    const useField = screen.getByLabelText(t.categoryBreakUseLabel(games, 'Kid'))
    await userEvent.clear(useField)
    await userEvent.type(useField, '50')
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(last(calls, 'PUT /api/admin/devices/dev-1/category-breaks/7/Games')?.body).toEqual({ enabled: false, useMinutes: 50, breakMinutes: 15 })
    expect(screen.queryByRole('button', { name: t.categoryBreakEndLabel(games, 'Kid') })).toBeNull()
  })

  it('on the server: a rule that is on for a PC without the feature keeps its switch, so the parent can turn it off', async () => {
    const calls = mockFetch({
      'GET /api/admin/devices/dev-1/breaks': [item()],
      'GET /api/admin/devices/dev-1/category-breaks': [categoryUser([categoryItem({ enabled: true })], { deviceSupported: false })],
      'PUT /api/admin/devices/dev-1/category-breaks/7/Games': categoryItem({ enabled: false }),
    })
    render(
      <ApiProvider value={createApi('/api/admin/devices/dev-1')} host="server">
        <NoticeProvider>
          <SaveScope>
            <BreaksCard tick={0} />
          </SaveScope>
        </NoticeProvider>
      </ApiProvider>,
    )
    expect(await screen.findByText(new RegExp(t.categoryBreakLockedOn))).toBeInTheDocument()
    const box = screen.getByLabelText(t.categoryBreakOnLabel(games, 'Kid'))
    expect(box).toBeChecked()
    await userEvent.click(box)
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(last(calls, 'PUT /api/admin/devices/dev-1/category-breaks/7/Games')?.body).toMatchObject({ enabled: false })
  })

  it('on the server: a 409 of the end shows the text of the server', async () => {
    mockFetch({
      'GET /api/admin/devices/dev-1/breaks': [item()],
      'GET /api/admin/devices/dev-1/category-breaks': [categoryUser([categoryItem()])],
      'POST /api/admin/devices/dev-1/category-breaks/7/Games/end': () => json({ error: t.categoryBreakUnsupported }, 409),
    })
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(
      <ApiProvider value={createApi('/api/admin/devices/dev-1')} host="server">
        <NoticeProvider>
          <SaveScope>
            <BreaksCard tick={0} />
          </SaveScope>
        </NoticeProvider>
      </ApiProvider>,
    )
    await userEvent.click(await screen.findByRole('button', { name: t.categoryBreakEndLabel(games, 'Kid') }))
    expect(await screen.findAllByText(t.categoryBreakUnsupported)).not.toHaveLength(0)
    expect(screen.queryByText(t.categoryBreakNotRunning)).toBeNull()
  })

  it('on the server: an end button for each rule that is on, which queues the command', async () => {
    const calls = mockFetch({
      'GET /api/admin/devices/dev-1/breaks': [item()],
      'GET /api/admin/devices/dev-1/category-breaks': [categoryUser([categoryItem({ playMinutes: 0 })])],
      'POST /api/admin/devices/dev-1/category-breaks/7/Games/end': () =>
        json({ ended: false, queued: true, commandId: 'c1', state: 'waiting' }, 202),
    })
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    render(
      <ApiProvider value={createApi('/api/admin/devices/dev-1')} host="server">
        <NoticeProvider>
          <SaveScope>
            <BreaksCard tick={0} />
          </SaveScope>
        </NoticeProvider>
      </ApiProvider>,
    )
    await userEvent.click(await screen.findByRole('button', { name: t.categoryBreakEndLabel(games, 'Kid') }))
    expect(last(calls, 'POST /api/admin/devices/dev-1/category-breaks/7/Games/end')).toBeDefined()
    expect(await screen.findByText(t.commandQueued(t.commandKind('end_category_break'), 'Kid'))).toBeInTheDocument()
  })

  it('renders the user name as text, not as HTML', async () => {
    mockFetch({
      'GET /api/admin/breaks': [],
      'GET /api/admin/category-breaks': [categoryUser([categoryItem()], { username: XSS })],
    })
    const { container } = renderCard()
    expect(await screen.findByRole('heading', { name: XSS })).toBeInTheDocument()
    expect(container.querySelector('img[src="x"]')).toBeNull()
  })
})

// ── even-break-pacing, task 4.1 ──

describe('breakPlanText', () => {
  it('names the blocks, their length and the Breaks', () => {
    expect(breakPlanText({ blocks: 3, blockMinutes: 40, breaks: 2, playMinutes: 120 })).toBe('Heute: 3 × 40 Min., 2 Pausen')
    expect(breakPlanText({ blocks: 3, blockMinutes: 44, breaks: 2, playMinutes: 130 })).toBe('Heute: 3 × 43–44 Min., 2 Pausen')
    expect(breakPlanText({ blocks: 2, blockMinutes: 45, breaks: 1, playMinutes: 90 })).toBe('Heute: 2 × 45 Min., 1 Pause')
    expect(breakPlanText({ blocks: 1, blockMinutes: 30, breaks: 0, playMinutes: 30 })).toBe('Heute: 1 × 30 Min., keine Pause')
  })

  // bonus-into-current-block, task 4.2: the Bonus Minutes add no block and no Break.
  it('names the Bonus Minutes on top of the blocks', () => {
    expect(breakPlanText({ blocks: 2, blockMinutes: 60, breaks: 1, playMinutes: 135, bonusMinutes: 15 })).toBe(
      'Heute: 2 × 60 Min. + 15 Min. Bonus, 1 Pause',
    )
    expect(breakPlanText({ blocks: 3, blockMinutes: 44, breaks: 2, playMinutes: 160, bonusMinutes: 30 })).toBe(
      'Heute: 3 × 43–44 Min. + 30 Min. Bonus, 2 Pausen',
    )
    expect(breakPlanText({ blocks: 3, blockMinutes: 40, breaks: 2, playMinutes: 120, bonusMinutes: 0 })).toBe(
      'Heute: 3 × 40 Min., 2 Pausen',
    )
  })

  it('gives no text without a plan', () => {
    expect(breakPlanText(null)).toBeNull()
    expect(breakPlanText(undefined)).toBeNull()
  })
})

describe('Break Plan in the card "Pausen"', () => {
  it('shows the plan of today and counts to the Break Point', async () => {
    mockFetch({
      'GET /api/admin/breaks': [item({ breakPointMinutes: 40, todayPlan: { blocks: 3, blockMinutes: 40, breaks: 2, playMinutes: 120 } })],
      'GET /api/admin/category-breaks': [],
    })
    renderCard()
    const card = await screen.findByRole('region', { name: new RegExp(t.breaksTitle) })
    expect(await within(card).findByText('Heute: 3 × 40 Min., 2 Pausen')).toBeInTheDocument()
    expect(within(card).getByText(t.breakUse(31, 40))).toBeInTheDocument()
  })

  it('shows no plan line without the field or for a rule that is off', async () => {
    mockFetch({
      'GET /api/admin/breaks': [item(), item({ userId: 8, username: 'Kid2', enabled: false, todayPlan: { blocks: 2, blockMinutes: 45, breaks: 1, playMinutes: 90 } })],
      'GET /api/admin/category-breaks': [],
    })
    renderCard()
    await screen.findByText(t.breakUse(31, 45))
    expect(screen.queryByText(/^Heute:/)).toBeNull()
  })

  it('shows the plan of a category with a limit', async () => {
    mockFetch({
      'GET /api/admin/breaks': [],
      'GET /api/admin/category-breaks': [
        categoryUser([categoryItem({ useMinutes: 45, breakMinutes: 10, playMinutes: 12, breakPointMinutes: 34, todayPlan: { blocks: 3, blockMinutes: 34, breaks: 2, playMinutes: 100 } })]),
      ],
    })
    renderCard()
    const section = await screen.findByRole('group', { name: t.categoryBreaksTitle })
    expect(await within(section).findByText('Heute: 3 × 33–34 Min., 2 Pausen')).toBeInTheDocument()
    expect(within(section).getByText(t.categoryBreakPlay(12, 34))).toBeInTheDocument()
  })
})
