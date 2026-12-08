import { useCallback, useEffect, useState } from 'react'
import { useApi } from '../api/context'
import type { AppRule, Categories, Dashboard, DashboardQuery } from '../api/types'
import { errorMessage } from '../components/notices'
import { presetQuery } from './ActivityPanel'

/** The dashboard of a page reloads every 10 seconds, as on the old page. */
export const DASHBOARD_REFRESH_MS = 10_000

/** The query of a page that shows today: all users, today. */
export function todayQuery(now = new Date()): DashboardQuery {
  return { user: 'all', ...presetQuery('today', now) }
}

/**
 * The dashboard of the page that uses it (ADR 0018). It loads at the mount and every 10 seconds, and again when
 * `refresh` changes (the refresh button and each action). The page owns the interval: the interval stops when the
 * parent leaves the page. `tick` counts the loads; the cards of the page reload their own data with it.
 */
export function useDashboard(query: DashboardQuery, refresh = 0) {
  const api = useApi()
  const [data, setData] = useState<Dashboard | null>(null)
  const [tick, setTick] = useState(0)
  const { user, date, range } = query

  const reload = useCallback(async () => {
    try {
      setData(await api.getDashboard({ user, date, range }))
      setTick((n) => n + 1)
    } catch {
      // The next refresh tries again. A 401 reloads the page (client.ts).
    }
  }, [api, user, date, range])

  useEffect(() => {
    void reload()
    const id = window.setInterval(() => void reload(), DASHBOARD_REFRESH_MS)
    return () => window.clearInterval(id)
  }, [reload, refresh])

  return { data, tick, reload }
}

/** The categories and the App Rules (no interval: they change only through the page). */
export function useCategories(refresh = 0) {
  const api = useApi()
  const [categories, setCategories] = useState<Categories | null>(null)
  const [rules, setRules] = useState<AppRule[] | null>(null)
  const [error, setError] = useState<string | null>(null)

  const reload = useCallback(async () => {
    try {
      const [cats, ruleList] = await Promise.all([api.getCategories(), api.getAppRules()])
      setCategories(cats)
      setRules(ruleList.rules)
      setError(null)
    } catch (e) {
      setError(errorMessage(e))
    }
  }, [api])

  useEffect(() => {
    void reload()
  }, [reload, refresh])

  return { categories, rules, error, reload }
}

/** A counter that grows every `ms` milliseconds while the page is open (for the cards that reload with a tick). */
export function useTicker(ms: number, refresh = 0): number {
  const [tick, setTick] = useState(0)
  useEffect(() => {
    const id = window.setInterval(() => setTick((n) => n + 1), ms)
    return () => window.clearInterval(id)
  }, [ms])
  // Both counters only grow, so the sum changes with each of them.
  return tick + refresh
}
