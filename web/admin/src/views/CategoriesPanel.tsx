import { Ban, FolderTree, Globe, Monitor, Plus, Ruler, Trash2 } from 'lucide-react'
import { useMemo, useState } from 'react'
import { useApi, useHost } from '../api/context'
import {
  CATEGORY_MODES,
  RULE_EXCEPTIONS,
  type AppRule,
  type Categories,
  type Category,
  type CategoryLimitRow,
  type CategoryMode,
  type RuleException,
  type RuleMatchType,
} from '../api/types'
import { CategorySelect } from '../components/CategorySelect'
import { errorMessage, useNotify } from '../components/notices'
import { formatMinutes, minutesOrNull, minutesText } from '../format'
import { t } from '../i18n'
import { dirtyFields, isPartDirty, partFields } from '../save/draft'
import type { SavePart } from '../save/plan'
import { useDraft, useSaveSection } from '../save/SaveScope'

interface Props {
  categories: Categories | null
  rules: AppRule[] | null
  loadError: string | null
  /** Loads the categories and the rules again. */
  reload: () => Promise<void>
  /** Loads the dashboard again (the App Usage table shows the file rules). */
  reloadDashboard: () => void
}

type LimitFields = { weekday: string; weekend: string }
type ModeFields = { mode: string }
type RuleFields = { category: string; weekday: string; weekend: string; exception: string }

function limitFields(row: CategoryLimitRow): LimitFields {
  return { weekday: minutesText(row.weekdayMinutes), weekend: minutesText(row.weekendMinutes) }
}

function modeFields(row: CategoryLimitRow): ModeFields {
  return { mode: row.mode }
}

function ruleFields(rule: AppRule): RuleFields {
  return { category: rule.category, weekday: minutesText(rule.weekdayMinutes), weekend: minutesText(rule.weekendMinutes), exception: rule.exception }
}

function limitPartId(category: Category): string {
  return `limit:${category}`
}

function modePartId(category: Category): string {
  return `mode:${category}`
}

function rulePartId(id: number): string {
  return `rule:${id}`
}

/** The Effective Block of the values in the draft (EffectiveBlock in the Domain). The service decides; this is only the badge. */
function isBlocked(exception: string, mode: string | undefined): boolean {
  return exception === 'block' || (exception === 'inherit' && mode === 'blocked')
}

interface RowDraft<T> {
  values: T
  /** The fields that differ from the saved values. */
  changed: readonly string[]
  failed: boolean
  onField: (field: keyof T & string, value: string | boolean) => void
}

