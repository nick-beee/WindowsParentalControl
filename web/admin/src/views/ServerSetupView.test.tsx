import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { App } from '../App'
import { t } from '../i18n'
import { json, mockFetch } from '../test/fetchMock'
import { ServerApp } from './ServerApp'
import { ServerSetupView } from './ServerSetupView'

const TOKEN = 'ABCDEFGH IJKLMNOP QRSTUVWX YZ234567'
const SECRET = 'JBSWY3DPEHPK3PXPJBSWY3DPEHPK3PXP'
const QR = 'data:image/png;base64,iVBORw0KGgo='

function startAnswer(qrCode = QR) {
  return json({ secret: SECRET, otpauthUri: `otpauth://totp/x:y?secret=${SECRET}`, qrCode })
}

async function enterToken() {
  await userEvent.type(screen.getByLabelText(t.serverSetupTokenLabel), TOKEN)
  await userEvent.click(screen.getByRole('button', { name: t.serverSetupNext }))
}

describe('ServerSetupView', () => {
  it('sets up the sign-in with the token and a code of the new secret', async () => {
    const calls = mockFetch({
      'POST /api/setup/start': () => startAnswer(),
      'POST /api/setup/complete': () => json({ success: true }),
    })
    const onDone = vi.fn()
    render(<ServerSetupView onDone={onDone} />)

    await enterToken()
    expect(await screen.findByRole('img', { name: t.serverSetupQrAlt })).toHaveAttribute('src', QR)
    expect(screen.getByText(SECRET)).toBeInTheDocument()
    await userEvent.type(screen.getByLabelText(t.loginCodeLabel), '123456')
    await userEvent.click(screen.getByRole('button', { name: t.serverSetupFinish }))

    expect(onDone).toHaveBeenCalledOnce()
    expect(calls.map((c) => c.body)).toEqual([{ token: TOKEN }, { token: TOKEN, code: '123456' }])
  })

  it('shows the text of the server for a wrong token and stays at the first step', async () => {
    const message = 'Das Setup-Token ist falsch.'
    mockFetch({ 'POST /api/setup/start': () => json({ error: 'invalidToken', message }, 401) })
    render(<ServerSetupView onDone={vi.fn()} />)

    await enterToken()

    expect(await screen.findByRole('alert')).toHaveTextContent(message)
    expect(screen.getByLabelText(t.serverSetupTokenLabel)).toBeInTheDocument()
  })

  it('needs a token before it asks the server', async () => {
    const calls = mockFetch({})
    render(<ServerSetupView onDone={vi.fn()} />)

    await userEvent.click(screen.getByRole('button', { name: t.serverSetupNext }))

    expect(await screen.findByRole('alert')).toHaveTextContent(t.serverSetupTokenMissing)
    expect(calls).toHaveLength(0)
  })

  it('keeps the second step after a wrong code and clears the field', async () => {
    mockFetch({
      'POST /api/setup/start': () => startAnswer(),
      'POST /api/setup/complete': () => new Response('', { status: 401 }),
    })
    const onDone = vi.fn()
    render(<ServerSetupView onDone={onDone} />)
    await enterToken()

    await userEvent.type(await screen.findByLabelText(t.loginCodeLabel), '000000')
    await userEvent.click(screen.getByRole('button', { name: t.serverSetupFinish }))

    expect(await screen.findByRole('alert')).toHaveTextContent(t.loginInvalid)
    expect(screen.getByLabelText(t.loginCodeLabel)).toHaveValue('')
    expect(screen.getByText(SECRET)).toBeInTheDocument()
    expect(onDone).not.toHaveBeenCalled()
  })

  it('shows no image for a QR value that is not a PNG data URL', async () => {
    mockFetch({ 'POST /api/setup/start': () => startAnswer('https://evil.example/qr.png') })
    render(<ServerSetupView onDone={vi.fn()} />)

    await enterToken()

    expect(await screen.findByText(SECRET)).toBeInTheDocument()
    expect(screen.queryByRole('img')).toBeNull()
  })
})

describe('App on the server host', () => {
  it('shows the server setup for the setup view', () => {
    render(<App view="setup" version="" host="server" />)
    expect(screen.getByText(t.serverSetupTokenText)).toBeInTheDocument()
  })

  it('shows the setup text of the PC on the PC host', () => {
    render(<App view="setup" version="" host="pc" />)
    expect(screen.getByText(t.setupText)).toBeInTheDocument()
  })

  it('shows the login form for the login view', () => {
    render(<App view="login" version="" host="server" />)
    expect(screen.getByLabelText(t.loginCodeLabel)).toBeInTheDocument()
  })

  it('signs out from the signed-in page', async () => {
    const calls = mockFetch({
      'GET /api/admin/devices': { devices: [] },
      'POST /api/admin/logout': () => new Response('', { status: 200 }),
    })
    const onSignedOut = vi.fn()
    render(<ServerApp version="Server v0.1.0" onSignedOut={onSignedOut} />)
    expect(await screen.findByText(t.devicesEmpty)).toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: new RegExp(t.logout) }))

    expect(onSignedOut).toHaveBeenCalledOnce()
    // The Telegram card (server-telegram) reads its state; the order of the two reads is not fixed.
    expect(calls.map((c) => `${c.method} ${c.path}`).sort()).toEqual(['GET /api/admin/devices', 'GET /api/admin/telegram', 'POST /api/admin/logout'])
  })
})
