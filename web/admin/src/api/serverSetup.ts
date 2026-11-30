// The setup of the admin sign-in on the Policy Server (central-policy-server, design D15). Two steps: the Setup Token
// from the container log gives a new TOTP secret; the token and a code of that secret save it and sign the parent in.
// The routes are below /api/setup, outside /api/admin, because they work without an Admin Session.

/** A QR code is shown only as a PNG data URL of the server. */
const QR_PREFIX = 'data:image/png;base64,'

export interface SetupSecret {
  secret: string
  otpauthUri: string
  /** A `data:image/png;base64,` URL, or '' if the answer had none. */
  qrCode: string
}

export type SetupError = 'invalidToken' | 'invalidCode' | 'alreadySetUp' | 'restart' | 'network'

export type SetupStep<T> = { ok: true; value: T } | { ok: false; error: SetupError; message: string | null }

async function post(path: string, body: unknown): Promise<{ status: number; data: Record<string, unknown> | null }> {
  const res = await fetch(path, {
    method: 'POST',
    credentials: 'same-origin',
    headers: { 'Content-Type': 'application/json', Accept: 'application/json' },
    body: JSON.stringify(body),
  })
  const text = await res.text()
  let data: Record<string, unknown> | null = null
  try {
    const parsed = text ? (JSON.parse(text) as unknown) : null
    if (parsed && typeof parsed === 'object') data = parsed as Record<string, unknown>
  } catch {
    data = null
  }
  return { status: res.status, data }
}

function text(data: Record<string, unknown> | null, key: string): string | null {
  const value = data?.[key]
  return typeof value === 'string' && value.trim() !== '' ? value : null
}

/** A refused step. An answer without a known `error` gives `fallback`. */
function failure<T>(data: Record<string, unknown> | null, fallback: SetupError): SetupStep<T> {
  const error = text(data, 'error')
  const known: SetupError[] = ['invalidToken', 'invalidCode', 'alreadySetUp', 'restart']
  return {
    ok: false,
    error: known.includes(error as SetupError) ? (error as SetupError) : fallback,
    message: text(data, 'message'),
  }
}

export async function startSetup(token: string): Promise<SetupStep<SetupSecret>> {
  const { status, data } = await post('/api/setup/start', { token })
  if (status !== 200) return failure(data, 'invalidToken')
  const secret = text(data, 'secret')
  const otpauthUri = text(data, 'otpauthUri')
  if (!secret || !otpauthUri) return { ok: false, error: 'network', message: null }
  const qr = text(data, 'qrCode')
  return { ok: true, value: { secret, otpauthUri, qrCode: qr?.startsWith(QR_PREFIX) ? qr : '' } }
}

export async function completeSetup(token: string, code: string): Promise<SetupStep<null>> {
  const { status, data } = await post('/api/setup/complete', { token, code })
  return status === 200 ? { ok: true, value: null } : failure(data, 'invalidCode')
}
