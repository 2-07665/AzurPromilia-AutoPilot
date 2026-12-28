import { useEffect, useMemo, useState } from 'react'
import type { Home, Job } from './model'
import { farmJobs, farmPreferences, farmShinyLoopKey, readFarmLoop, type FarmLoop, type LoopSource } from './workflowPlan'
import { useRouteList } from './map/useRouteList'
import { report } from './ui'
import { markForm, readFormChecks, scanStart } from './map/patrolTime'

const formKey = 'farmShiny.forms.v1'

function useFormChecks() {
  const [state, set] = useState(() => {
    let raw: unknown
    try { raw = JSON.parse(localStorage.getItem(formKey) || 'null') } catch { /* Ignore damaged local data. */ }
    return readFormChecks(raw, scanStart())
  })
  useEffect(() => {
    try {
      if (state.slots.length && state.day === scanStart()) localStorage.setItem(formKey, JSON.stringify(state))
      else localStorage.removeItem(formKey)
    } catch { report(new Error('farm.saveFailed')) }
  }, [state])
  useEffect(() => {
    let timer: number
    function refresh() {
      const day = scanStart()
      set(prev => prev.day === day ? prev : { day, slots: [] })
      window.clearTimeout(timer)
      timer = window.setTimeout(refresh, Math.max(50, day + 86400000 - Date.now() + 25))
    }
    refresh()
    window.addEventListener('focus', refresh)
    document.addEventListener('visibilitychange', refresh)
    return () => {
      window.clearTimeout(timer)
      window.removeEventListener('focus', refresh)
      document.removeEventListener('visibilitychange', refresh)
    }
  }, [])
  return {
    slots: state.day === scanStart() ? state.slots : [],
    check: (slot: number, value: boolean) => {
      const day = scanStart()
      set(prev => markForm(prev, day, slot, value))
    },
  }
}

export function useFarmShiny(home?: Home) {
  const list = useRouteList(home, 'farm_shiny')
  const { checked } = list
  const forms = useFormChecks()
  const [loop, setLoop] = useState<FarmLoop>(() => farmPreferences(readFarmLoop(localStorage.getItem(farmShinyLoopKey))))
  useEffect(() => {
    try { localStorage.setItem(farmShinyLoopKey, JSON.stringify(loop)) } catch { report(new Error('farm.saveFailed')) }
  }, [loop])
  const order = useMemo(() => farmJobs(checked, loop).flatMap(job => job.lines ?? []), [checked, loop])
  return {
    ...list,
    forms,
    order,
    loop,
    setLoop,
    jobs(mapId?: string, source: LoopSource = 'task'): Job[] { return farmJobs(checked, loop, mapId, source) },
  }
}

export type FarmShiny = ReturnType<typeof useFarmShiny>
