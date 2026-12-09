import { useMemo } from 'react'
import { useNavigate, useSearchParams } from 'react-router-dom'
import { useQuery } from '@tanstack/react-query'
import { api } from '../lib/api'
import { useApp, useMe } from '../lib/app'
import type { DayData, Desk, Floor } from '../lib/types'
import { addDays, floorSlot, formatDateLong, relativeDay, slotTimes, timePart, toMinutes } from '../lib/time'
import { deskState, FloorPlanView, Legend, STATE_LABEL, type DeskState } from '../components/FloorPlan'
import { Alert, Spinner, TimeSelect } from '../components/Ui'
import { IconChevronLeft, IconChevronRight } from '../components/Icons'

export function useDefaultWindow() {
  const { config, now } = useApp()
  const n = now()
  const nowSlot = floorSlot(n.time)
  if (toMinutes(nowSlot) >= toMinutes(config.openTo) - 30) {
    return { date: addDays(n.date, 1), from: '08:00' < config.openFrom ? config.openFrom : '08:00', to: '17:00' > config.openTo ? config.openTo : '17:00' }
  }
  const from = toMinutes(nowSlot) < toMinutes(config.openFrom) ? config.openFrom : nowSlot
  const to = toMinutes(from) < toMinutes('17:00') - 30 && '17:00' <= config.openTo ? '17:00' : config.openTo
  return { date: n.date, from, to }
}

export function PlanPage() {
  const { config, now } = useApp()
  const me = useMe()
  const navigate = useNavigate()
  const [params, setParams] = useSearchParams()
  const def = useDefaultWindow()
  const date = params.get('date') ?? def.date
  const from = params.get('from') ?? def.from
  const to = params.get('to') ?? def.to
  const today = now().date

  const set = (patch: Record<string, string>) => {
    const next = new URLSearchParams(params)
    for (const [k, v] of Object.entries(patch)) next.set(k, v)
    setParams(next, { replace: true })
  }

  const floors = useQuery({ queryKey: ['floors'], queryFn: () => api.get<Floor[]>('/api/floors') })
  const floorId = params.get('floor') ?? floors.data?.[0]?.id
  const floor = floors.data?.find((f) => f.id === floorId)
  const day = useQuery({
    queryKey: ['day', date],
    queryFn: () => api.get<DayData>(`/api/day?date=${date}`),
    refetchInterval: 60_000,
  })

  const times = slotTimes(config.openFrom, config.openTo)
  const desks = useMemo(() => (day.data?.desks ?? []).filter((d) => d.floorId === floorId), [day.data, floorId])
  const states = useMemo(() => {
    const res: Record<string, DeskState> = {}
    for (const d of desks) res[d.id] = deskState(d, day.data?.bookings ?? [], from, to, me.id)
    return res
  }, [desks, day.data, from, to, me.id])
  const labels = useMemo(() => {
    const res: Record<string, string | undefined> = {}
    for (const d of desks) {
      if (d.permanentUser) {
        res[d.id] = d.permanentUser.name
        continue
      }
      const names = (day.data?.bookings ?? [])
        .filter((b) => b.deskId === d.id && toMinutes(timePart(b.start)) < toMinutes(to) && toMinutes(timePart(b.end)) > toMinutes(from))
        .map((b) => `${b.userName ?? 'Belegt'} ${timePart(b.start)}–${timePart(b.end)}`)
      res[d.id] = names.length ? names.join(', ') : undefined
    }
    return res
  }, [desks, day.data, from, to])

  const freeCount = Object.values(states).filter((s) => s === 'free').length
  const open = (d: Desk) => navigate(`/buchen/${d.id}?date=${date}&from=${from}&to=${to}`)
  const canPrev = date > today
  const canNext = date < addDays(today, config.maxDaysAhead)

  return (
    <div className="page">
      <div className="page-head">
        <h1>Pult reservieren</h1>
        <p className="muted">Wähle Tag und Zeit, dann ein freies Pult im Plan.</p>
      </div>

      <section className="toolbar card" aria-label="Zeitraum">
        <div className="date-nav">
          <button className="icon-btn" onClick={() => set({ date: addDays(date, -1) })} disabled={!canPrev} aria-label="Vorheriger Tag">
            <IconChevronLeft />
          </button>
          <label className="date-field">
            <span className="date-label">
              {relativeDay(date, today) && <strong>{relativeDay(date, today)}, </strong>}
              {formatDateLong(date)}
            </span>
            <input
              type="date"
              value={date}
              min={today}
              max={addDays(today, config.maxDaysAhead)}
              onChange={(e) => e.target.value && set({ date: e.target.value })}
              aria-label="Datum wählen"
            />
          </label>
          <button className="icon-btn" onClick={() => set({ date: addDays(date, 1) })} disabled={!canNext} aria-label="Nächster Tag">
            <IconChevronRight />
          </button>
        </div>
        <div className="time-range">
          <TimeSelect id="plan-from" label="Von" value={from} options={times.slice(0, -1)} onChange={(v) => set({ from: v, ...(v >= to ? { to: times[times.indexOf(v) + 1] } : {}) })} />
          <TimeSelect id="plan-to" label="Bis" value={to} options={times.filter((t) => t > from)} onChange={(v) => set({ to: v })} />
        </div>
      </section>

      {(floors.data?.length ?? 0) > 1 && (
        <div className="tabs" role="tablist" aria-label="Bereiche">
          {floors.data!.map((f) => (
            <button key={f.id} role="tab" aria-selected={f.id === floorId} className={f.id === floorId ? 'tab active' : 'tab'} onClick={() => set({ floor: f.id })}>
              {f.name}
            </button>
          ))}
        </div>
      )}

      {(day.isLoading || floors.isLoading) && <Spinner />}
      {day.isError && <Alert kind="error">Der Plan konnte nicht geladen werden.</Alert>}

      {day.data && floor && (
        <div className="plan-layout">
          <section className="card plan-card" aria-label={`Plan ${floor.name}`}>
            <div className="plan-card-head">
              <span>
                <strong>{freeCount}</strong> von {desks.filter((d) => d.isActive && !d.permanentUser).length} Pulten frei · {from}–{to}
              </span>
              <Legend />
            </div>
            <FloorPlanView floor={floor} desks={desks} states={states} labels={labels} onSelect={open} />
          </section>

          <section className="card desk-list" aria-label="Pulte als Liste">
            <h2>Pulte</h2>
            <ul>
              {desks
                .filter((d) => d.isActive)
                .map((d) => {
                  const s = states[d.id]
                  const bookable = s === 'free' || s === 'partial' || s === 'mine' || s === 'booked'
                  return (
                    <li key={d.id}>
                      <button className="desk-row" onClick={() => bookable && open(d)} disabled={!bookable}>
                        <span className={`legend-dot desk-${s}`} />
                        <span className="desk-row-main">
                          <strong>{d.name}</strong>
                          {d.description && <span className="muted"> · {d.description}</span>}
                          <span className="desk-row-sub">{labels[d.id] ?? STATE_LABEL[s]}</span>
                        </span>
                        {bookable && <IconChevronRight className="muted" />}
                      </button>
                    </li>
                  )
                })}
            </ul>
          </section>
        </div>
      )}
    </div>
  )
}
