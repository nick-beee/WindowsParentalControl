import { useCallback, useMemo, useState, type ReactNode } from 'react'
import type { DashboardQuery } from '../api/types'
import { ScheduleDialog } from '../dialogs/ScheduleDialog'
import { SaveScope } from '../save/SaveScope'
import { ActivityPanel, presetQuery, type DatePreset } from './ActivityPanel'
import { BlockedStartsPanel } from './BlockedStartsPanel'
import { BreaksCard } from './BreaksCard'
import { CategoriesPanel } from './CategoriesPanel'
import { TodayCard } from './TodayControls'
import { DASHBOARD_REFRESH_MS, todayQuery, useCategories, useDashboard, useTicker } from './usePageData'
import { UsersCard } from './UsersCard'

// The pages that the PC and the Policy Server share (ADR 0018). The cards use the client of the host (useApi), so on
// the server they call the routes of the selected device. Each page loads its own data and stops its interval when the
// parent leaves it. A page with fields has one SaveScope: one draft and one save bar for all its cards (decision 8).

function noop() {}

/**
 * "Zeiten & Pausen": the commands for today (bedtime-extension, they act at once and are not in the draft), the daily
 * time and the window of each child, the Breaks and the Category Breaks.
 */
export function TimesPage({ refresh }: { refresh: number }) {
  const query = useMemo(() => todayQuery(), [])
  const { data, tick, reload } = useDashboard(query, refresh)
  const [schedule, setSchedule] = useState<{ userId: number; username: string } | null>(null)
  const close = useCallback(() => setSchedule(null), [])
  return (
    <SaveScope>
      <TodayCard tick={tick} />
      <UsersCard users={data?.managedUsers ?? null} onManage={(userId, username) => setSchedule({ userId, username })} />
      <BreaksCard tick={tick} />
      {schedule && <ScheduleDialog userId={schedule.userId} username={schedule.username} onClose={close} onSaved={() => void reload()} />}
    </SaveScope>
  )
}

/** "Kategorien & Apps": the categories, the App Rules and the blocked starts of the day. */
export function AppsPage({ refresh }: { refresh: number }) {
  const { categories, rules, error, reload } = useCategories(refresh)
  // The blocked starts reload every 10 seconds, as with the dashboard of the old page.
  const tick = useTicker(DASHBOARD_REFRESH_MS, refresh)
  return (
    <SaveScope>
      <CategoriesPanel categories={categories} rules={rules} loadError={error} reload={reload} reloadDashboard={noop} />
      <BlockedStartsPanel tick={tick} />
    </SaveScope>
  )
}

/** The filter of the page "Nutzung". The app keeps it, so it stays when the parent opens another page. */
export interface UsageFilter {
  query: DashboardQuery
  preset: DatePreset
}

export function initialUsageFilter(): UsageFilter {
  return { query: todayQuery(), preset: 'today' }
}

/** "Nutzung": the timeline and the App Usage for the filter, with the category of each app. */
export function UsagePage({
  filter,
  onFilter,
  refresh,
  before,
}: {
  filter: UsageFilter
  onFilter: (update: (f: UsageFilter) => UsageFilter) => void
  refresh: number
  /** A card above the App Usage (the day summaries of the server). */
  before?: ReactNode
}) {
  const { data, reload } = useDashboard(filter.query, refresh)
  const cats = useCategories(refresh)
  return (
    <>
      {before}
      <ActivityPanel
        data={data}
        query={filter.query}
        preset={filter.preset}
        onUser={(user) => onFilter((f) => ({ ...f, query: { ...f.query, user } }))}
        onPreset={(preset) => onFilter((f) => ({ preset, query: { ...f.query, ...presetQuery(preset) } }))}
        onDate={(date) => onFilter((f) => ({ preset: 'custom', query: { ...f.query, date, range: 'day' } }))}
        rules={cats.rules}
        reloadCategories={cats.reload}
        reloadDashboard={() => void reload()}
      />
    </>
  )
}
