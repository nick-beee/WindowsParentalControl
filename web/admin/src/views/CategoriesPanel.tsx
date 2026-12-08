import { FolderTree, Globe, Monitor, Plus, Ruler, Save, Trash2 } from 'lucide-react'
import { useState } from 'react'
import { useApi, useHost } from '../api/context'
import type { AppRule, Categories, Category, CategoryLimitRow, RuleMatchType } from '../api/types'
import { CategorySelect } from '../components/CategorySelect'
import { errorMessage, useNotify } from '../components/notices'
import { formatMinutes, minutesOrNull, minutesText } from '../format'
import { t } from '../i18n'

interface Props {
  categories: Categories | null
  rules: AppRule[] | null
  loadError: string | null
  /** Loads the categories and the rules again. */
  reload: () => Promise<void>
  /** Loads the dashboard again (the App Usage table shows the file rules). */
  reloadDashboard: () => void
}

function LimitRow({ row, usage, reload }: { row: CategoryLimitRow; usage: string; reload: () => Promise<void> }) {
  const api = useApi()
  const notify = useNotify()
  const [weekday, setWeekday] = useState(minutesText(row.weekdayMinutes))
  const [weekend, setWeekend] = useState(minutesText(row.weekendMinutes))

  const name = t.categoryName(row.category)
  async function save() {
    try {
      await api.setCategoryLimit(row.category, minutesOrNull(weekday), minutesOrNull(weekend))
      await reload()
    } catch (e) {
      notify.error(t.notSaved(errorMessage(e)))
    }
  }

  return (
    <tr>
      <td>
        <strong>{name}</strong>
      </td>
      <td>
        <input
          className="input input-sm"
          type="number"
          min={0}
          max={1440}
          aria-label={`${name} ${t.colWeekday}`}
          placeholder={t.noLimit}
          disabled={!row.editable}
          title={row.editable ? undefined : t.systemNeverLimited}
          value={weekday}
          onChange={(e) => setWeekday(e.target.value)}
        />
      </td>
      <td>
        <input
          className="input input-sm"
          type="number"
          min={0}
          max={1440}
          aria-label={`${name} ${t.colWeekend}`}
          placeholder={t.noLimit}
          disabled={!row.editable}
          title={row.editable ? undefined : t.systemNeverLimited}
          value={weekend}
          onChange={(e) => setWeekend(e.target.value)}
        />
      </td>
      <td>{usage}</td>
      <td>
        {row.editable && (
          <button type="button" className="btn btn-secondary" aria-label={`${name} ${t.save}`} onClick={() => void save()}>
            <Save aria-hidden="true" />{t.save}
          </button>
        )}
      </td>
    </tr>
  )
}

function matchLabel(matchType: RuleMatchType): string {
  switch (matchType) {
    case 'file':
      return t.matchFile
    case 'folder':
      return t.matchFolder
    case 'package':
      return t.matchPackage
  }
}

