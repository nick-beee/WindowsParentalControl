import { useEffect, useSyncExternalStore } from 'react'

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

function subscribe(onChange: () => void): () => void {
  window.addEventListener('hashchange', onChange)
  window.addEventListener('popstate', onChange)
  return () => {
    window.removeEventListener('hashchange', onChange)
    window.removeEventListener('popstate', onChange)
  }
}

function currentHash(): string {
  return window.location.hash
}

/**
 * The route of the page. An empty or unknown hash gives `fallback`, and the address then shows the hash of `fallback`
 * (without a new entry in the history).
 */
export function useHashRoute<T extends string>(known: readonly T[], fallback: T): T {
  const hash = useSyncExternalStore(subscribe, currentHash, currentHash)
  const route = resolveRoute(hash, known, fallback)
  useEffect(() => {
    if (hash !== routeHref(route)) window.history.replaceState(window.history.state, '', routeHref(route))
  }, [hash, route])
  return route
}

/** Opens a page, as a link of the sidebar does (a new entry in the history). */
export function navigate(id: string): void {
  window.location.hash = routeHref(id)
}
