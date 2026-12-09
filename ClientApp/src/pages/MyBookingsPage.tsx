import { useState } from 'react'
import { Link } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, errorMessage } from '../lib/api'
import { useApp, useMe } from '../lib/app'
import type { Booking } from '../lib/types'
import { datePart, formatDateLong, relativeDay, timePart } from '../lib/time'
import { Alert, ConfirmModal, Spinner } from '../components/Ui'
import { IconRepeat } from '../components/Icons'

type Pending = { kind: 'single'; booking: Booking } | { kind: 'series'; booking: Booking }

export function MyBookingsPage() {
  const me = useMe()
  const { now } = useApp()
  const today = now().date
  const qc = useQueryClient()
  const [pending, setPending] = useState<Pending | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const [filter, setFilter] = useState<'all' | 'mine' | 'others'>('all')

  const list = useQuery({ queryKey: ['mine'], queryFn: () => api.get<Booking[]>('/api/bookings/mine') })

  const cancel = useMutation({
    mutationFn: async (p: Pending) =>
      p.kind === 'single'
        ? (await api.del(`/api/bookings/${p.booking.id}`), 1)
        : (await api.del<{ cancelled: number }>(`/api/series/${p.booking.seriesId}?from=${datePart(p.booking.start)}`)).cancelled,
    onSuccess: (count) => {
      setNotice(count === 1 ? 'Die Reservation wurde storniert.' : `${count} Reservationen wurden storniert.`)
      setPending(null)
      qc.invalidateQueries({ queryKey: ['mine'] })
      qc.invalidateQueries({ queryKey: ['day'] })
    },
  })

  const bookings = (list.data ?? []).filter((b) =>
    filter === 'mine' ? b.userId === me.id : filter === 'others' ? b.userId !== me.id : true,
  )
  const groups = new Map<string, Booking[]>()
  for (const b of bookings) {
    const d = datePart(b.start)
    groups.set(d, [...(groups.get(d) ?? []), b])
  }
  const hasOthers = (list.data ?? []).some((b) => b.userId !== me.id)

  return (
    <div className="page narrow">
      <div className="page-head">
        <h1>Meine Reservationen</h1>
        <p className="muted">Kommende Reservationen für dich{hasOthers ? ' und die, die du für andere erstellt hast' : ''}.</p>
      </div>

      {hasOthers && (
        <div className="segmented" role="radiogroup" aria-label="Filter">
          {(['all', 'mine', 'others'] as const).map((f) => (
            <button key={f} role="radio" aria-checked={filter === f} className={filter === f ? 'active' : ''} onClick={() => setFilter(f)}>
              {f === 'all' ? 'Alle' : f === 'mine' ? 'Für mich' : 'Für andere'}
            </button>
          ))}
        </div>
      )}

      {notice && <Alert kind="success">{notice}</Alert>}
      {list.isLoading && <Spinner />}
      {list.isError && <Alert kind="error">{errorMessage(list.error)}</Alert>}
      {list.data && bookings.length === 0 && (
        <div className="empty card">
          <p>Keine kommenden Reservationen.</p>
          <Link to="/" className="btn btn-primary">
            Pult reservieren
          </Link>
        </div>
      )}

      {[...groups.entries()].map(([day, items]) => (
        <section key={day} className="day-group">
          <h2>
            {relativeDay(day, today) && <span className="accent">{relativeDay(day, today)} · </span>}
            {formatDateLong(day)}
          </h2>
          <ul className="booking-list">
            {items.map((b) => (
              <li key={b.id} className="card booking-item">
                <div className="booking-main">
                  <div className="booking-time">
                    {timePart(b.start)}–{timePart(b.end)}
                  </div>
                  <div>
                    <strong>Pult {b.deskName}</strong>
                    {b.seriesId && (
                      <span className="badge badge-soft" title="Teil einer Serie">
                        <IconRepeat width={13} height={13} /> Serie
                      </span>
                    )}
                    <div className="muted small">
                      {b.userId === me.id
                        ? b.createdByUserId !== me.id
                          ? `Reserviert von ${b.createdByName}`
                          : 'Für dich'
                        : `Für ${b.userName}`}
                    </div>
                  </div>
                </div>
                {b.canCancel && (
                  <div className="booking-actions">
                    <button className="btn btn-sm btn-ghost danger" onClick={() => setPending({ kind: 'single', booking: b })}>
                      Stornieren
                    </button>
                    {b.seriesId && (
                      <button className="btn btn-sm btn-ghost danger" onClick={() => setPending({ kind: 'series', booking: b })}>
                        Serie ab hier
                      </button>
                    )}
                  </div>
                )}
              </li>
            ))}
          </ul>
        </section>
      ))}

      <ConfirmModal
        open={!!pending}
        title={pending?.kind === 'series' ? 'Serie stornieren?' : 'Reservation stornieren?'}
        message={
          pending && (
            <>
              <p>
                {pending.kind === 'series'
                  ? `Alle Termine dieser Serie ab ${formatDateLong(datePart(pending.booking.start))} werden storniert.`
                  : `Pult ${pending.booking.deskName}, ${formatDateLong(datePart(pending.booking.start))}, ${timePart(pending.booking.start)}–${timePart(pending.booking.end)}.`}
              </p>
              {cancel.isError && <Alert kind="error">{errorMessage(cancel.error)}</Alert>}
            </>
          )
        }
        confirmLabel="Stornieren"
        danger
        busy={cancel.isPending}
        onConfirm={() => pending && cancel.mutate(pending)}
        onCancel={() => {
          setPending(null)
          cancel.reset()
        }}
      />
    </div>
  )
}