function RuleRow({ rule, reload, reloadDashboard }: { rule: AppRule; reload: () => Promise<void>; reloadDashboard: () => void }) {
  const api = useApi()
  const notify = useNotify()
  const [category, setCategory] = useState<Category>(rule.category)
  const [weekday, setWeekday] = useState(minutesText(rule.weekdayMinutes))
  const [weekend, setWeekend] = useState(minutesText(rule.weekendMinutes))
  const [blockPending, setBlockPending] = useState(false)

  // The switch saves at once with the stored values of the rule, so an unsaved edit of the row stays unsaved.
  // The server refuses a block that cannot apply (System, a protected program or folder) with its error text.
  async function setBlocked(blocked: boolean) {
    setBlockPending(true)
    try {
      await api.updateAppRule(rule.id, {
        matchType: rule.matchType,
        pattern: rule.pattern,
        category: rule.category,
        weekdayMinutes: rule.weekdayMinutes,
        weekendMinutes: rule.weekendMinutes,
        blocked,
      })
      await reload()
    } catch (e) {
      notify.error(t.blockRefused(errorMessage(e)))
    } finally {
      setBlockPending(false)
    }
  }

  async function save() {
    try {
      await api.updateAppRule(rule.id, {
        matchType: rule.matchType,
        pattern: rule.pattern,
        category,
        weekdayMinutes: minutesOrNull(weekday),
        weekendMinutes: minutesOrNull(weekend),
      })
      await reload()
    } catch (e) {
      notify.error(t.notSaved(errorMessage(e)))
    }
  }

  async function remove() {
    if (!window.confirm(t.confirmDeleteRule(rule.pattern))) return
    try {
      await api.deleteAppRule(rule.id)
      await reload()
      reloadDashboard()
    } catch (e) {
      notify.error(t.notDeleted(errorMessage(e)))
    }
  }

  return (
    <tr>
      <td>
        {matchLabel(rule.matchType)} {rule.isDefault && <small>{t.defaultRule}</small>}
      </td>
      <td data-label={t.colPattern}>
        <code>{rule.pattern}</code>{' '}
        {rule.defaultBrowser && <span className="badge badge-neutral"><Globe aria-hidden="true" />{t.defaultBrowserBadge}</span>}
        {rule.deviceScope && <span className="badge badge-custom"><Monitor aria-hidden="true" />{t.deviceScopeBadge}</span>}
      </td>
      <td data-label={t.colBlocked}>
        {/* A Package Rule never has a block (store-package-rules, design D6): no switch. */}
        {rule.matchType === 'package' ? (
          <span className="muted" title={t.packageNoBlock}>
            –
          </span>
        ) : (
          <label className="check">
            <input
              type="checkbox"
              aria-label={t.blockRule(rule.pattern)}
              checked={rule.blocked}
              disabled={blockPending}
              onChange={(e) => void setBlocked(e.target.checked)}
            />
            {rule.blocked && <span className="badge badge-declined">{t.blockedBadge}</span>}
          </label>
        )}
      </td>
      <td data-label={t.colCategory}>
        <CategorySelect value={category} onChange={(c) => c && setCategory(c)} label={`${t.colCategory}: ${rule.pattern}`} />
      </td>
      <td data-label={t.colAppLimitWeekday}>
        <input
          className="input input-sm"
          type="number"
          min={0}
          max={1440}
          aria-label={`${t.colAppLimitWeekday}: ${rule.pattern}`}
          placeholder={t.categoryPlaceholder}
          value={weekday}
          onChange={(e) => setWeekday(e.target.value)}
        />
      </td>
      <td data-label={t.colAppLimitWeekend}>
        <input
          className="input input-sm"
          type="number"
          min={0}
          max={1440}
          aria-label={`${t.colAppLimitWeekend}: ${rule.pattern}`}
          placeholder={t.categoryPlaceholder}
          value={weekend}
          onChange={(e) => setWeekend(e.target.value)}
        />
      </td>
      <td className="row">
        <button type="button" className="btn btn-secondary" aria-label={t.saveRule(rule.pattern)} onClick={() => void save()}>
          <Save aria-hidden="true" />
        </button>
        <button type="button" className="btn btn-danger-ghost" aria-label={t.deleteRule(rule.pattern)} onClick={() => void remove()}>
          <Trash2 aria-hidden="true" />
        </button>
      </td>
    </tr>
  )
}

