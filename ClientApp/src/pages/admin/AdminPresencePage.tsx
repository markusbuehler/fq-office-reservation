import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { api, errorMessage } from '../../lib/api'
import { useApp } from '../../lib/app'
import type { PresenceEntry } from '../../lib/types'
import { datePart, formatDateShort, timePart } from '../../lib/time'
import { Alert, Spinner } from '../../components/Ui'

export function AdminPresencePage() {
  const { now } = useApp()
  const today = now().date
  const [from, setFrom] = useState(today)
  const [to, setTo] = useState(today)
  const data = useQuery({
    queryKey: ['presence', from, to],
    queryFn: () => api.get<PresenceEntry[]>(`/api/admin/presence?from=${from}&to=${to}`),
    refetchInterval: 60_000,
  })
  const present = (data.data ?? []).filter((e) => e.checkIn && !e.checkIn.checkedOutAt)

  return (
    <div className="stack">
      <div className="card toolbar-row">
        <label className="field inline">
          <span>Von</span>
          <input type="date" value={from} onChange={(e) => e.target.value && setFrom(e.target.value)} />
        </label>
        <label className="field inline">
          <span>Bis</span>
          <input type="date" value={to} onChange={(e) => e.target.value && setTo(e.target.value)} />
        </label>
        <a className="btn btn-sm" href={`/api/admin/presence.csv?from=${from}&to=${to}`} download>
          CSV exportieren
        </a>
      </div>
      {from === today && to === today && (
        <div className="stat-row">
          <div className="card stat">
            <span className="stat-value">{present.length}</span>
            <span className="muted small">jetzt eingecheckt (ohne Schlüssel)</span>
          </div>
          <div className="card stat">
            <span className="stat-value">{(data.data ?? []).length}</span>
            <span className="muted small">Personen heute (Check-ins und Reservationen)</span>
          </div>
        </div>
      )}
      {data.isLoading && <Spinner />}
      {data.isError && <Alert kind="error">{errorMessage(data.error)}</Alert>}
      {data.data && data.data.length === 0 && <p className="muted">Keine Einträge in diesem Zeitraum.</p>}
      {data.data && data.data.length > 0 && (
        <div className="card table-wrap">
          <table className="table">
            <thead>
              <tr>
                <th>Datum</th>
                <th>Person</th>
                <th>Check-in</th>
                <th>Check-out</th>
                <th>Pult</th>
              </tr>
            </thead>
            <tbody>
              {data.data.map((e, i) => {
                const day = e.checkIn ? datePart(e.checkIn.checkedInAt) : datePart(e.bookings[0].start)
                return (
                  <tr key={i}>
                    <td className="nowrap">{formatDateShort(day)}</td>
                    <td>
                      <strong>{e.user.name}</strong> {e.user.isGuest && <span className="badge">Gast</span>}
                      <div className="muted small">{e.user.email}</div>
                    </td>
                    <td>
                      {e.checkIn ? (
                        <>
                          {timePart(e.checkIn.checkedInAt)} {e.checkIn.source === 'qr' && <span className="badge badge-soft">QR</span>}
                        </>
                      ) : e.user.hasKey ? (
                        <span className="muted">Schlüssel</span>
                      ) : (
                        <span className="muted">–</span>
                      )}
                    </td>
                    <td>{e.checkIn?.checkedOutAt ? timePart(e.checkIn.checkedOutAt) : e.checkIn ? <span className="badge badge-ok">anwesend</span> : ''}</td>
                    <td>{e.bookings.map((b) => `${b.desk} ${timePart(b.start)}–${timePart(b.end)}`).join(', ') || <span className="muted">ohne Pult</span>}</td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
    </div>
  )
}