function LimitRow({
  row,
  usage,
  mode,
  values,
  changed,
  failed,
  onField,
}: { row: CategoryLimitRow; usage: string; mode: RowDraft<ModeFields> } & RowDraft<LimitFields>) {
  const name = t.categoryName(row.category)
  return (
    <tr data-dirty={changed.length > 0 || mode.changed.length > 0 || undefined} data-failed={failed || mode.failed || undefined}>
      <td>
        <strong>{name}</strong>
      </td>
      <td>
        <select
          className="input input-sm"
          aria-label={`${name} ${t.colMode}`}
          disabled={!row.modeEditable}
          title={row.modeEditable ? undefined : t.modeLockedHint}
          data-dirty={mode.changed.includes('mode') || undefined}
          value={mode.values.mode}
          onChange={(e) => mode.onField('mode', e.target.value)}
        >
          {CATEGORY_MODES.map((m) => (
            <option key={m} value={m}>
              {t.modeName(m)}
            </option>
          ))}
        </select>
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
          data-dirty={changed.includes('weekday') || undefined}
          value={values.weekday}
          onChange={(e) => onField('weekday', e.target.value)}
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
          data-dirty={changed.includes('weekend') || undefined}
          value={values.weekend}
          onChange={(e) => onField('weekend', e.target.value)}
        />
      </td>
      <td>{usage}</td>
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

function ExceptionSelect({ value, onChange, label, dirty }: { value: string; onChange: (value: RuleException) => void; label: string; dirty?: boolean }) {
  return (
    <select className="input input-sm" aria-label={label} data-dirty={dirty || undefined} value={value} onChange={(e) => onChange(e.target.value as RuleException)}>
      {RULE_EXCEPTIONS.map((x) => (
        <option key={x} value={x}>
          {t.exceptionName(x)}
        </option>
      ))}
    </select>
  )
}

function RuleRow({
  rule,
  mode,
  reload,
  reloadDashboard,
  values,
  changed,
  failed,
  onField,
}: { rule: AppRule; mode: string | undefined; reload: () => Promise<void>; reloadDashboard: () => void } & RowDraft<RuleFields>) {
  const api = useApi()
  const notify = useNotify()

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
    <tr data-dirty={changed.length > 0 || undefined} data-failed={failed || undefined}>
      <td>
        {matchLabel(rule.matchType)} {rule.isDefault && <small>{t.defaultRule}</small>}
      </td>
      <td data-label={t.colPattern}>
        <code>{rule.pattern}</code>{' '}
        {rule.defaultBrowser && <span className="badge badge-neutral"><Globe aria-hidden="true" />{t.defaultBrowserBadge}</span>}
        {rule.deviceScope && <span className="badge badge-custom"><Monitor aria-hidden="true" />{t.deviceScopeBadge}</span>}
      </td>
      <td data-label={t.colException}>
        {/* A field of the draft, as the other fields: the save bar sends it. The host refuses a block that cannot apply
            (System, a protected program or folder) with its error text. */}
        <div className="stack-tight">
          <ExceptionSelect
            value={values.exception}
            onChange={(x) => onField('exception', x)}
            label={`${t.colException}: ${rule.pattern}`}
            dirty={changed.includes('exception')}
          />
          {isBlocked(values.exception, mode) && (
            <span className="badge badge-declined">
              <Ban aria-hidden="true" />
              {t.effectiveBlocked}
            </span>
          )}
        </div>
      </td>
      <td data-label={t.colCategory}>
        <CategorySelect
          value={values.category as Category}
          onChange={(c) => c && onField('category', c)}
          label={`${t.colCategory}: ${rule.pattern}`}
          dirty={changed.includes('category')}
        />
      </td>
      <td data-label={t.colAppLimitWeekday}>
        <input
          className="input input-sm"
          type="number"
          min={0}
          max={1440}
          aria-label={`${t.colAppLimitWeekday}: ${rule.pattern}`}
          placeholder={t.categoryPlaceholder}
          data-dirty={changed.includes('weekday') || undefined}
          value={values.weekday}
          onChange={(e) => onField('weekday', e.target.value)}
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
          data-dirty={changed.includes('weekend') || undefined}
          value={values.weekend}
          onChange={(e) => onField('weekend', e.target.value)}
        />
      </td>
      <td className="row">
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
  const [exception, setException] = useState<RuleException>('inherit')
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
        exception,
        // Policy Server only (design D10): a rule for the selected PC, for example a folder of this PC.
        ...(host === 'server' ? { deviceScope: scoped } : {}),
      })
      setPattern('')
      setWeekday('')
      setWeekend('')
      setException('inherit')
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
      <ExceptionSelect value={exception} onChange={setException} label={t.colException} />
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

/** Category Limits and App Rules with App Limits. The fields write to the draft of the page; its save bar saves them (SaveScope). */
export function CategoriesPanel({ categories, rules, loadError, reload, reloadDashboard }: Props) {
  const host = useHost()
  const api = useApi()
  const { draft, setField, failedIds } = useDraft()

  // The Category Modes of the draft: the badge of a rule shows the block that the saved page will have.
  const modes = new Map<string, string>(
    (categories?.categories ?? []).map((row) => [row.category, partFields(modeFields(row), draft, modePartId(row.category)).mode]),
  )

  // One part of the save plan for each Category Limit, each Category Mode and each App Rule that the parent changed.
  const parts = useMemo<SavePart[]>(() => {
    const limits = (categories?.categories ?? []).flatMap((row): SavePart[] => {
      const id = limitPartId(row.category)
      const loaded = limitFields(row)
      if (!row.editable || !isPartDirty(loaded, draft, id)) return []
      const values = partFields(loaded, draft, id)
      return [
        {
          id,
          label: t.partLimit(t.categoryName(row.category)),
          run: () => api.setCategoryLimit(row.category, minutesOrNull(values.weekday), minutesOrNull(values.weekend)),
        },
      ]
    })
    const modeParts = (categories?.categories ?? []).flatMap((row): SavePart[] => {
      const id = modePartId(row.category)
      const loaded = modeFields(row)
      if (!row.modeEditable || !isPartDirty(loaded, draft, id)) return []
      const values = partFields(loaded, draft, id)
      return [{ id, label: t.partMode(t.categoryName(row.category)), run: () => api.setCategoryMode(row.category, values.mode as CategoryMode) }]
    })
    const ruleParts = (rules ?? []).flatMap((rule): SavePart[] => {
      const id = rulePartId(rule.id)
      const loaded = ruleFields(rule)
      const changed = dirtyFields(loaded, draft, id)
      if (changed.length === 0) return []
      const values = partFields(loaded, draft, id)
      return [
        {
          id,
          label: t.partRule(rule.pattern),
          run: () =>
            api.updateAppRule(rule.id, {
              matchType: rule.matchType,
              pattern: rule.pattern,
              category: values.category as Category,
              weekdayMinutes: minutesOrNull(values.weekday),
              weekendMinutes: minutesOrNull(values.weekend),
              // Without the field the host keeps the exception of the rule.
              ...(changed.includes('exception') ? { exception: values.exception as RuleException } : {}),
            }),
        },
      ]
    })
    // The rules go before the modes: an allowed app of a category that becomes blocked is then never blocked between two
    // requests, and the server checks the mode (409) with the new exceptions.
    return [...limits, ...ruleParts, ...modeParts]
  }, [categories, rules, draft, api])
  useSaveSection('categories', parts, reload)

  return (
    <section className="card section" aria-labelledby="categories-title">
      <h2 id="categories-title"><FolderTree aria-hidden="true" />{t.categoriesTitle}</h2>
      <p className="hint">{t.categoriesHint}</p>
      <p className="hint">{t.modeHint}</p>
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
                <th>{t.colMode}</th>
                <th>{t.colWeekday}</th>
                <th>{t.colWeekend}</th>
                <th>{t.colUsedToday}</th>
              </tr>
            </thead>
            <tbody>
              {categories.categories.map((row) => {
                const usage =
                  categories.usageToday
                    .filter((u) => u.category === row.category)
                    .map((u) => `${u.username}: ${formatMinutes(u.minutes)}`)
                    .join(', ') || '-'
                const id = limitPartId(row.category)
                const loaded = limitFields(row)
                const modeId = modePartId(row.category)
                const loadedMode = modeFields(row)
                return (
                  <LimitRow
                    key={row.category}
                    row={row}
                    usage={usage}
                    mode={{
                      values: partFields(loadedMode, draft, modeId),
                      changed: dirtyFields(loadedMode, draft, modeId),
                      failed: failedIds.has(modeId),
                      onField: (field, value) => setField(modeId, field, value, loadedMode[field]),
                    }}
                    values={partFields(loaded, draft, id)}
                    changed={dirtyFields(loaded, draft, id)}
                    failed={failedIds.has(id)}
                    onField={(field, value) => setField(id, field, value, loaded[field])}
                  />
                )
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
                  <th>{t.colException}</th>
                  <th>{t.colCategory}</th>
                  <th>{t.colAppLimitWeekday}</th>
                  <th>{t.colAppLimitWeekend}</th>
                  <th />
                </tr>
              </thead>
              <tbody>
                {rules.map((rule) => {
                  const id = rulePartId(rule.id)
                  const loaded = ruleFields(rule)
                  const values = partFields(loaded, draft, id)
                  return (
                    <RuleRow
                      key={rule.id}
                      rule={rule}
                      mode={modes.get(values.category)}
                      reload={reload}
                      reloadDashboard={reloadDashboard}
                      values={values}
                      changed={dirtyFields(loaded, draft, id)}
                      failed={failedIds.has(id)}
                      onField={(field, value) => setField(id, field, value, loaded[field])}
                    />
                  )
                })}
              </tbody>
            </table>
          </div>
        ))}
      <NewRuleForm reload={reload} reloadDashboard={reloadDashboard} />
    </section>
  )
}
