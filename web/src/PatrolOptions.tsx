import type { ReactNode } from 'react'
import { CircleAlert } from 'lucide-react'
import type { Settings } from './model'
import { t } from './text'
import { Caption, Field, Numeric, Switch } from './ui'

type SectionProps = { settings: Settings; update: (fields: Partial<Settings>) => void }

export const patrolLimits = {
  routeRetries: { min: 0, max: 5, step: 1 },
  reviewMeters: { min: 10, max: 1000, step: 1 },
  switchSeconds: { min: 1.8, max: 12, step: 0.1 },
}

export function partyIssue(settings: Settings) {
  if (!settings.switchParty) return ''
  const keys = new Set(settings.partyKeys.split(/[,，\s]+/).filter(Boolean))
  if (keys.size < 2 || [...keys].some(key => !/^[1-4]$/.test(key))) return 'settings.partyInvalid'
  if ([settings.device.stopKey, ...Object.values(settings.bindings)].some(key => keys.has(key)))
    return 'settings.partyConflict'
  return ''
}

const patrolSwitches = [
  ['patrolDenoise', 'patrolDenoiseHelp'],
  ['childPatrolDenoise', 'patrolDenoiseHelp'],
  ['calibrateFlight', 'calibrateHelp'],
  ['healBetweenBosses', 'healBetweenBossesHelp'],
  ['travelSprint', 'travelSprintHelp'],
  ['rejoinFlight', 'rejoinHelp'],
  ['switchParty', 'switchHelp'],
] as const

function PatrolRow({ help, children }: { help: string; children: ReactNode }) {
  return <div className="patrol-setting">
    {children}
    <button type="button" className="patrol-hint" data-hint title={help} aria-label={help}>
      <CircleAlert size={15} aria-hidden="true" />
    </button>
  </div>
}

export function PatrolOptions({ settings, update }: SectionProps) {
  const issue = partyIssue(settings)
  return <section className="panel panel-section patrol-settings">
    <Caption>{t('settings.patrol')}</Caption>
    <PatrolRow help={t('settings.retriesHelp')}>
      <Field label={t('settings.routeRetries')}>
        <Numeric value={settings.routeRetries} {...patrolLimits.routeRetries} onChange={routeRetries => update({ routeRetries })} />
      </Field>
    </PatrolRow>
    <PatrolRow help={t('settings.reviewHelp')}>
      <Field label={t('settings.reviewMeters')}>
        <Numeric value={settings.reviewMeters} {...patrolLimits.reviewMeters} onChange={reviewMeters => update({ reviewMeters })} />
      </Field>
    </PatrolRow>
    {patrolSwitches.map(([key, hint]) => {
      const flight = key === 'calibrateFlight' || key === 'rejoinFlight'
      const help = t('settings.' + hint) + (flight ? '\n' + t('settings.timedHelp') : '')
      return <PatrolRow key={key} help={help}>
        <Switch label={t('settings.' + key)} checked={settings[key]} onChange={value => update({ [key]: value })} />
      </PatrolRow>
    })}
    <PatrolRow help={t('settings.secondsHelp')}>
      <Field label={t('settings.switchSeconds')}>
        <Numeric value={settings.switchSeconds} {...patrolLimits.switchSeconds} onChange={switchSeconds => update({ switchSeconds })} />
      </Field>
    </PatrolRow>
    <PatrolRow help={t('settings.partyHelp')}>
      <Field label={t('settings.partyKeys')}>
        <input value={settings.partyKeys} aria-invalid={!!issue} maxLength={32}
          onChange={e => update({ partyKeys: e.target.value })} />
        {issue && <small role="alert" className="field-error">{t(issue)}</small>}
      </Field>
    </PatrolRow>
  </section>
}
