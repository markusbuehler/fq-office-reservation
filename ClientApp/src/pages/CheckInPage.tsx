import { useState } from 'react'
import { Link, useSearchParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, errorMessage } from '../lib/api'
import { useApp, useMe } from '../lib/app'
import type { CheckInStatus } from '../lib/types'
import { floorSlot, formatDateLong, fromMinutes, slotTimes, timePart, toMinutes } from '../lib/time'
import { FormattedText } from '../lib/text'
import { Alert, Spinner, TimeSelect } from '../components/Ui'
import { IconCheck, IconKey } from '../components/Icons'

export function CheckInPage() {
  const me = useMe()
  const { config, now } = useApp()
  const [params] = useSearchParams()
  const source = params.get('src') === 'qr' ? 'qr' : 'app'
  const qc = useQueryClient()

  const status = useQuery({ queryKey: ['checkin'], queryFn: () => api.get<CheckInStatus>('/api/checkin') })
  const [accepted, setAccepted] = useState(false)
  const [withDesk, setWithDesk] = useState(false)
  const [deskId, setDeskId] = useState('')
  const [until, setUntil] = useState(config.openTo < '17:00' ? config.openTo : '17:00')
  const [force, setForce] = useState(false)
  const [releaseDesk, setReleaseDesk] = useState(true)
  const [done, setDone] = useState<{ mailSent: boolean } | null>(null)

  const refresh = () => {
    qc.invalidateQueries({ queryKey: ['checkin'] })
    qc.invalidateQueries({ queryKey: ['day'] })
    qc.invalidateQueries({ queryKey: ['mine'] })
  }

  const checkIn = useMutation({
    mutationFn: () =>
      api.post<{ mailSent: boolean }>('/api/checkin', {
        declarationVersion: status.data!.declaration.version,
        deskId: withDesk && deskId ? deskId : null,
        until: withDesk && deskId ? until : null,
        source,
      }),
    onSuccess: (r) => {
      setDone(r)
      refresh()
      window.scrollTo({ top: 0 })
    },
    onError: () => {
      // e.g. the declaration changed meanwhile: reload it so the person sees the current version
      qc.invalidateQueries({ queryKey: ['checkin'] })
      setAccepted(false)
    },
  })
  const checkOut = useMutation({
    mutationFn: () => api.post('/api/checkout', { releaseDesk }),
    onSuccess: () => {
      setDone(null)
      refresh()
    },
  })

  if (status.isLoading) return <Spinner />
  if (status.isError || !status.data) return <Alert kind="error">{errorMessage(status.error)}</Alert>
  const s = status.data
  const nowTime = now().time
  const untilOptions = slotTimes(fromMinutes(toMinutes(floorSlot(nowTime)) + 30), config.openTo)
  const runningBooking = s.todayBookings.find((b) => timePart(b.end) > nowTime)

  // ---- Checked in ----
  if (s.active && !s.active.checkedOutAt) {
    return (
      <div className="page narrow">
        <div className="success-hero">
          <div className="success-icon">
            <IconCheck width={34} height={34} />
          </div>
          <h1>Du bist eingecheckt</h1>
          <p>
            seit {timePart(s.active.checkedInAt)} Uhr · {formatDateLong(s.active.checkedInAt.slice(0, 10))}
          </p>
          {done && <p className="muted">{done.mailSent ? 'Die Bestätigung mit den Verhaltensregeln ist per E-Mail unterwegs.' : 'Die Bestätigungs-E-Mail konnte nicht gesendet werden.'}</p>}
        </div>
        {runningBooking && (
          <div className="card">
            Dein Pult heute: <strong>{runningBooking.deskName}</strong>, {timePart(runningBooking.start)}–{timePart(runningBooking.end)}
          </div>
        )}
        <section className="card stack">
          <h2>Beim Verlassen des Büros</h2>
          {runningBooking && (
            <label className="check">
              <input type="checkbox" checked={releaseDesk} onChange={(e) => setReleaseDesk(e.target.checked)} />
              Pult für den Rest des Tages freigeben
            </label>
          )}
          {checkOut.isError && <Alert kind="error">{errorMessage(checkOut.error)}</Alert>}
          <button className="btn btn-primary btn-lg btn-block" onClick={() => checkOut.mutate()} disabled={checkOut.isPending}>
            {checkOut.isPending ? 'Bitte warten …' : 'Jetzt auschecken'}
          </button>
        </section>
      </div>
    )
  }

  // ---- Key holder ----
  if (!s.needsCheckIn && !force) {
    return (
      <div className="page narrow">
        <div className="page-head">
          <h1>Check-in</h1>
        </div>
        <div className="card info-card">
          <IconKey width={28} height={28} />
          <div>
            <strong>Du hast einen Büroschlüssel.</strong>
            <p className="muted">Für dich ist kein Check-in nötig. Ein Pult kannst du direkt im Plan reservieren.</p>
          </div>
        </div>
        <div className="actions">
          <Link to="/" className="btn btn-primary">
            Pult reservieren
          </Link>
          <button className="btn btn-ghost" onClick={() => setForce(true)}>
            Trotzdem einchecken
          </button>
        </div>
      </div>
    )
  }

  // ---- Check-in form ----
  return (
    <div className="page narrow">
      <div className="page-head">
        <h1>Im Büro anmelden</h1>
        <p className="muted">
          Hallo {me.name}! Personen ohne Schlüssel melden sich beim Betreten des Büros hier an.
        </p>
      </div>

      {s.todayBookings.length > 0 && (
        <Alert kind="info">
          Deine Reservation heute:{' '}
          {s.todayBookings.map((b) => `${b.deskName} ${timePart(b.start)}–${timePart(b.end)}`).join(', ')}
        </Alert>
      )}

      <form
        className="stack"
        onSubmit={(e) => {
          e.preventDefault()
          if (accepted) checkIn.mutate()
        }}
      >
        {s.todayBookings.length === 0 && (
          <section className="card stack">
            <label className="check check-lg">
              <input type="checkbox" checked={withDesk} onChange={(e) => setWithDesk(e.target.checked)} />
              Pult reservieren <span className="muted">(optional)</span>
            </label>
            {withDesk &&
              (s.freeDesks.length === 0 ? (
                <Alert kind="warn">Im Moment ist kein Pult frei.</Alert>
              ) : (
                <div className="time-range">
                  <label className="field">
                    <span>Freies Pult</span>
                    <select value={deskId} onChange={(e) => setDeskId(e.target.value)} required>
                      <option value="">Bitte wählen …</option>
                      {s.freeDesks.map((d) => (
                        <option key={d.id} value={d.id}>
                          {d.name}
                          {d.description ? ` – ${d.description}` : ''}
                        </option>
                      ))}
                    </select>
                  </label>
                  <TimeSelect id="ci-until" label="Bis" value={untilOptions.includes(until) ? until : untilOptions[untilOptions.length - 1]} options={untilOptions} onChange={setUntil} />
                </div>
              ))}
          </section>
        )}

        <section className="card stack">
          <h2>Erklärung</h2>
          <div className="declaration">
            <FormattedText text={s.declaration.content} />
          </div>
          <label className="check check-lg accept">
            <input type="checkbox" checked={accepted} onChange={(e) => setAccepted(e.target.checked)} required />
            Ich habe die Erklärung gelesen und akzeptiere sie.
          </label>
        </section>

        {checkIn.isError && <Alert kind="error">{errorMessage(checkIn.error)}</Alert>}
        <div className="sticky-actions">
          <button className="btn btn-primary btn-lg btn-block" disabled={!accepted || checkIn.isPending || (withDesk && !deskId)}>
            {checkIn.isPending ? 'Bitte warten …' : 'Jetzt einchecken'}
          </button>
        </div>
      </form>
    </div>
  )
}
