import { AppWindow, Camera, ChartColumn, Clock, LayoutDashboard, LogOut, RefreshCw, Rocket, Settings, Users } from 'lucide-react'
import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { ADMIN_PAGE, ApiError, api } from '../api/client'
import type { BreakStatus, GraceRequest, PromptSend, UpdateCheck } from '../api/types'
import { AppShell, Page, type NavItem } from '../components/AppShell'
import { NoticeProvider, errorMessage, useNotify } from '../components/notices'
import { LockDialog } from '../dialogs/LockDialog'
import { PromptDialog } from '../dialogs/PromptDialog'
import { ScheduleDialog } from '../dialogs/ScheduleDialog'
import { t } from '../i18n'
import { navigate, routeHref, useHashRoute } from '../router'
import { confirmLeave } from '../save/guard'
import { CapturePanel } from './CapturePanel'
import { ChildTile } from './ChildTile'
import { pcChildTiles } from './overview'
import { AppsPage, TimesPage, UsagePage, initialUsageFilter, type UsageFilter } from './pages'
import { RequestsCard } from './RequestsCard'
import { SessionsCard, type SessionActions } from './SessionsCard'
import { SettingsPanel } from './SettingsPanel'
import { TodayControls, useToday } from './TodayControls'
import { UpdatePanel } from './UpdatePanel'
import { todayQuery, useDashboard } from './usePageData'
import { useCaptures } from './useCaptures'

export { DASHBOARD_REFRESH_MS } from './usePageData'

/** The pages of the PC (ADR 0018), in the order of the sidebar. */
export const PC_ROUTES = ['uebersicht', 'zeiten', 'bildschirm', 'apps', 'nutzung', 'einstellungen', 'update'] as const
export type PcRoute = (typeof PC_ROUTES)[number]

export function AdminApp({ version }: { version: string }) {
  return (
    <NoticeProvider>
      <AdminPage version={version} />
    </NoticeProvider>
  )
}

/**
 * The signed-in page of the PC. The frame (AppShell, ADR 0018) has one page for each item of the sidebar; only the page
 * of the route mounts, loads and refreshes its data.
 */
function AdminPage({ version }: { version: string }) {
  const route = useHashRoute(PC_ROUTES, 'uebersicht')
  // The refresh button and each action of a page count up; the page of the route then loads again.
  const [refresh, setRefresh] = useState(0)
  const bump = useCallback(() => setRefresh((n) => n + 1), [])
  const [usageFilter, setUsageFilter] = useState<UsageFilter>(initialUsageFilter)
  const [update, setUpdate] = useState<UpdateCheck | null>(null)
  // A capture that the parent asked for on the overview: the page "Bildschirm" sends it and shows the result.
  const [captureFor, setCaptureFor] = useState<string | null>(null)

  async function logout() {
    if (!confirmLeave()) return
    try {
      await api.logout()
    } finally {
      window.location.assign(ADMIN_PAGE)
    }
  }

  const nav: NavItem[] = [
    { id: 'uebersicht', label: t.navOverview, icon: LayoutDashboard },
    { id: 'zeiten', label: t.navTimes, icon: Clock },
    { id: 'bildschirm', label: t.navScreen, icon: Camera },
    { id: 'apps', label: t.navApps, icon: AppWindow },
    { id: 'nutzung', label: t.navUsage, icon: ChartColumn },
    { id: 'einstellungen', label: t.navSettings, icon: Settings },
    { id: 'update', label: t.navUpdate, icon: Rocket },
  ]

  let content: ReactNode
  switch (route) {
    case 'zeiten':
      content = <TimesPage refresh={refresh} />
      break
    case 'bildschirm':
      content = <ScreenPage refresh={refresh} captureFor={captureFor} onCaptureSent={() => setCaptureFor(null)} />
      break
    case 'apps':
      content = <AppsPage refresh={refresh} />
      break
    case 'nutzung':
      content = <UsagePage filter={usageFilter} onFilter={setUsageFilter} refresh={refresh} />
      break
    case 'einstellungen':
      content = <SettingsPanel />
      break
    case 'update':
      content = <UpdatePanel onChecked={setUpdate} />
      break
    default:
      content = (
        <OverviewPage
          refresh={refresh}
          onChanged={bump}
          onCapture={(username) => {
            setCaptureFor(username)
            navigate('bildschirm')
          }}
        />
      )
  }

  return (
    <AppShell
      subtitle={t.shellPc}
      version={version}
      nav={nav}
      active={route}
      badges={
        update?.hasUpdate &&
        route !== 'update' && (
          <a href={routeHref('update')} className="badge badge-approved" title={t.updateAvailableLink}>
            <Rocket aria-hidden="true" className="size-3.5" /> {t.updateAvailableBadge(`v${update.latestVersion ?? ''}`)}
          </a>
        )
      }
      actions={
        <>
          <button type="button" className="btn btn-icon" aria-label={t.refresh} title={t.refresh} onClick={bump}>
            <RefreshCw aria-hidden="true" />
          </button>
          <button type="button" className="btn btn-secondary btn-sm" onClick={() => void logout()}>
            <LogOut aria-hidden="true" />
            <span className="max-sm:sr-only">{t.logout}</span>
          </button>
        </>
      }
    >
      <Page>{content}</Page>
    </AppShell>
  )
}

