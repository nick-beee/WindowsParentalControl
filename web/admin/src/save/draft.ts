/**
 * The draft of a page (ADR 0018, decision 8). A page has parts: one Break Rule, one Category Limit, one App Rule, the
 * settings. The draft holds only the fields that the parent changed, so a reload of the page data never overwrites an
 * edit, and a part is dirty only while one of its changed fields differs from the loaded value.
 */

export type FieldValue = string | boolean
export type Fields = Readonly<Record<string, FieldValue>>
/** Part id → the changed fields of the part. */
export type Draft = Readonly<Record<string, Fields>>

export const EMPTY_DRAFT: Draft = Object.freeze({})

function without<V>(record: Readonly<Record<string, V>>, keys: readonly string[]): Record<string, V> {
  return Object.fromEntries(Object.entries(record).filter(([key]) => !keys.includes(key)))
}

/** The draft with one changed field. A value that equals the loaded value removes the change. */
export function setDraftField(draft: Draft, partId: string, field: string, value: FieldValue, loaded: FieldValue): Draft {
  const fields = without(draft[partId] ?? {}, [field])
  if (value !== loaded) fields[field] = value
  const next = without(draft, [partId])
  if (Object.keys(fields).length > 0) next[partId] = fields
  return next
}

/** The values that the page shows for a part: the loaded values with the changes of the draft. */
export function partFields<T extends Fields>(loaded: T, draft: Draft, partId: string): T {
  const changes = draft[partId]
  if (!changes) return loaded
  const merged: Record<string, FieldValue> = { ...loaded }
  for (const key of Object.keys(loaded)) {
    const value = changes[key]
    if (value !== undefined) merged[key] = value
  }
  return merged as T
}

/** The fields of a part that differ from the loaded values. */
export function dirtyFields(loaded: Fields, draft: Draft, partId: string): string[] {
  const changes = draft[partId]
  if (!changes) return []
  return Object.keys(loaded).filter((key) => changes[key] !== undefined && changes[key] !== loaded[key])
}

export function isPartDirty(loaded: Fields, draft: Draft, partId: string): boolean {
  return dirtyFields(loaded, draft, partId).length > 0
}

/**
 * The draft without the given parts. With `unchangedSince`, a part stays if the parent changed it after that draft
 * (an edit during a save is not lost).
 */
export function dropParts(draft: Draft, partIds: readonly string[], unchangedSince?: Draft): Draft {
  return without(
    draft,
    partIds.filter((id) => unchangedSince === undefined || unchangedSince[id] === draft[id]),
  )
}
