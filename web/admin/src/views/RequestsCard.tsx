import { Hourglass } from 'lucide-react'
import type { GraceRequest } from '../api/types'
import { t } from '../i18n'

interface Props {
  requests: GraceRequest[] | null
  /** `extendEnd`: the approval also moves today's end to this time (bedtime-extension, design D2). */
  onResolve: (request: GraceRequest, action: 'approve' | 'decline', extendEnd?: string) => void
}

/**
 * The Grace Requests of today. A pending request gets approve and decline buttons; a request whose time does not fit
 * before today's end also gets "+N Min. und bis HH:MM Uhr" (the Fitting End of the service).
 */
export function RequestsCard({ requests, onResolve }: Props) {
  return (
    <section className="card" aria-labelledby="requests-title">
      <h2 id="requests-title"><Hourglass aria-hidden="true" />{t.requestsTitle}</h2>
      {requests === null ? (
        <div className="muted">{t.loading}</div>
      ) : requests.length === 0 ? (
        <div className="empty">{t.requestsEmpty}</div>
      ) : (
        <div className="table-responsive">
          <table className="table-stack">
            <thead>
              <tr>
                <th>{t.colUser}</th>
                <th>{t.colRequest}</th>
                <th>{t.colReason}</th>
                <th>{t.colAction}</th>
              </tr>
            </thead>
            <tbody>
              {requests.map((r) => {
                const status = String(r.status)
                return (
                  <tr key={r.id}>
                    <td>
                      <strong>{r.username}</strong>
                      <br />
                      <small>{r.createdAt}</small>
                    </td>
                    <td data-label={t.colRequest}>{t.requestMinutes(r.requestedMinutes)}</td>
                    <td className="wrap" data-label={t.colReason}>{r.reason ?? ''}</td>
                    <td className="actions-cell">
                      {status === 'PENDING' ? (
                        <div className="row">
                          {r.fitEnd && (
                            <button
                              type="button"
                              className="btn btn-sm btn-success"
                              title={t.approveUntilHint(r.fitEnd)}
                              onClick={() => onResolve(r, 'approve', r.fitEnd ?? undefined)}
                            >
                              {t.approveUntil(r.requestedMinutes, r.fitEnd)}
                            </button>
                          )}
                          <button type="button" className="btn btn-sm btn-success" onClick={() => onResolve(r, 'approve')}>
                            {t.approve}
                          </button>
                          <button type="button" className="btn btn-sm btn-danger" onClick={() => onResolve(r, 'decline')}>
                            {t.decline}
                          </button>
                        </div>
                      ) : (
                        <span className={`badge badge-${status === 'APPROVED' ? 'approved' : status === 'DECLINED' ? 'declined' : 'neutral'}`}>
                          {t.requestStatus(status)}
                        </span>
                      )}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
    </section>
  )
}
