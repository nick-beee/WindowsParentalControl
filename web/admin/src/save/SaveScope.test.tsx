import { act, fireEvent, render, renderHook, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { useMemo } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { NoticeProvider } from '../components/notices'
import { t } from '../i18n'
import { navigate, useHashRoute } from '../router'
import { isPartDirty, partFields } from './draft'
import { confirmLeave, hasUnsaved } from './guard'
import type { SavePart } from './plan'
import { SaveScope, useDraft, useSaveSection } from './SaveScope'

const LOADED = { name: 'alt' }

/** A card with one text field in the draft of the page. */
function Card({ send }: { send: (name: string) => Promise<unknown> }) {
  const { draft, setField } = useDraft()
  const values = partFields(LOADED, draft, 'card')
  const parts = useMemo<SavePart[]>(
    () => (isPartDirty(LOADED, draft, 'card') ? [{ id: 'card', label: 'Karte', run: () => send(partFields(LOADED, draft, 'card').name) }] : []),
    [draft, send],
  )
  useSaveSection('card', parts)
  return <input aria-label="Name" value={values.name} onChange={(e) => setField('card', 'name', e.target.value, LOADED.name)} />
}

function renderCard(send: (name: string) => Promise<unknown> = vi.fn(async () => {})) {
  render(
    <NoticeProvider>
      <SaveScope>
        <Card send={send} />
      </SaveScope>
    </NoticeProvider>,
  )
  return send
}

afterEach(() => {
  vi.restoreAllMocks()
})

describe('SaveScope (ADR 0018, decision 8)', () => {
  it('shows the bar only while the draft differs from the loaded data', async () => {
    renderCard()
    expect(screen.queryByRole('region', { name: t.saveBarLabel })).toBeNull()
    await userEvent.type(screen.getByLabelText('Name'), 'x')
    expect(screen.getByRole('region', { name: t.saveBarLabel })).toHaveTextContent(t.unsavedChanges(1))
    expect(screen.getByRole('region', { name: t.saveBarLabel })).toHaveTextContent('Karte')
    await userEvent.type(screen.getByLabelText('Name'), '{Backspace}')
    expect(screen.queryByRole('region', { name: t.saveBarLabel })).toBeNull()
  })

  it('discards the draft', async () => {
    const send = renderCard()
    await userEvent.type(screen.getByLabelText('Name'), 'x')
    await userEvent.click(screen.getByRole('button', { name: t.discard }))
    expect(screen.getByLabelText('Name')).toHaveValue('alt')
    expect(screen.queryByRole('region', { name: t.saveBarLabel })).toBeNull()
    expect(send).not.toHaveBeenCalled()
  })

  it('saves with the button and with Ctrl+S', async () => {
    const send = renderCard()
    await userEvent.type(screen.getByLabelText('Name'), '1')
    await userEvent.click(screen.getByRole('button', { name: t.save }))
    expect(send).toHaveBeenLastCalledWith('alt1')
    expect(await screen.findByText(t.changesSaved(1))).toBeInTheDocument()
    await userEvent.type(screen.getByLabelText('Name'), '2')
    fireEvent.keyDown(window, { key: 's', ctrlKey: true })
    await vi.waitFor(() => expect(send).toHaveBeenLastCalledWith('alt2'))
  })

  it('marks unsaved changes for the guard and asks the browser before the tab closes', async () => {
    renderCard()
    expect(hasUnsaved()).toBe(false)
    await userEvent.type(screen.getByLabelText('Name'), 'x')
    expect(hasUnsaved()).toBe(true)
    const event = new Event('beforeunload', { cancelable: true })
    window.dispatchEvent(event)
    expect(event.defaultPrevented).toBe(true)
    await userEvent.click(screen.getByRole('button', { name: t.discard }))
    expect(hasUnsaved()).toBe(false)
    const second = new Event('beforeunload', { cancelable: true })
    window.dispatchEvent(second)
    expect(second.defaultPrevented).toBe(false)
  })

  it('asks before the app leaves a page with unsaved changes', async () => {
    renderCard()
    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    expect(confirmLeave()).toBe(true)
    expect(confirm).not.toHaveBeenCalled()
    await userEvent.type(screen.getByLabelText('Name'), 'x')
    expect(confirmLeave()).toBe(false)
    expect(confirm).toHaveBeenCalledWith(t.unsavedLeaveConfirm)
    confirm.mockReturnValue(true)
    expect(confirmLeave()).toBe(true)
    // After a yes the browser does not ask a second time.
    expect(hasUnsaved()).toBe(false)
  })

  it('keeps the route when the parent does not leave, and changes it after a yes', async () => {
    const ROUTES = ['uebersicht', 'zeiten'] as const
    window.location.hash = '#/zeiten'
    const { result } = renderHook(() => useHashRoute(ROUTES, 'uebersicht'))
    renderCard()
    await userEvent.type(screen.getByLabelText('Name'), 'x')

    const confirm = vi.spyOn(window, 'confirm').mockReturnValue(false)
    act(() => {
      navigate('uebersicht')
      window.dispatchEvent(new HashChangeEvent('hashchange'))
    })
    expect(confirm).toHaveBeenCalledTimes(1)
    expect(result.current).toBe('zeiten')
    expect(window.location.hash).toBe('#/zeiten')

    confirm.mockReturnValue(true)
    act(() => {
      navigate('uebersicht')
      window.dispatchEvent(new HashChangeEvent('hashchange'))
    })
    expect(result.current).toBe('uebersicht')
  })
})
