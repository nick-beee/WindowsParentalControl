import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { createApi, deviceBase, setUnauthorizedHandler } from '../api/client'
import { ApiProvider } from '../api/context'
import type { TodayItem } from '../api/types'
import { NoticeProvider } from '../components/notices'
import { t } from '../i18n'
import { json, mockFetch, type Call } from '../test/fetchMock'
import { XSS } from '../test/fixtures'
import { SaveScope } from '../save/SaveScope'
import { TodayCard } from './TodayControls'

function item(overrides: Partial<TodayItem> = {}): TodayItem {
  return {
    userId: 7,
    username: 'Kid',
    date: '2026-12-08',
    scheduleStart: '08:00',
    scheduleEnd: '20:00',
    normalEnd: '20:00',
    extended: false,
    breaksOff: false,
    breaksFeature: true,
    ...overrides,
  }
}

function last(calls: Call[], key: string): Call | undefined {
  return calls.filter((c) => `${c.method} ${c.path}` === key).at(-1)
}

/** The card in a page scope with a save bar, as on the page "Zeiten". */
function renderCard() {
  return render(
    <NoticeProvider>
      <SaveScope>
        <TodayCard tick={0} />
      </SaveScope>
    </NoticeProvider>,
  )
}

async function kidBlock() {
  return screen.findByRole('group', { name: t.todayGroupLabel('Kid') })
}

beforeEach(() => setUnauthorizedHandler(vi.fn()))

describe('TodayCard', () => {
  it('shows today’s end and the commands of each child', async () => {
    mockFetch({ 'GET /api/admin/today': [item()] })
    renderCard()
    const block = await kidBlock()
    expect(within(block).getByText(t.todayEnd('20:00'))).toBeInTheDocument()
    expect(within(block).getByRole('button', { name: t.todayPlusLabel(30, 'Kid') })).toBeEnabled()
    expect(within(block).getByRole('button', { name: t.todayPlusLabel(60, 'Kid') })).toBeEnabled()
    expect(within(block).getByRole('button', { name: t.todayNoEndLabel('Kid') })).toBeEnabled()
    expect(within(block).getByRole('button', { name: t.todayBreaksOffLabel('Kid') })).toBeInTheDocument()
  })

  it('sends +30 at once, shows the new end and adds no unsaved change', async () => {
    const calls = mockFetch({
      'GET /api/admin/today': [item()],
      'POST /api/admin/today/7/bedtime': item({ scheduleEnd: '20:30', extended: true }),
    })
    renderCard()
    await userEvent.click(within(await kidBlock()).getByRole('button', { name: t.todayPlusLabel(30, 'Kid') }))

    expect(last(calls, 'POST /api/admin/today/7/bedtime')?.body).toEqual({ addMinutes: 30 })
    const block = await kidBlock()
    expect(await within(block).findByText(t.todayEnd('20:30'))).toBeInTheDocument()
    expect(within(block).getByText(t.todayExtended)).toBeInTheDocument()
    expect(within(block).getByText(t.todayNormalEnd('20:00'))).toBeInTheDocument()
    expect(await screen.findByText(t.todayMoved('Kid', '20:30'))).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: t.saveBarLabel })).toBeNull()
  })

  it('sends no end today and stops the bedtime buttons at 23:59', async () => {
    const calls = mockFetch({
      'GET /api/admin/today': [item()],
      'POST /api/admin/today/7/bedtime': item({ scheduleEnd: '23:59', extended: true }),
    })
    renderCard()
    await userEvent.click(within(await kidBlock()).getByRole('button', { name: t.todayNoEndLabel('Kid') }))

    expect(last(calls, 'POST /api/admin/today/7/bedtime')?.body).toEqual({ noEnd: true })
    const block = await kidBlock()
    expect(await within(block).findByText(t.todayEnd('23:59'))).toBeInTheDocument()
    expect(within(block).getByRole('button', { name: t.todayPlusLabel(30, 'Kid') })).toBeDisabled()
    expect(within(block).getByRole('button', { name: t.todayNoEndLabel('Kid') })).toBeDisabled()
  })

  it('turns the breaks off for today and on again', async () => {
    const calls = mockFetch({
      'GET /api/admin/today': [item()],
      'POST /api/admin/today/7/breaks': (call: Call) => json(item({ breaksOff: (call.body as { off: boolean }).off })),
    })
    renderCard()
    await userEvent.click(within(await kidBlock()).getByRole('button', { name: t.todayBreaksOffLabel('Kid') }))
    expect(last(calls, 'POST /api/admin/today/7/breaks')?.body).toEqual({ off: true })
    expect(await screen.findByText(t.todayBreaksOffDone('Kid'))).toBeInTheDocument()
    const block = await kidBlock()
    expect(within(block).getByText(t.todayBreaksOffBadge)).toBeInTheDocument()

    await userEvent.click(within(block).getByRole('button', { name: t.todayBreaksOnLabel('Kid') }))
    expect(last(calls, 'POST /api/admin/today/7/breaks')?.body).toEqual({ off: false })
    expect(await screen.findByText(t.todayBreaksOnDone('Kid'))).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: t.saveBarLabel })).toBeNull()
  })

  it('shows the German text of a refusal', async () => {
    mockFetch({
      'GET /api/admin/today': [item()],
      'POST /api/admin/today/7/bedtime': () => json({ error: 'Heute gibt es schon kein Ende (23:59 Uhr).' }, 409),
    })
    renderCard()
    await userEvent.click(within(await kidBlock()).getByRole('button', { name: t.todayPlusLabel(60, 'Kid') }))
    expect(await screen.findByText('Heute gibt es schon kein Ende (23:59 Uhr).')).toBeInTheDocument()
    expect(within(await kidBlock()).getByText(t.todayEnd('20:00'))).toBeInTheDocument()
  })

  it('hides the breaks button on the server for a PC without the feature', async () => {
    const calls = mockFetch({ 'GET /api/admin/devices/dev-1/today': [item({ breaksFeature: false })] })
    render(
      <NoticeProvider>
        <ApiProvider value={createApi(deviceBase('dev-1'))} host="server">
          <TodayCard tick={0} />
        </ApiProvider>
      </NoticeProvider>,
    )
    const block = await kidBlock()
    expect(within(block).queryByRole('button', { name: t.todayBreaksOffLabel('Kid') })).toBeNull()
    expect(within(block).getByText(t.todayBreaksFeatureMissing)).toBeInTheDocument()
    expect(within(block).getByRole('button', { name: t.todayPlusLabel(30, 'Kid') })).toBeEnabled()
    expect(last(calls, 'GET /api/admin/devices/dev-1/today')).toBeDefined()
  })

  it('renders the name of the child as text', async () => {
    mockFetch({ 'GET /api/admin/today': [item({ username: XSS })] })
    const { container } = renderCard()
    expect(await screen.findByRole('group', { name: t.todayGroupLabel(XSS) })).toBeInTheDocument()
    expect(container.querySelector('img[src="x"]')).toBeNull()
  })
})
