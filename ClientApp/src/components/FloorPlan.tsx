import type { ReactNode } from 'react'
import type { Booking, Desk, Floor } from '../lib/types'
import { timePart, toMinutes } from '../lib/time'

export type DeskState = 'free' | 'partial' | 'booked' | 'mine' | 'permanent' | 'inactive'

export const STATE_LABEL: Record<DeskState, string> = {
  free: 'Frei',
  partial: 'Teilweise frei',
  booked: 'Belegt',
  mine: 'Meine Reservation',
  permanent: 'Fest vergeben',
  inactive: 'Nicht verfügbar',
}

/** Status of a desk for the time window [from, to) on one day. */
export function deskState(desk: Desk, bookings: Booking[], from: string, to: string, myId: string): DeskState {
  if (!desk.isActive) return 'inactive'
  if (desk.permanentUser) return desk.permanentUser.id === myId ? 'mine' : 'permanent'
  const f = toMinutes(from)
  const t = toMinutes(to)
  const overlapping = bookings
    .filter((b) => b.deskId === desk.id)
    .map((b) => ({ b, s: toMinutes(timePart(b.start)), e: toMinutes(timePart(b.end)) }))
    .filter((x) => x.s < t && x.e > f)
  if (overlapping.length === 0) return 'free'
  if (overlapping.some((x) => x.b.isMine)) return 'mine'
  // Covered completely?
  let cursor = f
  for (const x of overlapping.sort((a, b) => a.s - b.s)) {
    if (x.s > cursor) return 'partial'
    cursor = Math.max(cursor, x.e)
  }
  return cursor >= t ? 'booked' : 'partial'
}

export function PlanCanvas({ floor, children, className = '' }: { floor: Floor | undefined; children: ReactNode; className?: string }) {
  return (
    <div className={`plan ${floor?.hasPlan ? 'has-image' : 'no-image'} ${className}`}>
      {floor?.hasPlan ? (
        <img className="plan-image" src={`/api/floors/${floor.id}/plan?v=${floor.planVersion}`} alt={`Grundriss ${floor.name}`} draggable={false} />
      ) : (
        <div className="plan-grid" aria-hidden="true" />
      )}
      {children}
    </div>
  )
}

export function FloorPlanView({ floor, desks, states, onSelect, labels }: {
  floor: Floor | undefined
  desks: Desk[]
  states: Record<string, DeskState>
  labels: Record<string, string | undefined>
  onSelect: (desk: Desk) => void
}) {
  return (
    <PlanCanvas floor={floor}>
      {desks.map((d) => {
        const state = states[d.id]
        const clickable = state === 'free' || state === 'partial' || state === 'mine' || state === 'booked'
        return (
          <button
            key={d.id}
            type="button"
            className={`desk desk-${state}`}
            style={{ left: `${d.x}%`, top: `${d.y}%`, width: `${d.width}%`, height: `${d.height}%` }}
            onClick={() => clickable && onSelect(d)}
            aria-disabled={!clickable}
            title={`${d.name} – ${STATE_LABEL[state]}${labels[d.id] ? ` (${labels[d.id]})` : ''}`}
            aria-label={`${d.name}, ${STATE_LABEL[state]}${labels[d.id] ? `, ${labels[d.id]}` : ''}`}
          >
            <span className="desk-name">{d.name}</span>
          </button>
        )
      })}
    </PlanCanvas>
  )
}

export function Legend() {
  const states: DeskState[] = ['free', 'partial', 'booked', 'mine', 'permanent']
  return (
    <ul className="legend" aria-label="Legende">
      {states.map((s) => (
        <li key={s}>
          <span className={`legend-dot desk-${s}`} /> {STATE_LABEL[s]}
        </li>
      ))}
    </ul>
  )
}
