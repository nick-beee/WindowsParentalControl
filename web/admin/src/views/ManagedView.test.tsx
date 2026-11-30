import { render, screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { App } from '../App'
import { t } from '../i18n'
import { mockFetch } from '../test/fetchMock'
import { serverLink } from './ManagedView'

describe('ManagedView (PC in Server Mode)', () => {
  it('shows only the server text and a link to the server', () => {
    const calls = mockFetch({})
    const { container } = render(<App view="managed" version="v1.7.0" host="pc" serverUrl="https://pcs.example:8443" />)
    expect(screen.getByText('Dieser PC wird vom Server https://pcs.example:8443 verwaltet.')).toBeInTheDocument()
    expect(screen.getByRole('link', { name: t.managedLink })).toHaveAttribute('href', 'https://pcs.example:8443/')
    // No login form, no admin card, no request to the PC.
    expect(screen.queryByLabelText(t.loginCodeLabel)).toBeNull()
    expect(container.querySelectorAll('section')).toHaveLength(0)
    expect(calls).toHaveLength(0)
  })

  it('shows an address with markup as text and links only http and https', () => {
    vi.stubGlobal('fetch', vi.fn())
    const markup = 'javascript:alert(1)//<img src=x>'
    const { container } = render(<App view="managed" version="" host="pc" serverUrl={markup} />)
    expect(screen.getByText(t.managedText(markup))).toBeInTheDocument()
    expect(screen.queryByRole('link')).toBeNull()
    expect(container.querySelector('img')).toBeNull()
    expect(serverLink('http://192.168.1.5:8080')).toBe('http://192.168.1.5:8080/')
    expect(serverLink('ftp://pcs')).toBeNull()
    expect(serverLink('not a url')).toBeNull()
  })

  it('shows a text without an address if the page has none', () => {
    render(<App view="managed" version="" host="pc" serverUrl="" />)
    expect(screen.getByText(t.managedTextNoAddress)).toBeInTheDocument()
    expect(screen.queryByRole('link')).toBeNull()
  })
})
