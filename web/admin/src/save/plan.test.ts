import { describe, expect, it, vi } from 'vitest'
import { runSavePlan, type SavePart } from './plan'

const text = (e: unknown) => (e instanceof Error ? e.message : 'unknown')

function part(id: string, run: () => Promise<unknown>, validate?: () => string | null): SavePart {
  return { id, label: `Label ${id}`, run, validate }
}

describe('save plan of a page (ADR 0018, decision 8)', () => {
  it('sends each part in the order of the plan', async () => {
    const order: string[] = []
    const result = await runSavePlan(
      [part('a', async () => order.push('a')), part('b', async () => order.push('b'))],
      text,
    )
    expect(order).toEqual(['a', 'b'])
    expect(result).toEqual({ sent: true, saved: ['a', 'b'], failed: [] })
  })

  it('sends nothing while one part is invalid', async () => {
    const run = vi.fn(async () => {})
    const result = await runSavePlan([part('a', run), part('b', run, () => 'Zu klein')], text)
    expect(run).not.toHaveBeenCalled()
    expect(result).toEqual({ sent: false, saved: [], failed: [{ id: 'b', label: 'Label b', message: 'Zu klein' }] })
  })

  it('continues after a part that the host refuses and reports it with its text', async () => {
    const last = vi.fn(async () => {})
    const result = await runSavePlan(
      [part('a', async () => {}), part('b', () => Promise.reject(new Error('Abgelehnt'))), part('c', last)],
      text,
    )
    expect(last).toHaveBeenCalled()
    expect(result).toEqual({ sent: true, saved: ['a', 'c'], failed: [{ id: 'b', label: 'Label b', message: 'Abgelehnt' }] })
  })

  it('gives an empty result for an empty plan', async () => {
    expect(await runSavePlan([], text)).toEqual({ sent: true, saved: [], failed: [] })
  })
})
