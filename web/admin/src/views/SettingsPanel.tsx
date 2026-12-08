import { Settings as SettingsIcon } from 'lucide-react'
import { useCallback, useEffect, useMemo, useState } from 'react'
import { useApi, useHost } from '../api/context'
import type { LanguagePresetName, Settings } from '../api/types'
import { errorMessage } from '../components/notices'
import { t } from '../i18n'
import { dirtyFields, isPartDirty, partFields } from '../save/draft'
import type { SavePart } from '../save/plan'
import { SaveScope, useDraft, useSaveSection } from '../save/SaveScope'

/** The fields of the settings in the draft of the page. The request limit is the typed text, so the parent can clear it. */
type SettingsFields = {
  telegramNotifySignIn: boolean
  telegramNotifySignOut: boolean
  telegramNotifyAdminLogon: boolean
  telegramNotifyBreak: boolean
  notifyBlockedTelegram: boolean
  probeLocksEnforced: boolean
  maxDailyRequests: string
  alertIntervals: string
  languagePreset: string
  promptResponsePresets: string
  msgCategoryWarn: string
  msgCategorySuspended: string
  msgBreakWarn: string
  msgBreakStart: string
  msgBreakRunning: string
  msgProgramBlocked: string
}

const PART = 'settings'

/** The fields for the answer of the host. An older host does not send each key: then the value that the service uses. */
export function settingsFields(s: Settings): SettingsFields {
  return {
    telegramNotifySignIn: s.telegramNotifySignIn ?? false,
    telegramNotifySignOut: s.telegramNotifySignOut ?? false,
    telegramNotifyAdminLogon: s.telegramNotifyAdminLogon ?? false,
    telegramNotifyBreak: s.telegramNotifyBreak ?? false,
    // The service sends the notice if the key is absent (default on).
    notifyBlockedTelegram: s.notifyBlockedTelegram ?? true,
    // Off while the key does not exist (shadow mode, session-probe-and-agent-channel D12).
    probeLocksEnforced: s.probeLocksEnforced ?? false,
    maxDailyRequests: String(s.maxDailyRequests ?? 1),
    alertIntervals: s.alertIntervals ?? '15,5,1',
    languagePreset: s.languagePreset === 'en' ? 'en' : 'de',
    promptResponsePresets: s.promptResponsePresets ?? '',
    msgCategoryWarn: s.msgCategoryWarn ?? '',
    msgCategorySuspended: s.msgCategorySuspended ?? '',
    msgBreakWarn: s.msgBreakWarn ?? '',
    msgBreakStart: s.msgBreakStart ?? '',
    msgBreakRunning: s.msgBreakRunning ?? '',
    msgProgramBlocked: s.msgProgramBlocked ?? '',
  }
}

/** The request limit of the text: a whole number from 0 to 100 (the same check as both hosts, PolicySettingValues), or null. */
export function maxDailyRequestsOf(text: string): number | null {
  const trimmed = text.trim()
  if (!/^\d{1,3}$/.test(trimmed)) return null
  const value = Number(trimmed)
  return value <= 100 ? value : null
}

/**
 * The page "Einstellungen" (ADR 0018): Telegram notifications, the request limit, the warning intervals, the Language Preset, the prompt answer presets and
 * the texts of the category, break and block messages. The save bar of the page saves all fields with one request.
 */
export function SettingsPanel() {
  return (
    <SaveScope>
      <SettingsForm />
    </SaveScope>
  )
}

