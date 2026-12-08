import { Coffee, Lock, Play } from 'lucide-react'
import type { ReactNode } from 'react'
import { t } from '../i18n'
import { NO_LIMIT_MINUTES, type ChildStateKind, type ChildTileModel } from './overview'

export interface ChildTileActions {
  lock: () => void
  grant: (minutes: number) => void
  endBreak: () => void
}

const STATE_BADGE: Record<ChildStateKind, string> = {
  active: 'badge badge-approved',
  locked: 'badge badge-pending',
  break: 'badge badge-admin',
  signedOut: 'badge badge-neutral',
  timeUp: 'badge badge-declined',
}

/** The share of the allowance that the child used, 0 to 100. */
function usedPercent(used: number, allowed: number): number {
  if (allowed <= 0) return 100
  return Math.min(100, Math.round((used / allowed) * 100))
}

/**
 * One child on the page "Übersicht" (ADR 0018): the minutes of today, the state, the next Break, the block "Heute"
 * (bedtime-extension) and the quick actions.
 * The name comes from the PC: React renders it as text.
 */
export function ChildTile({ tile, actions, today }: { tile: ChildTileModel; actions: ChildTileActions; today?: ReactNode }) {
  const { username, used, allowed, left, state } = tile
  const limited = allowed !== null && allowed < NO_LIMIT_MINUTES
  return (
    <article className="child-tile" aria-label={username}>
      <div className="child-head">
        <span className="avatar" aria-hidden="true">
          {username.slice(0, 1).toUpperCase()}
        </span>
        <strong className="child-name">{username}</strong>
        {state && <span className={STATE_BADGE[state.kind]}>{state.label}</span>}
      </div>

      <div className="child-time">
        {left !== null ? (
          <span className="child-big">{t.overviewLeft(left)}</span>
        ) : allowed !== null && !limited ? (
          <span className="child-big">{t.overviewNoLimit}</span>
        ) : (
          <span className="child-big muted">{t.dash}</span>
        )}
        {used !== null && (
          <span className="muted">
            {t.overviewUsed(used)}
            {limited && ` ${t.overviewOf(allowed)}`}
          </span>
        )}
      </div>
      {limited && used !== null && (
        <div className="meter" role="meter" aria-valuemin={0} aria-valuemax={allowed} aria-valuenow={Math.min(used, allowed)} aria-label={t.overviewMeter(used, allowed)}>
          <div className="meter-bar" data-level={usedPercent(used, allowed) >= 90 ? 'high' : 'ok'} style={{ width: `${usedPercent(used, allowed)}%` }} />
        </div>
      )}

      {tile.nextBreak && (
        <p className="child-line">
          <Coffee aria-hidden="true" />
          {tile.nextBreak}
        </p>
      )}
      {tile.note && <p className="child-note">{tile.note}</p>}
      {today}

      <div className="row child-actions" role="group" aria-label={t.childActionsLabel(username)}>
        {tile.canLock && (
          <button type="button" className="btn btn-sm btn-warning" onClick={actions.lock}>
            <Lock aria-hidden="true" />
            {t.actionLock}
          </button>
        )}
        {[15, 30].map((minutes) => (
          <button key={minutes} type="button" className="btn btn-sm btn-success" onClick={() => actions.grant(minutes)}>
            {t.actionGrant(minutes)}
          </button>
        ))}
        {tile.canEndBreak && (
          <button type="button" className="btn btn-sm btn-secondary" onClick={actions.endBreak}>
            <Play aria-hidden="true" />
            {t.breakEnd}
          </button>
        )}
      </div>
    </article>
  )
}
