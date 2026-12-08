import { act, render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { Clock, LayoutDashboard } from 'lucide-react'
import { afterEach, describe, expect, it } from 'vitest'
import { t } from '../i18n'
import { useHashRoute } from '../router'
import { applyTheme } from '../theme'
import { AppShell, Page } from './AppShell'

const nav = [
  { id: 'uebersicht', label: t.navOverview, icon: LayoutDashboard },
  { id: 'zeiten', label: t.navTimes, icon: Clock },
]

/** A small app with two pages on the hash routes, as AdminApp and ServerApp. */
function Pages() {
  const route = useHashRoute(['uebersicht', 'zeiten'] as const, 'uebersicht')
  return (
    <AppShell subtitle={t.shellServer} version="Server v9" nav={nav} active={route} actions={<button type="button">{t.logout}</button>}>
      <Page>{route === 'zeiten' ? <p>B</p> : <p>A</p>}</Page>
    </AppShell>
  )
}

function goTo(hash: string) {
  act(() => {
    window.location.hash = hash
    window.dispatchEvent(new HashChangeEvent('hashchange'))
  })
}

describe('AppShell (ADR 0018)', () => {
  afterEach(() => {
    applyTheme(null)
  })

  it('links each page from the sidebar and marks the open page', () => {
    render(<Pages />)
    const links = within(screen.getByRole('navigation', { name: t.navLabel })).getAllByRole('link')
    expect(links.map((a) => a.getAttribute('href'))).toEqual(['#/uebersicht', '#/zeiten'])
    expect(links.map((a) => a.textContent)).toEqual([t.navOverview, t.navTimes])
    expect(links[0]).toHaveAttribute('aria-current', 'page')
    expect(links[1]).not.toHaveAttribute('aria-current')
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent(t.navOverview)
    expect(screen.getByText('Server v9')).toBeInTheDocument()
  })

  it('shows only the page of the route, with its title in the top bar', () => {
    render(<Pages />)
    expect(screen.getByText('A')).toBeInTheDocument()
    goTo('#/zeiten')
    expect(screen.getByText('B')).toBeInTheDocument()
    expect(screen.queryByText('A')).toBeNull()
    expect(screen.getByRole('heading', { level: 1 })).toHaveTextContent(t.navTimes)
    expect(screen.getByRole('link', { name: t.navTimes })).toHaveAttribute('aria-current', 'page')
  })

  it('opens and closes the drawer with the menu button and Escape', async () => {
    render(<Pages />)
    const toggle = screen.getByRole('button', { name: t.navOpen })
    expect(toggle).toHaveAttribute('aria-expanded', 'false')
    await userEvent.click(toggle)
    expect(screen.getByRole('button', { name: t.navClose })).toHaveAttribute('aria-expanded', 'true')
    expect(document.getElementById('app-sidebar')).toHaveAttribute('data-open', 'true')
    await userEvent.keyboard('{Escape}')
    expect(document.getElementById('app-sidebar')).toHaveAttribute('data-open', 'false')
  })

  it('closes the drawer after a navigation, also with the back button of the browser', async () => {
    render(<Pages />)
    await userEvent.click(screen.getByRole('button', { name: t.navOpen }))
    await userEvent.click(screen.getByRole('link', { name: t.navTimes }))
    expect(document.getElementById('app-sidebar')).toHaveAttribute('data-open', 'false')
    await userEvent.click(screen.getByRole('button', { name: t.navOpen }))
    goTo('#/uebersicht')
    expect(document.getElementById('app-sidebar')).toHaveAttribute('data-open', 'false')
    expect(screen.getByText('A')).toBeInTheDocument()
  })

  it('keeps the theme that the parent selects', async () => {
    render(<Pages />)
    // jsdom has no matchMedia: the system theme is light, so the button offers the dark theme.
    await userEvent.click(screen.getByRole('button', { name: t.themeToDark }))
    expect(document.documentElement.dataset.theme).toBe('dark')
    expect(window.localStorage.getItem('pc-admin-theme')).toBe('dark')
    await userEvent.click(screen.getByRole('button', { name: t.themeToLight }))
    expect(document.documentElement.dataset.theme).toBe('light')
  })
})
