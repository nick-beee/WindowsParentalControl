import { describe, expect, it } from 'vitest'
import { EMPTY_DRAFT, dirtyFields, dropParts, isPartDirty, partFields, setDraftField } from './draft'

const loaded = { enabled: true, use: '45', pause: '10' }

describe('draft of a page (ADR 0018, decision 8)', () => {
  it('keeps only the fields that differ from the loaded values', () => {
    const draft = setDraftField(EMPTY_DRAFT, 'break:7', 'use', '30', loaded.use)
    expect(draft).toEqual({ 'break:7': { use: '30' } })
    expect(partFields(loaded, draft, 'break:7')).toEqual({ enabled: true, use: '30', pause: '10' })
    expect(dirtyFields(loaded, draft, 'break:7')).toEqual(['use'])
    expect(isPartDirty(loaded, draft, 'break:7')).toBe(true)
    expect(isPartDirty(loaded, draft, 'break:8')).toBe(false)
  })

  it('removes a change when the parent types the loaded value again', () => {
    let draft = setDraftField(EMPTY_DRAFT, 'break:7', 'use', '30', loaded.use)
    draft = setDraftField(draft, 'break:7', 'enabled', false, loaded.enabled)
    draft = setDraftField(draft, 'break:7', 'use', '45', loaded.use)
    expect(draft).toEqual({ 'break:7': { enabled: false } })
    draft = setDraftField(draft, 'break:7', 'enabled', true, loaded.enabled)
    expect(draft).toEqual({})
  })

  it('does not change the draft that it gets', () => {
    const first = setDraftField(EMPTY_DRAFT, 'a', 'x', '1', '')
    const second = setDraftField(first, 'a', 'y', '2', '')
    expect(first).toEqual({ a: { x: '1' } })
    expect(second).toEqual({ a: { x: '1', y: '2' } })
  })

  it('keeps an edit when the host sends new data, and is clean when the host has the same value', () => {
    const draft = setDraftField(EMPTY_DRAFT, 'break:7', 'use', '30', loaded.use)
    const reloaded = { ...loaded, pause: '15' }
    expect(partFields(reloaded, draft, 'break:7')).toEqual({ enabled: true, use: '30', pause: '15' })
    // The host now has the value of the draft: the part is not dirty.
    expect(isPartDirty({ ...loaded, use: '30' }, draft, 'break:7')).toBe(false)
  })

  it('ignores a field that the part does not have', () => {
    const draft = { p: { other: 'x' } }
    expect(partFields(loaded, draft, 'p')).toEqual(loaded)
    expect(isPartDirty(loaded, draft, 'p')).toBe(false)
  })

  it('drops the saved parts, but not a part that changed during the save', () => {
    const atStart = { a: { x: '1' }, b: { x: '2' }, c: { x: '3' } }
    const now = { ...atStart, b: { x: '22' } }
    expect(dropParts(now, ['a', 'b'], atStart)).toEqual({ b: { x: '22' }, c: { x: '3' } })
    expect(dropParts(now, ['a', 'b'])).toEqual({ c: { x: '3' } })
  })
})
