/**
 * The save plan of a page (ADR 0018, decision 8): one entry for each dirty part. The save bar runs the plan. It sends
 * nothing while one part is invalid. Then it sends the parts one after the other; a part that fails does not stop the
 * parts after it, because the parts are independent (each one has its own route).
 */

export interface SavePart {
  /** The part id of the draft. */
  id: string
  /** The German name of the part for the save bar, for example "Pausen: Kid". */
  label: string
  /** The error text of an invalid part, or null. */
  validate?: () => string | null
  /** Sends the part to the host. */
  run: () => Promise<unknown>
}

export interface SaveFailure {
  id: string
  label: string
  message: string
}

export interface SaveResult {
  /** False if a part was invalid: the plan sent no request. */
  sent: boolean
  /** The ids of the parts that the host accepted. */
  saved: string[]
  failed: SaveFailure[]
}

export async function runSavePlan(parts: readonly SavePart[], errorText: (error: unknown) => string): Promise<SaveResult> {
  const invalid: SaveFailure[] = []
  for (const part of parts) {
    const message = part.validate?.() ?? null
    if (message !== null) invalid.push({ id: part.id, label: part.label, message })
  }
  if (invalid.length > 0) return { sent: false, saved: [], failed: invalid }

  const saved: string[] = []
  const failed: SaveFailure[] = []
  for (const part of parts) {
    try {
      await part.run()
      saved.push(part.id)
    } catch (error) {
      failed.push({ id: part.id, label: part.label, message: errorText(error) })
    }
  }
  return { sent: true, saved, failed }
}
