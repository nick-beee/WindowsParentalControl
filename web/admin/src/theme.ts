/**
 * The light or dark theme of the web admin (ADR 0018). Without a choice the page follows the system setting (CSS
 * media query). A choice of the parent stays in localStorage of this browser and sets data-theme on <html>. The CSP
 * forbids an inline script, so main.tsx applies the choice before the first render.
 */
export type Theme = 'light' | 'dark'

const KEY = 'pc-admin-theme'

export function storedTheme(): Theme | null {
  try {
    const value = window.localStorage.getItem(KEY)
    return value === 'light' || value === 'dark' ? value : null
  } catch {
    return null
  }
}

/** The theme that the page shows now: the choice of the parent, else the system setting. */
export function effectiveTheme(): Theme {
  const stored = storedTheme()
  if (stored) return stored
  return typeof window.matchMedia === 'function' && window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light'
}

export function applyTheme(theme: Theme | null): void {
  if (theme) document.documentElement.dataset.theme = theme
  else delete document.documentElement.dataset.theme
}

export function saveTheme(theme: Theme): void {
  try {
    window.localStorage.setItem(KEY, theme)
  } catch {
    // Private mode or blocked storage: the choice holds until the page reloads.
  }
  applyTheme(theme)
}
