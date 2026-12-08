import { describe, expect, it } from 'vitest'
import { BREAK_BREAK_MINUTES, BREAK_USE_MINUTES } from '../api/types'
import { breakRuleBody, breakRuleFields } from './breakRule'

const body = (use: string, pause: string, enabled = true) =>
  breakRuleBody({ enabled, use, pause }, BREAK_USE_MINUTES, BREAK_BREAK_MINUTES)

describe('breakRuleBody', () => {
  it('accepts the limits of the ranges', () => {
    expect(body('10', '5')).toEqual({ enabled: true, useMinutes: 10, breakMinutes: 5 })
    expect(body(' 240 ', '120', false)).toEqual({ enabled: false, useMinutes: 240, breakMinutes: 120 })
  })

  it.each([
    ['9', '5'],
    ['241', '5'],
    ['10', '4'],
    ['10', '121'],
    ['10.5', '5'],
    ['', '5'],
    ['10', ''],
    ['abc', '5'],
  ])('refuses N=%s, M=%s', (use, pause) => {
    expect(body(use, pause)).toBeNull()
  })

  it('makes the fields of a saved rule', () => {
    expect(breakRuleFields({ enabled: false, useMinutes: 45, breakMinutes: 10 })).toEqual({ enabled: false, use: '45', pause: '10' })
  })
})
