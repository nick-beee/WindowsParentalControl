import { t } from '../i18n'

/**
 * The guard for unsaved changes (ADR 0018, decision 8). A page with a dirty draft holds a mark. While a mark exists,
 * the browser asks before it closes or reloads the tab, and the app asks before it leaves the page (router.ts, the
 * device picker, the logout).
 */

const marks = new Set<symbol>()

function onBeforeUnload(event: BeforeUnloadEvent): void {
  event.preventDefault()
  // Older browsers need a return value to show their question.
  event.returnValue = ''
}

/** Marks unsaved changes. The result removes the mark. */
export function markUnsaved(): () => void {
  const mark = Symbol('unsaved')
  if (marks.size === 0) window.addEventListener('beforeunload', onBeforeUnload)
  marks.add(mark)
  return () => {
    marks.delete(mark)
    if (marks.size === 0) window.removeEventListener('beforeunload', onBeforeUnload)
  }
}

export function hasUnsaved(): boolean {
  return marks.size > 0
}

/**
 * True if the app can leave the page: no unsaved changes, or the parent accepts their loss. After a yes the marks are
 * gone, so the browser does not ask a second time (the logout loads the page again).
 */
export function confirmLeave(): boolean {
  if (marks.size === 0) return true
  if (!window.confirm(t.unsavedLeaveConfirm)) return false
  marks.clear()
  window.removeEventListener('beforeunload', onBeforeUnload)
  return true
}
