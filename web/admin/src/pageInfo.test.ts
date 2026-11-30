import { describe, expect, it } from 'vitest'
import { readPageHost, readPageView, readServerUrl, readVersion } from './pageInfo'

function addMeta(d: Document, name: string, content: string) {
  const meta = d.createElement('meta')
  meta.name = name
  meta.content = content
  d.head.appendChild(meta)
}

function doc(view: string | null, version = 'v1.6.0'): Document {
  const d = document.implementation.createHTMLDocument('')
  if (view !== null) addMeta(d, 'pc-admin-view', view)
  addMeta(d, 'pc-version', version)
  return d
}

describe('readPageView', () => {
  it.each(['setup', 'login', 'refused', 'app', 'managed'])('reads %s', (view) => {
    expect(readPageView(doc(view))).toBe(view)
  })

  it.each([null, '', '__PC_ADMIN_VIEW__', 'admin'])('fails closed to login for %s', (view) => {
    expect(readPageView(doc(view))).toBe('login')
  })
})

describe('readVersion', () => {
  it('reads the version', () => expect(readVersion(doc('app'))).toBe('v1.6.0'))
  it('ignores the placeholder of a page that the service did not fill', () =>
    expect(readVersion(doc('app', '__PC_VERSION__'))).toBe(''))
})

describe('readPageHost', () => {
  function withHost(host: string | null): Document {
    const d = doc('login')
    if (host !== null) addMeta(d, 'pc-admin-host', host)
    return d
  }

  it('reads server', () => expect(readPageHost(withHost('server'))).toBe('server'))
  it.each([null, '', 'pc', '__PC_ADMIN_HOST__', 'Server'])('gives pc for %s', (host) => {
    expect(readPageHost(withHost(host))).toBe('pc')
  })
})

describe('readServerUrl', () => {
  function withUrl(url: string | null): Document {
    const d = doc('managed')
    if (url !== null) addMeta(d, 'pc-server-url', url)
    return d
  }

  it('reads the address of the Policy Server', () => expect(readServerUrl(withUrl('https://pcs.example'))).toBe('https://pcs.example'))
  it.each([null, '', '__PC_SERVER_URL__'])('gives an empty text for %s', (url) => {
    expect(readServerUrl(withUrl(url))).toBe('')
  })
})