type Dialog =
  | { kind: 'lock'; sessionId: number; username: string }
  | { kind: 'prompt'; username: string }
  | { kind: 'schedule'; userId: number; username: string }
  | null

/**
 * The page "Übersicht" of the PC: one tile for each child (the minutes of today, the state, the next Break and the
 * quick actions), the live sessions with all their actions, and the Grace Requests.
 */
function OverviewPage({ refresh, onChanged, onCapture }: { refresh: number; onChanged: () => void; onCapture: (username: string) => void }) {
  const notify = useNotify()
  const query = useMemo(() => todayQuery(), [])
  const { data, tick, reload } = useDashboard(query, refresh)
  const [breaks, setBreaks] = useState<BreakStatus[]>([])
  const [dialog, setDialog] = useState<Dialog>(null)
  // The block "Heute" of each tile (bedtime-extension): it loads with the dashboard.
  const today = useToday(tick)

  // The Break state reloads with each load of the dashboard (tick 0: no dashboard yet).
  useEffect(() => {
    if (tick === 0) return
    let live = true
    api
      .getBreaks()
      .then((items) => live && setBreaks(items))
      .catch(() => {})
    return () => {
      live = false
    }
  }, [tick])

  const run = useCallback(
    async (action: () => Promise<unknown>, success?: string) => {
      try {
        await action()
        if (success) notify.ok(success)
      } catch (e) {
        notify.error(errorMessage(e))
      }
      void reload()
      onChanged()
    },
    [notify, reload, onChanged],
  )

  // bonus-moves-today-end, design D6: a grant can move today's end; the note names it and the block "Heute" loads again.
  async function showMovedEnd(username: string, todayEnd: string | undefined) {
    if (!todayEnd) return
    notify.ok(t.todayMoved(username, todayEnd))
    await today.reload()
  }

  function grant(userId: number, username: string, minutes: number) {
    if (!window.confirm(t.confirmGrant(minutes, username))) return
    void run(async () => {
      const result = await api.grantMinutes(userId, minutes)
      await showMovedEnd(username, result.todayEnd)
    })
  }

  function endBreak(userId: number, username: string) {
    if (!window.confirm(t.confirmEndBreak(username))) return
    void (async () => {
      try {
        await api.endBreak(userId)
        notify.ok(t.breakEnded(username))
      } catch (e) {
        notify.error(e instanceof ApiError && e.status === 409 ? t.breakNotRunning : errorMessage(e))
      }
      void reload()
    })()
  }

  const sessionActions: SessionActions = {
    prompt: (username) => setDialog({ kind: 'prompt', username }),
    capture: onCapture,
    schedule: (userId, username) => setDialog({ kind: 'schedule', userId, username }),
    lock: (sessionId, username) => setDialog({ kind: 'lock', sessionId, username }),
    grant,
    logoff: (sessionId) => {
      if (window.confirm(t.confirmLogoff(sessionId))) void run(() => api.forceLogoff(sessionId))
    },
  }

  function resolve(request: GraceRequest, action: 'approve' | 'decline') {
    void run(async () => {
      const result = await api.resolveRequest(request.id, action, action === 'approve' ? request.requestedMinutes : 0)
      await showMovedEnd(request.username, result.todayEnd)
    })
  }

  function sendPrompt(prompt: PromptSend) {
    setDialog(null)
    void (async () => {
      try {
        await api.sendPrompt(prompt)
        notify.ok(t.promptSent(prompt.username))
        void reload()
      } catch (e) {
        notify.error(t.promptFailed(errorMessage(e)))
      }
    })()
  }

  function lock(sessionId: number, seconds: number) {
    setDialog(null)
    void run(async () => {
      const res = await api.lockSession(sessionId, seconds)
      if (res.message) notify.ok(res.message)
    })
  }

  const closeDialog = useCallback(() => setDialog(null), [])
  const tiles = data ? pcChildTiles(data.sessions, data.managedUsers, breaks) : null
  const todayBlock = (userId: number) => {
    const item = today.items?.find((i) => i.userId === userId)
    return item ? <TodayControls item={item} onChange={today.update} /> : null
  }

  return (
    <>
      <section className="card" aria-labelledby="children-title">
        <h2 id="children-title">
          <Users aria-hidden="true" />
          {t.overviewChildren}
        </h2>
        {tiles === null ? (
          <div className="muted">{t.loading}</div>
        ) : tiles.length === 0 ? (
          <div className="empty">{t.overviewNoChildren}</div>
        ) : (
          <div className="tile-grid">
            {tiles.map((tile) => (
              <ChildTile
                key={tile.userId}
                tile={tile}
                actions={{
                  lock: () => tile.sessionId !== null && setDialog({ kind: 'lock', sessionId: tile.sessionId, username: tile.username }),
                  grant: (minutes) => grant(tile.userId, tile.username, minutes),
                  endBreak: () => endBreak(tile.userId, tile.username),
                }}
                today={todayBlock(tile.userId)}
              />
            ))}
          </div>
        )}
      </section>
      <div className="card-grid">
        <SessionsCard sessions={data?.sessions ?? null} actions={sessionActions} />
        <RequestsCard requests={data?.requests ?? null} onResolve={resolve} />
      </div>

      {dialog?.kind === 'lock' && (
        <LockDialog username={dialog.username} onClose={closeDialog} onConfirm={(seconds) => lock(dialog.sessionId, seconds)} />
      )}
      {dialog?.kind === 'prompt' && <PromptDialog username={dialog.username} onClose={closeDialog} onSend={sendPrompt} />}
      {dialog?.kind === 'schedule' && (
        <ScheduleDialog userId={dialog.userId} username={dialog.username} onClose={closeDialog} onSaved={() => void reload()} />
      )}
    </>
  )
}

/** The page "Bildschirm": the screen captures of the active child, the watch mode and the send to Telegram. */
function ScreenPage({ refresh, captureFor, onCaptureSent }: { refresh: number; captureFor: string | null; onCaptureSent: () => void }) {
  const query = useMemo(() => todayQuery(), [])
  const { data, tick } = useDashboard(query, refresh)
  const activeChildren = useMemo(
    () => (data?.sessions ?? []).filter((s) => s.isRestricted && !s.isLocked).map((s) => s.username),
    [data],
  )
  const captures = useCaptures('all', activeChildren, tick)
  const { captureNow } = captures

  // A capture from the overview: send it once (also with the double effects of StrictMode).
  const sent = useRef<string | null>(null)
  useEffect(() => {
    if (!captureFor) {
      sent.current = null
      return
    }
    if (sent.current === captureFor) return
    sent.current = captureFor
    void captureNow(captureFor)
    onCaptureSent()
  }, [captureFor, captureNow, onCaptureSent])

  return <CapturePanel state={captures} />
}
