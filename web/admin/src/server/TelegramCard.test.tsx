import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { setUnauthorizedHandler } from '../api/client'
import type { TelegramState } from '../api/types'
import { NoticeProvider } from '../components/notices'
import { t } from '../i18n'
import { XSS } from '../test/fixtures'
import { json, mockFetch } from '../test/fetchMock'
import { TelegramCard } from './TelegramCard'

const TOKEN = '1234567890:TESTtokenTESTtokenTESTtokenTESTtoken12'

function state(overrides: Partial<TelegramState> = {}): TelegramState {
  return {
    configured: true,
    botUsername: 'pc_test_bot',
    chatBound: false,
    chatTitle: null,
    chatBoundAt: null,
    lastErrorCode: null,
    lastError: null,
    lastErrorAt: null,
    lastOkAt: '2026-12-01T10:00:00Z',
    pendingOffer: null,
    ...overrides,
  }
}

function renderCard() {
  return render(
    <NoticeProvider>
      <TelegramCard />
    </NoticeProvider>,
  )
}

describe('TelegramCard (server-telegram task 7.2)', () => {
  beforeEach(() => setUnauthorizedHandler(vi.fn()))

  it('saves a token write-only: the field is a password field and empties after the save', async () => {
    const calls = mockFetch({
      'GET /api/admin/telegram': state({ configured: false, botUsername: null }),
      'PUT /api/admin/telegram/token': state(),
    })
    renderCard()
    expect(await screen.findByText(t.telegramNoBot)).toBeTruthy()
    const field = screen.getByLabelText(t.telegramTokenLabel) as HTMLInputElement
    expect(field.type).toBe('password')

    await userEvent.type(field, TOKEN)
    await userEvent.click(screen.getByRole('button', { name: t.telegramSaveToken }))

    expect(await screen.findByText(t.telegramBot('pc_test_bot'))).toBeTruthy()
    expect(calls.find((c) => c.method === 'PUT')?.body).toEqual({ token: TOKEN })
    expect(field.value).toBe('')
    expect(document.body.textContent).not.toContain(TOKEN)
  })

  it('shows the German 409 error of the server', async () => {
    const conflict = 'Ein anderes Programm fragt diesen Bot ab (Telegram 409).'
    mockFetch({ 'GET /api/admin/telegram': state({ lastErrorCode: 'conflict', lastError: conflict, lastErrorAt: '2026-12-01T10:00:00Z' }) })
    renderCard()
    expect(await screen.findByText((text) => text.includes(conflict))).toBeTruthy()
  })

  it('makes a binding code with the command and the deep link', async () => {
    const calls = mockFetch({
      'GET /api/admin/telegram': state(),
      'POST /api/admin/telegram/binding-code': {
        code: 'ABCD2345',
        command: '/start ABCD2345',
        deepLink: 'https://t.me/pc_test_bot?start=ABCD2345',
        expiresAt: '2026-12-01T10:10:00Z',
      },
    })
    renderCard()
    await userEvent.click(await screen.findByRole('button', { name: t.telegramNewCode }))

    expect(await screen.findByText('/start ABCD2345')).toBeTruthy()
    expect(screen.getByRole('link', { name: t.telegramOpenLink }).getAttribute('href')).toBe('https://t.me/pc_test_bot?start=ABCD2345')
    expect(calls.some((c) => c.method === 'POST' && c.path.endsWith('/binding-code'))).toBe(true)
  })

  it('shows the chat and the offer of a PC as text, and accepts the offer', async () => {
    const calls = mockFetch({
      'GET /api/admin/telegram': state({
        configured: false,
        botUsername: null,
        pendingOffer: { deviceId: 'dev-1', deviceName: XSS, botUsername: 'kid_pc_bot', offeredAt: '2026-12-01T10:00:00Z', expiresAt: '2026-12-02T10:00:00Z' },
      }),
      'POST /api/admin/telegram/offer/accept': state({ chatBound: true, chatTitle: XSS }),
    })
    renderCard()
    const offer = await screen.findByRole('group', { name: t.telegramOfferTitle })
    expect(within(offer).getByText((text) => text.includes(XSS))).toBeTruthy()
    expect(document.querySelector('img, script')).toBeNull()

    await userEvent.click(within(offer).getByRole('button', { name: t.telegramAcceptOffer }))

    expect(await screen.findByText(t.telegramChatBound(XSS))).toBeTruthy()
    expect(document.querySelector('img, script')).toBeNull()
    expect(calls.some((c) => c.method === 'POST' && c.path.endsWith('/offer/accept'))).toBe(true)
  })

  it('sends a test message and unbinds the chat after a confirmation', async () => {
    const calls = mockFetch({
      'GET /api/admin/telegram': state({ chatBound: true, chatTitle: 'Mama' }),
      'POST /api/admin/telegram/test': { sent: true },
      'DELETE /api/admin/telegram/chat': state({ chatBound: false }),
    })
    vi.spyOn(window, 'confirm').mockReturnValue(true)
    renderCard()
    await userEvent.click(await screen.findByRole('button', { name: t.telegramTest }))
    expect(await screen.findByText(t.telegramTestSent)).toBeTruthy()

    await userEvent.click(screen.getByRole('button', { name: t.telegramUnbind }))
    expect(await screen.findByText(t.telegramChatNone)).toBeTruthy()
    expect(calls.some((c) => c.method === 'DELETE' && c.path.endsWith('/chat'))).toBe(true)
  })

  it('shows the error of a refused token', async () => {
    mockFetch({
      'GET /api/admin/telegram': state({ configured: false, botUsername: null }),
      'PUT /api/admin/telegram/token': () => json({ error: 'Telegram lehnt diesen Bot-Token ab. Prüfe den Token von BotFather.' }, 400),
    })
    renderCard()
    await userEvent.type(await screen.findByLabelText(t.telegramTokenLabel), 'falsch')
    await userEvent.click(screen.getByRole('button', { name: t.telegramSaveToken }))
    expect(await screen.findByText((text) => text.includes('lehnt diesen Bot-Token ab'))).toBeTruthy()
  })
})
