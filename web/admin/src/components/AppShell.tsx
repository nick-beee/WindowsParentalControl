import { Menu, Moon, ShieldCheck, Sun, X, type LucideIcon } from 'lucide-react'
import { useEffect, useState, type ReactNode } from 'react'
import { t } from '../i18n'
import { effectiveTheme, saveTheme, type Theme } from '../theme'

export interface NavItem {
  /** The id of the page section (PageSection) that the link scrolls to. */
  id: string
  label: string
  icon: LucideIcon
}

interface Props {
  /** The second line of the brand: the host (server or PC). */
  subtitle: string
  version?: string
  nav: NavItem[]
  /** Buttons below the links, for example the settings dialog. */
  navActions?: ReactNode
  /** Badges next to the title of the top bar. */
  badges?: ReactNode
  /** Buttons at the right of the top bar. */
  actions: ReactNode
  children: ReactNode
}

/**
 * The frame of the signed-in page (ADR 0018): a sidebar with the sections of the page, a top bar, and the content. All
 * sections stay on one page, so each card loads and refreshes as before; a link only scrolls to its section. On a
 * narrow screen the sidebar is a drawer behind the menu button.
 */
export function AppShell({ subtitle, version, nav, navActions, badges, actions, children }: Props) {
  const [open, setOpen] = useState(false)
  const active = useActiveSection(nav.map((n) => n.id))
  const current = nav.find((n) => n.id === active) ?? nav[0]

  useEffect(() => {
    if (!open) return
    const onKey = (e: KeyboardEvent) => {
      if (e.key === 'Escape') setOpen(false)
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [open])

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
            <a key={id} href={`#${id}`} className="nav-link" aria-current={id === current?.id ? 'true' : undefined} onClick={() => setOpen(false)}>
              <Icon aria-hidden="true" />
              {label}
            </a>
          ))}
          {navActions && (
            <>
              <div className="nav-sep" />
              {/* A button here closes the drawer too: the dialog opens over the page. */}
              <div className="contents" onClick={() => setOpen(false)}>
                {navActions}
              </div>
            </>
          )}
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
          <div className="topbar-title">{current?.label}</div>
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

/** One part of the page that a link of the sidebar scrolls to. */
export function PageSection({ id, children }: { id: string; children: ReactNode }) {
  return (
    <div id={id} className="page-section">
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

/** The section at the top of the view, for the mark in the sidebar and the title of the top bar. */
function useActiveSection(ids: string[]): string | null {
  const [active, setActive] = useState<string | null>(null)
  const key = ids.join(' ')
  useEffect(() => {
    let frame = 0
    const update = () => {
      frame = 0
      // The last section whose top is above the line below the top bar. The sections can mount later (after a load),
      // so the check looks them up each time.
      let found: string | null = null
      for (const id of key.split(' ')) {
        const el = document.getElementById(id)
        if (el && el.getBoundingClientRect().top <= 96) found = id
      }
      setActive(found)
    }
    const onScroll = () => {
      if (!frame) frame = window.requestAnimationFrame(update)
    }
    window.addEventListener('scroll', onScroll, { passive: true })
    return () => {
      window.removeEventListener('scroll', onScroll)
      if (frame) window.cancelAnimationFrame(frame)
    }
  }, [key])
  return active
}
