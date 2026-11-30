import { useEffect, useState } from 'react'
import { useApi, useHost } from '../api/context'
import type { Settings } from '../api/types'
import { Modal } from '../components/Modal'
import { errorMessage, useNotify } from '../components/notices'
import { t } from '../i18n'

/** Telegram notifications, prompt answer presets and the texts of the category, break and block messages. */
export function SettingsDialog({ onClose }: { onClose: () => void }) {
  const api = useApi()
  const host = useHost()
  const notify = useNotify()
  const [settings, setSettings] = useState<Settings | null>(null)
  const [loadError, setLoadError] = useState<string | null>(null)
  const [saving, setSaving] = useState(false)

  useEffect(() => {
    let active = true
    api
      .getSettings()
      .then((s) => {
        if (!active) return
        setSettings({
          ...s,
          promptResponsePresets: s.promptResponsePresets ?? '',
          msgCategoryWarn: s.msgCategoryWarn ?? '',
          msgCategorySuspended: s.msgCategorySuspended ?? '',
          telegramNotifyBreak: s.telegramNotifyBreak ?? false,
          msgBreakWarn: s.msgBreakWarn ?? '',
          msgBreakStart: s.msgBreakStart ?? '',
          msgBreakRunning: s.msgBreakRunning ?? '',
          msgProgramBlocked: s.msgProgramBlocked ?? '',
          // The service sends the notice if the key is absent (default on).
          notifyBlockedTelegram: s.notifyBlockedTelegram ?? true,
          // Off while the key does not exist (shadow mode, session-probe-and-agent-channel D12).
          probeLocksEnforced: s.probeLocksEnforced ?? false,
          probeWouldLockEvents: s.probeWouldLockEvents ?? 0,
        })
      })
      .catch((e: unknown) => active && setLoadError(errorMessage(e)))
    return () => {
      active = false
    }
  }, [api])

  function update<K extends keyof Settings>(key: K, value: Settings[K]) {
    setSettings((s) => (s ? { ...s, [key]: value } : s))
  }

  async function save() {
    if (!settings) return
    setSaving(true)
    try {
      await api.saveSettings({
        telegramNotifySignIn: settings.telegramNotifySignIn,
        telegramNotifySignOut: settings.telegramNotifySignOut,
        telegramNotifyAdminLogon: settings.telegramNotifyAdminLogon,
        promptResponsePresets: settings.promptResponsePresets,
        msgCategoryWarn: settings.msgCategoryWarn,
        msgCategorySuspended: settings.msgCategorySuspended,
        telegramNotifyBreak: settings.telegramNotifyBreak,
        msgBreakWarn: settings.msgBreakWarn,
        msgBreakStart: settings.msgBreakStart,
        msgBreakRunning: settings.msgBreakRunning,
        msgProgramBlocked: settings.msgProgramBlocked,
        notifyBlockedTelegram: settings.notifyBlockedTelegram,
        probeLocksEnforced: settings.probeLocksEnforced,
      })
      notify.ok(t.settingsSaved)
      onClose()
    } catch (e) {
      notify.error(`${t.settingsSaveFailed} ${errorMessage(e)}`)
    } finally {
      setSaving(false)
    }
  }

  return (
    <Modal
      title={`⚙️ ${t.settingsTitle}`}
      onClose={onClose}
      footer={
        <>
          <button type="button" className="btn btn-secondary" onClick={onClose}>
            {t.cancel}
          </button>
          <button type="button" className="btn btn-primary" disabled={!settings || saving} onClick={() => void save()}>
            💾 {saving ? t.saving : t.save}
          </button>
        </>
      }
    >
      <p className="modal-text">{t.settingsText}</p>
      {loadError && <div className="banner banner-error">{`${t.settingsLoadFailed} ${loadError}`}</div>}
      {!settings && !loadError && <p className="muted">{t.loading}</p>}
      {settings && (
        <div className="stack">
          {/* On the Policy Server the settings apply to each PC, and each PC keeps its own Telegram bot (design D13). */}
          {host === 'server' ? (
            <div className="banner banner-warn">ℹ️ {t.serverSettingsHint}</div>
          ) : (
            !settings.telegramConfigured && <div className="banner banner-warn">⚠️ {t.telegramMissing}</div>
          )}
          <label className="check">
            <input type="checkbox" checked={settings.telegramNotifySignIn} onChange={(e) => update('telegramNotifySignIn', e.target.checked)} />
            <span>{t.notifySignIn}</span>
          </label>
          <label className="check">
            <input type="checkbox" checked={settings.telegramNotifySignOut} onChange={(e) => update('telegramNotifySignOut', e.target.checked)} />
            <span>{t.notifySignOut}</span>
          </label>
          <label className="check">
            <input type="checkbox" checked={settings.telegramNotifyAdminLogon} onChange={(e) => update('telegramNotifyAdminLogon', e.target.checked)} />
            <span>{t.notifyAdminLogon}</span>
          </label>
          <label className="check">
            <input type="checkbox" checked={settings.telegramNotifyBreak} onChange={(e) => update('telegramNotifyBreak', e.target.checked)} />
            <span>{t.notifyBreak}</span>
          </label>
          <label className="check">
            <input type="checkbox" checked={settings.notifyBlockedTelegram} onChange={(e) => update('notifyBlockedTelegram', e.target.checked)} />
            <span>{t.notifyBlockedTelegram}</span>
          </label>
          <label className="check">
            <input type="checkbox" checked={settings.probeLocksEnforced} onChange={(e) => update('probeLocksEnforced', e.target.checked)} />
            <span>{t.probeLocksEnforced}</span>
          </label>
          {host === 'pc' && <p className="muted">{t.probeWouldLockEvents(settings.probeWouldLockEvents)}</p>}
          <div>
            <label className="field" htmlFor="cfg-presets">
              {t.promptPresetsLabel}
            </label>
            <textarea id="cfg-presets" className="full" rows={4} value={settings.promptResponsePresets} onChange={(e) => update('promptResponsePresets', e.target.value)} />
          </div>
          <div>
            <label className="field" htmlFor="cfg-warn">
              {t.msgCategoryWarnLabel}
            </label>
            <textarea id="cfg-warn" className="full" rows={2} value={settings.msgCategoryWarn} onChange={(e) => update('msgCategoryWarn', e.target.value)} />
          </div>
          <div>
            <label className="field" htmlFor="cfg-suspended">
              {t.msgCategorySuspendedLabel}
            </label>
            <textarea id="cfg-suspended" className="full" rows={2} value={settings.msgCategorySuspended} onChange={(e) => update('msgCategorySuspended', e.target.value)} />
          </div>
          <div>
            <label className="field" htmlFor="cfg-break-warn">
              {t.msgBreakWarnLabel}
            </label>
            <textarea id="cfg-break-warn" className="full" rows={2} value={settings.msgBreakWarn} onChange={(e) => update('msgBreakWarn', e.target.value)} />
          </div>
          <div>
            <label className="field" htmlFor="cfg-break-start">
              {t.msgBreakStartLabel}
            </label>
            <textarea id="cfg-break-start" className="full" rows={2} value={settings.msgBreakStart} onChange={(e) => update('msgBreakStart', e.target.value)} />
          </div>
          <div>
            <label className="field" htmlFor="cfg-break-running">
              {t.msgBreakRunningLabel}
            </label>
            <textarea id="cfg-break-running" className="full" rows={2} value={settings.msgBreakRunning} onChange={(e) => update('msgBreakRunning', e.target.value)} />
          </div>
          <div>
            <label className="field" htmlFor="cfg-blocked">
              {t.msgProgramBlockedLabel}
            </label>
            <textarea id="cfg-blocked" className="full" rows={2} value={settings.msgProgramBlocked} onChange={(e) => update('msgProgramBlocked', e.target.value)} />
          </div>
        </div>
      )}
    </Modal>
  )
}
