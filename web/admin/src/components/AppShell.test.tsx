import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { Clock, LayoutDashboard } from 'lucide-react'
import { afterEach, describe, expect, it } from 'vitest'
import { t } from '../i18n'
import { applyTheme } from '../theme'
import { AppShell, PageSection } from './AppShell'

const nav = [
  { id: 'uebersicht', label: t.navOverview, icon: LayoutDashboard },
  { id: 'zeiten', label: t.navTimes, icon: Clock },
]

function shell() {
  return render(
    <AppShell subtitle={t.shellServer} version="Server v9" nav={nav} actions={<button type="button">{t.logout}</button>}>
      <PageSection id="uebersicht">
        <p>A</p>
      </PageSection>
      <PageSection id="zeiten">
        <p>B</p>
      </PageSection>
    </AppShell>,
  )
}

describe('AppShell (ADR 0018)', () => {
  afterEach(() => {
    window.localStorage.clear()
    applyTheme(null)
  })

  it('links each section of the page from the sidebar', () => {
    shell()
    const links = within(screen.getByRole('navigation', { name: t.navLabel })).getAllByRole('link')
    expect(links.map((a) => a.getAttribute('href'))).toEqual(['#uebersicht', '#zeiten'])
    expect(links.map((a) => a.textContent)).toEqual([t.navOverview, t.navTimes])
    expect(document.getElementById('zeiten')).toHaveTextContent('B')
    expect(screen.getByText('Server v9')).toBeInTheDocument()
  })

  it('opens and closes the drawer with the menu button and Escape', async () => {
    shell()
    const toggle = screen.getByRole('button', { name: t.navOpen })
    expect(toggle).toHaveAttribute('aria-expanded', 'false')
    await userEvent.click(toggle)
    expect(screen.getByRole('button', { name: t.navClose })).toHaveAttribute('aria-expanded', 'true')
    expect(document.getElementById('app-sidebar')).toHaveAttribute('data-open', 'true')
    await userEvent.keyboard('{Escape}')
    expect(document.getElementById('app-sidebar')).toHaveAttribute('data-open', 'false')
  })

  it('keeps the theme that the parent selects', async () => {
    shell()
    // jsdom has no matchMedia: the system theme is light, so the button offers the dark theme.
    await userEvent.click(screen.getByRole('button', { name: t.themeToDark }))
    expect(document.documentElement.dataset.theme).toBe('dark')
    expect(window.localStorage.getItem('pc-admin-theme')).toBe('dark')
    await userEvent.click(screen.getByRole('button', { name: t.themeToLight }))
    expect(document.documentElement.dataset.theme).toBe('light')
  })
})