function SettingsForm() {
  const api = useApi()
  const host = useHost()
  const { draft, setField } = useDraft()
  const [settings, setSettings] = useState<Settings | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)

  const load = useCallback(async () => {
    try {
      setSettings(await api.getSettings())
      setLoadError(null)
    } catch (e) {
      setLoadError(errorMessage(e))
    }
  }, [api])

  useEffect(() => {
    void load()
  }, [load])

  const loaded = useMemo(() => (settings ? settingsFields(settings) : null), [settings])
  const values = loaded ? partFields(loaded, draft, PART) : null
  const changed = loaded ? dirtyFields(loaded, draft, PART) : []

  function update<K extends keyof SettingsFields>(key: K, value: SettingsFields[K]) {
    if (loaded) setField(PART, key, value, loaded[key])
  }

  const parts = useMemo<SavePart[]>(() => {
    if (!loaded || !isPartDirty(loaded, draft, PART)) return []
    const v = partFields(loaded, draft, PART)
    const maxDailyRequests = maxDailyRequestsOf(v.maxDailyRequests)
    return [
      {
        id: PART,
        label: t.partSettings(dirtyFields(loaded, draft, PART).length),
        validate: () => (maxDailyRequests === null ? t.maxDailyRequestsInvalid : null),
        run: () =>
          api.saveSettings({
            telegramNotifySignIn: v.telegramNotifySignIn,
            telegramNotifySignOut: v.telegramNotifySignOut,
            telegramNotifyAdminLogon: v.telegramNotifyAdminLogon,
            promptResponsePresets: v.promptResponsePresets,
            msgCategoryWarn: v.msgCategoryWarn,
            msgCategorySuspended: v.msgCategorySuspended,
            telegramNotifyBreak: v.telegramNotifyBreak,
            msgBreakWarn: v.msgBreakWarn,
            msgBreakStart: v.msgBreakStart,
            msgBreakRunning: v.msgBreakRunning,
            msgProgramBlocked: v.msgProgramBlocked,
            notifyBlockedTelegram: v.notifyBlockedTelegram,
            probeLocksEnforced: v.probeLocksEnforced,
            maxDailyRequests: maxDailyRequests ?? 0,
            alertIntervals: v.alertIntervals,
            languagePreset: v.languagePreset as LanguagePresetName,
          }),
      },
    ]
  }, [loaded, draft, api])
  useSaveSection(PART, parts, load)

  const mark = (key: keyof SettingsFields) => changed.includes(key) || undefined

  return (
    <section className="card" aria-labelledby="settings-title">
      <h2 id="settings-title">
        <SettingsIcon aria-hidden="true" />
        {t.settingsTitle}
      </h2>
      <p className="hint">{t.settingsText}</p>
      {loadError && <div className="banner banner-error">{`${t.settingsLoadFailed} ${loadError}`}</div>}
      {!values && !loadError && <p className="muted">{t.loading}</p>}
      {settings && values && (
        <div className="stack">
          {/* On the Policy Server the settings apply to each PC, and each PC keeps its own Telegram bot (design D13). */}
          {host === 'server' ? (
            <div className="banner banner-warn">ℹ️ {t.serverSettingsHint}</div>
          ) : (
            !settings.telegramConfigured && <div className="banner banner-warn">{t.telegramMissing}</div>
          )}
          <label className="check">
            <input type="checkbox" checked={values.telegramNotifySignIn} onChange={(e) => update('telegramNotifySignIn', e.target.checked)} />
            <span>{t.notifySignIn}</span>
          </label>
          <label className="check">
            <input type="checkbox" checked={values.telegramNotifySignOut} onChange={(e) => update('telegramNotifySignOut', e.target.checked)} />
            <span>{t.notifySignOut}</span>
          </label>
          <label className="check">
            <input type="checkbox" checked={values.telegramNotifyAdminLogon} onChange={(e) => update('telegramNotifyAdminLogon', e.target.checked)} />
            <span>{t.notifyAdminLogon}</span>
          </label>
          <label className="check">
            <input type="checkbox" checked={values.telegramNotifyBreak} onChange={(e) => update('telegramNotifyBreak', e.target.checked)} />
            <span>{t.notifyBreak}</span>
          </label>
          <label className="check">
            <input type="checkbox" checked={values.notifyBlockedTelegram} onChange={(e) => update('notifyBlockedTelegram', e.target.checked)} />
            <span>{t.notifyBlockedTelegram}</span>
          </label>
          <label className="check">
            <input type="checkbox" checked={values.probeLocksEnforced} onChange={(e) => update('probeLocksEnforced', e.target.checked)} />
            <span>{t.probeLocksEnforced}</span>
          </label>
          {host === 'pc' && <p className="muted">{t.probeWouldLockEvents(settings.probeWouldLockEvents ?? 0)}</p>}
          <div>
            <label className="field" htmlFor="cfg-max-requests">
              {t.maxDailyRequestsLabel}
            </label>
            <input
              id="cfg-max-requests"
              type="number"
              min={0}
              max={100}
              step={1}
              inputMode="numeric"
              data-dirty={mark('maxDailyRequests')}
              value={values.maxDailyRequests}
              onChange={(e) => update('maxDailyRequests', e.target.value)}
            />
          </div>
          <div>
            <label className="field" htmlFor="cfg-alerts">
              {t.alertIntervalsLabel}
            </label>
            <input id="cfg-alerts" type="text" className="full" data-dirty={mark('alertIntervals')} value={values.alertIntervals} onChange={(e) => update('alertIntervals', e.target.value)} />
          </div>
          <div>
            <label className="field" htmlFor="cfg-language">
              {t.languagePresetLabel}
            </label>
            <select
              id="cfg-language"
              data-dirty={mark('languagePreset')} value={values.languagePreset}
              onChange={(e) => update('languagePreset', e.target.value)}
            >
              {(['de', 'en'] as const).map((preset) => (
                <option key={preset} value={preset}>
                  {t.languagePresetNames[preset]}
                </option>
              ))}
            </select>
            <p className="muted">{t.languagePresetHint}</p>
          </div>
          <div>
            <label className="field" htmlFor="cfg-presets">
              {t.promptPresetsLabel}
            </label>
            <textarea id="cfg-presets" className="full" rows={4} data-dirty={mark('promptResponsePresets')} value={values.promptResponsePresets} onChange={(e) => update('promptResponsePresets', e.target.value)} />
          </div>
          <div>
            <label className="field" htmlFor="cfg-warn">
              {t.msgCategoryWarnLabel}
            </label>
            <textarea id="cfg-warn" className="full" rows={2} data-dirty={mark('msgCategoryWarn')} value={values.msgCategoryWarn} onChange={(e) => update('msgCategoryWarn', e.target.value)} />
          </div>
          <div>
            <label className="field" htmlFor="cfg-suspended">
              {t.msgCategorySuspendedLabel}
            </label>
            <textarea id="cfg-suspended" className="full" rows={2} data-dirty={mark('msgCategorySuspended')} value={values.msgCategorySuspended} onChange={(e) => update('msgCategorySuspended', e.target.value)} />
          </div>
          <div>
            <label className="field" htmlFor="cfg-break-warn">
              {t.msgBreakWarnLabel}
            </label>
            <textarea id="cfg-break-warn" className="full" rows={2} data-dirty={mark('msgBreakWarn')} value={values.msgBreakWarn} onChange={(e) => update('msgBreakWarn', e.target.value)} />
          </div>
          <div>
            <label className="field" htmlFor="cfg-break-start">
              {t.msgBreakStartLabel}
            </label>
            <textarea id="cfg-break-start" className="full" rows={2} data-dirty={mark('msgBreakStart')} value={values.msgBreakStart} onChange={(e) => update('msgBreakStart', e.target.value)} />
          </div>
          <div>
            <label className="field" htmlFor="cfg-break-running">
              {t.msgBreakRunningLabel}
            </label>
            <textarea id="cfg-break-running" className="full" rows={2} data-dirty={mark('msgBreakRunning')} value={values.msgBreakRunning} onChange={(e) => update('msgBreakRunning', e.target.value)} />
          </div>
          <div>
            <label className="field" htmlFor="cfg-blocked">
              {t.msgProgramBlockedLabel}
            </label>
            <textarea id="cfg-blocked" className="full" rows={2} data-dirty={mark('msgProgramBlocked')} value={values.msgProgramBlocked} onChange={(e) => update('msgProgramBlocked', e.target.value)} />
          </div>
        </div>
      )}
    </section>
  )
}
