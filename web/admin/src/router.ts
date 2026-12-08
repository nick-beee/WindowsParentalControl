import { useEffect, useSyncExternalStore } from 'react'
import { confirmLeave } from './save/guard'

/**
 * The client-side routes of the signed-in page (ADR 0018): one page for each item of the sidebar, in the hash of the
 * address (`/admin#/zeiten`). Both hosts serve only `/admin`, so a route needs no server route and no change of the CSP.
 * The browser keeps the hash at a reload and in its history, so the back and forward buttons and a deep link work.
 */

/** The hash of a route: `#/zeiten`. */
export function routeHref(id: string): string {
  return `#/${id}`
}

/** The route in a hash: `#/zeiten` → `zeiten`, `#zeiten` → `zeiten`, an empty hash → ''. */
export function routeFromHash(hash: string): string {
  return decodeURIComponent(hash.replace(/^#\/?/, '').split(/[/?]/, 1)[0] ?? '')
}

/** The known route of the hash, or `fallback` for an empty or unknown hash. */
export function resolveRoute<T extends string>(hash: string, known: readonly T[], fallback: T): T {
  const id = routeFromHash(hash)
  return (known as readonly string[]).includes(id) ? (id as T) : fallback
}

const listeners = new Set<() => void>()
/** The hash of the page that the app shows. The guard goes back to it if the parent keeps the unsaved changes. */
let shownHash: string | null = null

function onLocationChange(): void {
  const hash = window.location.hash
  if (shownHash !== null && routeFromHash(hash) !== routeFromHash(shownHash) && !confirmLeave()) {
    // The parent stays: the address shows the page again. replaceState sends no event, so no page changes.
    window.history.replaceState(window.history.state, '', shownHash || window.location.pathname)
    return
  }
  shownHash = hash
  listeners.forEach((listener) => listener())
}

function subscribe(onChange: () => void): () => void {
  if (listeners.size === 0) {
    shownHash = window.location.hash
    window.addEventListener('hashchange', onLocationChange)
    window.addEventListener('popstate', onLocationChange)
  }
  listeners.add(onChange)
  return () => {
    listeners.delete(onChange)
    if (listeners.size === 0) {
      window.removeEventListener('hashchange', onLocationChange)
      window.removeEventListener('popstate', onLocationChange)
      shownHash = null
    }
  }
}

function currentHash(): string {
  return window.location.hash
}

/**
 * The route of the page. An empty or unknown hash gives `fallback`, and the address then shows the hash of `fallback`
 * (without a new entry in the history). A change of the route asks first if a page has unsaved changes (save/guard.ts).
 */
export function useHashRoute<T extends string>(known: readonly T[], fallback: T): T {
  const hash = useSyncExternalStore(subscribe, currentHash, currentHash)
  const route = resolveRoute(hash, known, fallback)
  useEffect(() => {
    if (hash !== routeHref(route)) {
      window.history.replaceState(window.history.state, '', routeHref(route))
      if (shownHash !== null) shownHash = routeHref(route)
    }
  }, [hash, route])
  return route
}

/** Opens a page, as a link of the sidebar does (a new entry in the history). */
export function navigate(id: string): void {
  window.location.hash = routeHref(id)
}
