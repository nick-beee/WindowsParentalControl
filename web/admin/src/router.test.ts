import { act, renderHook } from '@testing-library/react'
import { describe, expect, it } from 'vitest'
import { navigate, resolveRoute, routeFromHash, routeHref, useHashRoute } from './router'

const ROUTES = ['uebersicht', 'zeiten', 'pcs'] as const

describe('hash routes (ADR 0018)', () => {
  it('reads the route of a hash', () => {
    expect(routeHref('zeiten')).toBe('#/zeiten')
    expect(routeFromHash('#/zeiten')).toBe('zeiten')
    expect(routeFromHash('#zeiten')).toBe('zeiten')
    expect(routeFromHash('#/zeiten/x?y=1')).toBe('zeiten')
    expect(routeFromHash('')).toBe('')
  })

  it('gives the fallback for an empty or unknown hash', () => {
    expect(resolveRoute('#/pcs', ROUTES, 'uebersicht')).toBe('pcs')
    expect(resolveRoute('', ROUTES, 'uebersicht')).toBe('uebersicht')
    expect(resolveRoute('#/gibtsnicht', ROUTES, 'uebersicht')).toBe('uebersicht')
    expect(resolveRoute('#/constructor', ROUTES, 'uebersicht')).toBe('uebersicht')
  })

  it('follows the hash, the back button and a deep link', () => {
    window.history.replaceState(null, '', '/admin#/zeiten')
    const { result } = renderHook(() => useHashRoute(ROUTES, 'uebersicht'))
    expect(result.current).toBe('zeiten')
    act(() => {
      navigate('pcs')
      window.dispatchEvent(new HashChangeEvent('hashchange'))
    })
    expect(result.current).toBe('pcs')
    expect(window.location.hash).toBe('#/pcs')
  })

  it('shows the fallback in the address for an unknown hash, without a new history entry', () => {
    window.history.replaceState(null, '', '/admin#/gibtsnicht')
    const before = window.history.length
    const { result } = renderHook(() => useHashRoute(ROUTES, 'uebersicht'))
    expect(result.current).toBe('uebersicht')
    expect(window.location.hash).toBe('#/uebersicht')
    expect(window.history.length).toBe(before)
  })
})