function NewRuleForm({ reload, reloadDashboard }: { reload: () => Promise<void>; reloadDashboard: () => void }) {
  const api = useApi()
  const host = useHost()
  const notify = useNotify()
  const [matchType, setMatchType] = useState<RuleMatchType>('file')
  const [pattern, setPattern] = useState('')
  const [category, setCategory] = useState<Category>('Games')
  const [weekday, setWeekday] = useState('')
  const [weekend, setWeekend] = useState('')
  const [blocked, setBlocked] = useState(false)
  const [scoped, setScoped] = useState(false)
  const isPackage = matchType === 'package'

  async function add() {
    try {
      await api.addAppRule({
        matchType,
        pattern,
        category,
        weekdayMinutes: minutesOrNull(weekday),
        weekendMinutes: minutesOrNull(weekend),
        blocked: isPackage ? false : blocked,
        // Policy Server only (design D10): a rule for the selected PC, for example a folder of this PC.
        ...(host === 'server' ? { deviceScope: scoped } : {}),
      })
      setPattern('')
      setWeekday('')
      setWeekend('')
      setBlocked(false)
      setScoped(false)
      await reload()
      reloadDashboard()
    } catch (e) {
      notify.error(t.notAdded(errorMessage(e)))
    }
  }

  return (
    <div className="row">
      <select className="input input-sm" aria-label={t.colType} value={matchType} onChange={(e) => setMatchType(e.target.value as RuleMatchType)}>
        <option value="file">{t.matchFile}</option>
        <option value="folder">{t.matchFolder}</option>
        <option value="package">{t.matchPackage}</option>
      </select>
      <input
        className="input input-sm input-wide"
        aria-label={t.colPattern}
        placeholder={isPackage ? t.packagePlaceholder : t.patternPlaceholder}
        value={pattern}
        onChange={(e) => setPattern(e.target.value)}
      />
      <CategorySelect value={category} onChange={(c) => c && setCategory(c)} label={t.colCategory} />
      <input className="input input-sm" type="number" min={0} max={1440} aria-label={t.appLimitWeekdayPlaceholder} placeholder={t.appLimitWeekdayPlaceholder} value={weekday} onChange={(e) => setWeekday(e.target.value)} />
      <input className="input input-sm" type="number" min={0} max={1440} aria-label={t.appLimitWeekendPlaceholder} placeholder={t.appLimitWeekendPlaceholder} value={weekend} onChange={(e) => setWeekend(e.target.value)} />
      <label className="check" title={isPackage ? t.packageNoBlock : undefined}>
        <input type="checkbox" checked={blocked && !isPackage} disabled={isPackage} onChange={(e) => setBlocked(e.target.checked)} />
        <span>{t.newRuleBlocked}</span>
      </label>
      {host === 'server' && (
        <label className="check" title={t.deviceScopeHint}>
          <input type="checkbox" checked={scoped} onChange={(e) => setScoped(e.target.checked)} />
          <span>{t.deviceScopeOption}</span>
        </label>
      )}
      <button type="button" className="btn btn-primary" onClick={() => void add()}>
        <Plus aria-hidden="true" />{t.addRule}
      </button>
    </div>
  )
}

/** Category Limits and App Rules with App Limits. */
export function CategoriesPanel({ categories, rules, loadError, reload, reloadDashboard }: Props) {
  const host = useHost()
  return (
    <section className="card section" aria-labelledby="categories-title">
      <h2 id="categories-title"><FolderTree aria-hidden="true" />{t.categoriesTitle}</h2>
      <p className="hint">{t.categoriesHint}</p>
      {host === 'server' && <p className="hint hint-strong">{t.serverCategoriesHint}</p>}
      {loadError && <div className="banner banner-error">{t.categoriesLoadFailed(loadError)}</div>}
      {categories === null ? (
        !loadError && <div className="muted">{t.loading}</div>
      ) : (
        <div className="table-responsive">
          <table>
            <thead>
              <tr>
                <th>{t.colCategory}</th>
                <th>{t.colWeekday}</th>
                <th>{t.colWeekend}</th>
                <th>{t.colUsedToday}</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {categories.categories.map((row) => {
                const usage =
                  categories.usageToday
                    .filter((u) => u.category === row.category)
                    .map((u) => `${u.username}: ${formatMinutes(u.minutes)}`)
                    .join(', ') || '-'
                // The key holds the saved values: a reload with new values starts the row again with them.
                return <LimitRow key={`${row.category}:${row.weekdayMinutes}:${row.weekendMinutes}`} row={row} usage={usage} reload={reload} />
              })}
            </tbody>
          </table>
        </div>
      )}

      <h3><Ruler aria-hidden="true" />{t.rulesTitle}</h3>
      <p className="hint hint-strong">{t.rulesHint}</p>
      <p className="hint hint-strong">{t.appLimitHint}</p>
      <p className="hint hint-strong">{t.blockHint}</p>
      <p className="hint">{t.edgePdfHint}</p>
      {rules !== null &&
        (rules.length === 0 ? (
          <div className="empty">{t.rulesEmpty}</div>
        ) : (
          <div className="table-responsive">
            <table className="table-stack">
              <thead>
                <tr>
                  <th>{t.colType}</th>
                  <th>{t.colPattern}</th>
                  <th>{t.colBlocked}</th>
                  <th>{t.colCategory}</th>
                  <th>{t.colAppLimitWeekday}</th>
                  <th>{t.colAppLimitWeekend}</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {rules.map((rule) => (
                  <RuleRow key={`${rule.id}:${rule.category}:${rule.weekdayMinutes}:${rule.weekendMinutes}`} rule={rule} reload={reload} reloadDashboard={reloadDashboard} />
                ))}
              </tbody>
            </table>
          </div>
        ))}
      <NewRuleForm reload={reload} reloadDashboard={reloadDashboard} />
    </section>
  )
}
