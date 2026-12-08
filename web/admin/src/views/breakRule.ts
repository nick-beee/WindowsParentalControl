import type { BreakRuleInput } from '../api/types'

/** The fields of a Break Rule or a Category Break Rule in the draft of the page: the switch and the two minute texts. */
export type BreakRuleFields = { enabled: boolean; use: string; pause: string }

export interface MinuteRange {
  min: number
  max: number
}

export function breakRuleFields(rule: { enabled: boolean; useMinutes: number; breakMinutes: number }): BreakRuleFields {
  return { enabled: rule.enabled, use: String(rule.useMinutes), pause: String(rule.breakMinutes) }
}

function minutesIn(text: string, range: MinuteRange): number | null {
  const trimmed = text.trim()
  const value = Number(trimmed)
  return trimmed !== '' && Number.isInteger(value) && value >= range.min && value <= range.max ? value : null
}

/** The body of the PUT for the fields, or null if N or M is not a whole number in its range. */
export function breakRuleBody(fields: BreakRuleFields, use: MinuteRange, pause: MinuteRange): BreakRuleInput | null {
  const useMinutes = minutesIn(fields.use, use)
  const breakMinutes = minutesIn(fields.pause, pause)
  if (useMinutes === null || breakMinutes === null) return null
  return { enabled: fields.enabled, useMinutes, breakMinutes }
}
