import { CircleAlert, Save, Undo2 } from 'lucide-react'
import { createContext, useCallback, useContext, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { errorMessage, useNotify } from '../components/notices'
import { t } from '../i18n'
import { EMPTY_DRAFT, dropParts, setDraftField, type Draft, type FieldValue } from './draft'
import { markUnsaved } from './guard'
import { runSavePlan, type SaveFailure, type SavePart } from './plan'

interface Section {
  parts: readonly SavePart[]
  /** Loads the data of the section again after a save. */
  reload?: () => Promise<unknown>
}

interface Scope {
  draft: Draft
  /** Sets one field of a part. `loaded` is the value of the host: a field that equals it is not a change. */
  setField: (partId: string, field: string, value: FieldValue, loaded: FieldValue) => void
  /** The part ids that the last save did not store. */
  failedIds: ReadonlySet<string>
  saving: boolean
  register: (sectionId: string, section: Section | null) => void
}

const ScopeContext = createContext<Scope | null>(null)

function useScope(): Scope {
  const scope = useContext(ScopeContext)
  if (!scope) throw new Error('A card with a draft needs a SaveScope above it.')
  return scope
}

/** The draft of the page, for a card that shows and changes its fields. */
export function useDraft(): Pick<Scope, 'draft' | 'setField' | 'failedIds' | 'saving'> {
  return useScope()
}

/**
 * Gives the save bar the dirty parts of a card. `parts` must keep its identity while nothing changes (useMemo), because
 * each new list goes to the save bar.
 */
export function useSaveSection(sectionId: string, parts: readonly SavePart[], reload?: () => Promise<unknown>): void {
  const { register } = useScope()
  useEffect(() => {
    register(sectionId, { parts, reload })
  }, [register, sectionId, parts, reload])
  useEffect(() => () => register(sectionId, null), [register, sectionId])
}

/**
 * The save model of one page (ADR 0018, decision 8): the cards below it write their edits to one draft, and one bar at
 * the bottom of the page saves or discards all of them. The bar shows only while the draft differs from the data of the
 * host. A part that the host refuses stays in the draft, and the bar names it with the text of the host.
 */
export function SaveScope({ children }: { children: ReactNode }) {
  const notify = useNotify()
  const [draft, setDraft] = useState<Draft>(EMPTY_DRAFT)
  const [sections, setSections] = useState<Readonly<Record<string, Section>>>({})
  const [failures, setFailures] = useState<readonly SaveFailure[]>([])
  const [saving, setSaving] = useState(false)

  const register = useCallback((sectionId: string, section: Section | null) => {
    setSections((all) => {
      if (section === null) {
        if (!(sectionId in all)) return all
        return Object.fromEntries(Object.entries(all).filter(([id]) => id !== sectionId))
      }
      const old = all[sectionId]
      if (old && old.parts === section.parts && old.reload === section.reload) return all
      return { ...all, [sectionId]: section }
    })
  }, [])

  const setField = useCallback((partId: string, field: string, value: FieldValue, loaded: FieldValue) => {
    setDraft((d) => setDraftField(d, partId, field, value, loaded))
    // An edit of a part removes its old error.
    setFailures((list) => (list.some((f) => f.id === partId) ? list.filter((f) => f.id !== partId) : list))
  }, [])

  const parts = useMemo(() => Object.values(sections).flatMap((s) => s.parts), [sections])
  const dirty = parts.length > 0

  useEffect(() => (dirty ? markUnsaved() : undefined), [dirty])

  const discard = useCallback(() => {
    setDraft(EMPTY_DRAFT)
    setFailures([])
  }, [])

  // The newest values for the save, also for the key handler.
  const live = useRef({ parts, sections, draft, saving })
  useEffect(() => {
    live.current = { parts, sections, draft, saving }
  })

  const save = useCallback(async () => {
    const now = live.current
    if (now.saving || now.parts.length === 0) return
    setSaving(true)
    try {
      const result = await runSavePlan(now.parts, errorMessage)
      if (result.saved.length > 0) {
        // First the new data of the host, then the end of the draft: the fields do not show the old values between.
        await Promise.all(Object.values(now.sections).map((s) => s.reload?.()))
        setDraft((d) => dropParts(d, result.saved, now.draft))
      }
      setFailures(result.failed)
      if (result.failed.length === 0) notify.ok(t.changesSaved(result.saved.length))
      else if (result.saved.length > 0) notify.error(t.changesSavedPartly(result.saved.length, now.parts.length))
    } finally {
      setSaving(false)
    }
  }, [notify])

  // Ctrl+S or Cmd+S saves the page, as in an editor.
  useEffect(() => {
    if (!dirty) return
    const onKey = (e: KeyboardEvent) => {
      if ((e.ctrlKey || e.metaKey) && !e.altKey && e.key.toLowerCase() === 's') {
        e.preventDefault()
        void save()
      }
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [dirty, save])

  const shownFailures = useMemo(() => failures.filter((f) => parts.some((p) => p.id === f.id)), [failures, parts])
  const failedIds = useMemo(() => new Set(shownFailures.map((f) => f.id)), [shownFailures])
  const scope = useMemo<Scope>(() => ({ draft, setField, failedIds, saving, register }), [draft, setField, failedIds, saving, register])

  return (
    <ScopeContext.Provider value={scope}>
      {children}
      {dirty && (
        <div className="save-bar" role="region" aria-label={t.saveBarLabel} data-failed={shownFailures.length > 0}>
          <div className="save-bar-row">
            <span className="save-bar-dot" aria-hidden="true" />
            <div className="save-bar-text">
              <strong aria-live="polite">{t.unsavedChanges(parts.length)}</strong>
              <span className="save-bar-parts">{parts.map((p) => p.label).join(' · ')}</span>
            </div>
            <div className="save-bar-actions">
              <button type="button" className="btn btn-secondary" disabled={saving} onClick={discard}>
                <Undo2 aria-hidden="true" />
                {t.discard}
              </button>
              <button type="button" className="btn btn-primary" disabled={saving} onClick={() => void save()}>
                <Save aria-hidden="true" />
                {saving ? t.saving : t.save}
              </button>
            </div>
          </div>
          {shownFailures.length > 0 && (
            <ul className="save-bar-errors" role="alert">
              {shownFailures.map((f) => (
                <li key={f.id}>
                  <CircleAlert aria-hidden="true" />
                  <span>
                    <strong>{f.label}</strong>
                    {': '}
                    {f.message}
                  </span>
                </li>
              ))}
            </ul>
          )}
        </div>
      )}
    </ScopeContext.Provider>
  )
}
