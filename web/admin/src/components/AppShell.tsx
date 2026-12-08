import { Menu, Moon, ShieldCheck, Sun, X, type LucideIcon } from 'lucide-react'
import { useEffect, useState, type ReactNode } from 'react'
import { t } from '../i18n'
import { routeHref } from '../router'
import { effectiveTheme, saveTheme, type Theme } from '../theme'

export interface NavItem {
  /** The route of the page (router.ts): the link goes to `#/<id>`. */
  id: string
  label: string
  icon: LucideIcon
}

interface Props {
  /** The second line of the brand: the host (server or PC). */
  subtitle: string
  version?: string
  nav: NavItem[]
  /** The route of the page that is shown. */
  active: string
  /** Badges next to the title of the top bar. */
  badges?: ReactNode
  /** Buttons at the right of the top bar. */
  actions: ReactNode
  children: ReactNode
}

/**
 * The frame of the signed-in page (ADR 0018): a sidebar with one link for each page, a top bar with the title of the
 * page, and the content of the page. Each link goes to the hash route of its page (router.ts); the page of the route
 * is the only content. On a narrow screen the sidebar is a drawer behind the menu button; it closes after each change
 * of the page, also after the back button of the browser.
 */
export function AppShell({ subtitle, version, nav, active, badges, actions, children }: Props) {
  const [open, setOpen] = useState(false)
  const current = nav.find((n) => n.id === active)

  useEffect(() => {
    if (!open) return
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setOpen(false)
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [open])

  // A new page closes the drawer and starts at the top.
  useEffect(() => {
    setOpen(false)
    window.scrollTo?.({ top: 0 })
  }, [active])

  return (
    <div className="shell">
      <aside id="app-sidebar" className="sidebar" data-open={open}>
        <div className="sidebar-inner">
          <div className="sidebar-brand">
            <span className="brand-mark">
              <ShieldCheck aria-hidden="true" size={20} />
            </span>
            <span className="brand-name">
              Parental Control
              <span className="brand-sub">{subtitle}</span>
            </span>
          </div>
          <nav className="sidebar-nav" aria-label={t.navLabel}>
            {nav.map(({ id, label, icon: Icon }) => (
              <a
                key={id}
                href={routeHref(id)}
                className="nav-link"
                aria-current={id === active ? 'page' : undefined}
                onClick={() => setOpen(false)}
              >
                <Icon aria-hidden="true" />
                {label}
              </a>
            ))}
          </nav>
          {version && (
            <div className="sidebar-foot">
              <span>{version}</span>
            </div>
          )}
        </div>
      </aside>
      {open && <div className="sidebar-backdrop" aria-hidden="true" onClick={() => setOpen(false)} />}

      <div className="main-col">
        <header className="topbar">
          <button
            type="button"
            className="btn btn-icon lg:hidden"
            data-nav-toggle
            aria-label={open ? t.navClose : t.navOpen}
            aria-expanded={open}
            aria-controls="app-sidebar"
            onClick={() => setOpen((o) => !o)}
          >
            {open ? <X aria-hidden="true" /> : <Menu aria-hidden="true" />}
          </button>
          <h1 className="topbar-title">{current?.label}</h1>
          {badges}
          <div className="topbar-actions">
            <ThemeToggle />
            {actions}
          </div>
        </header>
        <main className="content">{children}</main>
      </div>
    </div>
  )
}

/** The content of one page: its cards one below the other. */
export function Page({ children }: { children: ReactNode }) {
  return (
    <div className="page-section">
      <div className="section-stack">{children}</div>
    </div>
  )
}

function ThemeToggle() {
  const [theme, setTheme] = useState<Theme>(() => effectiveTheme())
  const next: Theme = theme === 'dark' ? 'light' : 'dark'
  return (
    <button
      type="button"
      className="btn btn-icon"
      aria-label={next === 'dark' ? t.themeToDark : t.themeToLight}
      title={next === 'dark' ? t.themeToDark : t.themeToLight}
      onClick={() => {
        saveTheme(next)
        setTheme(next)
      }}
    >
      {theme === 'dark' ? <Sun aria-hidden="true" /> : <Moon aria-hidden="true" />}
    </button>
  )
}
