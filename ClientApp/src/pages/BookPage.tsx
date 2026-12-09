import { useEffect, useMemo, useState } from 'react'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, errorMessage } from '../lib/api'
import { useApp, useMe } from '../lib/app'
import type { Booking, DayData, Occurrence } from '../lib/types'
import { addDays, datePart, floorSlot, formatDateFull, formatDateLong, fromMinutes, slotTimes, timePart, toMinutes, weekday, WEEKDAYS } from '../lib/time'
import { Alert, Spinner, TimeSelect } from '../components/Ui'
import { IconCheck, IconChevronLeft, IconRepeat } from '../components/Icons'

interface PersonOption {
  id: string
  name: string
  email: string
  isGuest: boolean
}

interface BookingResult {
  created: { id: string; start: string; end: string }[]
  skipped: Occurrence[]
  seriesId: string | null
  mailSent: boolean
}

function useDebounced<T>(value: T, ms: number) {
  const [v, setV] = useState(value)
  useEffect(() => {
    const t = setTimeout(() => setV(value), ms)
    return () => clearTimeout(t)
  }, [value, ms])
  return v
}

export function BookPage() {
  const { deskId = '' } = useParams()
  const [params] = useSearchParams()
  const { config, now } = useApp()
  const me = useMe()
  const navigate = useNavigate()
  const qc = useQueryClient()
  const today = now().date

  const [date, setDate] = useState(params.get('date') ?? today)
  const [from, setFrom] = useState(params.get('from') ?? '08:00')
  const [to, setTo] = useState(params.get('to') ?? '17:00')
  const [pickEnd, setPickEnd] = useState(false)

  const [forMode, setForMode] = useState<'me' | 'other'>('me')
  const [search, setSearch] = useState('')
  const [person, setPerson] = useState<PersonOption | null>(null)
  const [newPerson, setNewPerson] = useState(false)
  const [newEmail, setNewEmail] = useState('')
  const [newName, setNewName] = useState('')

  const [repeat, setRepeat] = useState(false)
  const [weekdays, setWeekdays] = useState<number[]>([weekday(date)])
  const [interval, setInterval] = useState(1)
  const maxUntil = addDays(today, config.maxSeriesDays)
  const [until, setUntil] = useState(() => (addDays(date, 7 * 12) < maxUntil ? addDays(date, 7 * 12) : maxUntil))

  const [result, setResult] = useState<BookingResult | null>(null)

  const day = useQuery({ queryKey: ['day', date], queryFn: () => api.get<DayData>(`/api/day?date=${date}`) })
  const desk = day.data?.desks.find((d) => d.id === deskId)
  const deskBookings = useMemo(() => (day.data?.bookings ?? []).filter((b) => b.deskId === deskId), [day.data, deskId])
  const myOtherBookings = useMemo(() => (day.data?.bookings ?? []).filter((b) => b.deskId !== deskId && b.isMine), [day.data, deskId])

  const times = slotTimes(config.openFrom, config.openTo)
  const nowSlot = date === today ? floorSlot(now().time) : '00:00'

  const debouncedSearch = useDebounced(search, 250)
  const people = useQuery({
    queryKey: ['people', debouncedSearch],
    queryFn: () => api.get<PersonOption[]>(`/api/users/search?q=${encodeURIComponent(debouncedSearch)}`),
    enabled: forMode === 'other' && !me.isGuest && !person && !newPerson,
  })

  const body = useMemo(() => {
    const b: Record<string, unknown> = { deskId, date, from, to }
    if (forMode === 'other') {
      if (person) b.forUserId = person.id
      else if (newPerson) {
        b.forEmail = newEmail
        b.forName = newName
      }
    }
    if (repeat) b.recurrence = { intervalWeeks: interval, weekdays, until }
    return b
  }, [deskId, date, from, to, forMode, person, newPerson, newEmail, newName, repeat, interval, weekdays, until])

  const personReady = forMode === 'me' || !!person || (newPerson && /\S+@\S+\.\S+/.test(newEmail) && newName.trim().length > 1)
  const debouncedBody = useDebounced(body, 300)
  const preview = useQuery({
    queryKey: ['preview', debouncedBody],
    queryFn: () => api.post<{ freeCount: number; occurrences: Occurrence[]; person: { name: string } }>('/api/bookings/preview', debouncedBody),
    enabled: repeat && personReady && weekdays.length > 0,
    retry: false,
  })

  const book = useMutation({
    mutationFn: () => api.post<BookingResult>('/api/bookings', body),
    onSuccess: (r) => {
      setResult(r)
      qc.invalidateQueries({ queryKey: ['day'] })
      qc.invalidateQueries({ queryKey: ['mine'] })
      window.scrollTo({ top: 0 })
    },
  })

  // Conflict for a single booking, computed locally for instant feedback
  const singleConflict = useMemo(() => {
    if (repeat) return null
    const f = toMinutes(from)
    const t = toMinutes(to)
    const hit = deskBookings.find((b) => toMinutes(timePart(b.start)) < t && toMinutes(timePart(b.end)) > f)
    if (hit) return `In diesem Zeitraum ist das Pult bereits reserviert (${hit.userName ?? 'belegt'}, ${timePart(hit.start)}–${timePart(hit.end)}).`
    if (forMode === 'me') {
      const mine = myOtherBookings.find((b) => b.userId === me.id && toMinutes(timePart(b.start)) < t && toMinutes(timePart(b.end)) > f)
      if (mine) return `Du hast in diesem Zeitraum bereits Pult ${desks(day.data, mine)} reserviert.`
    }
    if (date === today && to <= nowSlot) return 'Der Zeitraum liegt in der Vergangenheit.'
    return null
  }, [repeat, from, to, deskBookings, myOtherBookings, forMode, me.id, date, today, nowSlot, day.data])

  function clickSlot(slot: string) {
    if (pickEnd && slot >= from) {
      setTo(fromMinutes(toMinutes(slot) + 30))
      setPickEnd(false)
    } else {
      setFrom(slot)
      setTo(fromMinutes(toMinutes(slot) + 30))
      setPickEnd(true)
    }
  }

  if (day.isLoading) return <Spinner />
  if (!desk)
    return (
      <div className="page">
        <Alert kind="error">Dieses Pult gibt es nicht (mehr).</Alert>
        <Link to="/" className="btn">
          Zum Plan
        </Link>
      </div>
    )

  if (result) {
    return (
      <div className="page narrow">
        <div className="success-hero">
          <div className="success-icon">
            <IconCheck width={34} height={34} />
          </div>
          <h1>{result.created.length === 1 ? 'Reserviert!' : `${result.created.length} Termine reserviert`}</h1>
          <p>
            Pult <strong>{desk.name}</strong>
            {result.created.length === 1 && (
              <>
                {' '}
                · {formatDateLong(datePart(result.created[0].start))}, {timePart(result.created[0].start)}–{timePart(result.created[0].end)}
              </>
            )}
          </p>
          <p className="muted">{result.mailSent ? 'Die Bestätigung mit den Verhaltensregeln wurde per E-Mail verschickt.' : 'Die Bestätigungs-E-Mail konnte nicht gesendet werden.'}</p>
        </div>
        {result.skipped.length > 0 && (
          <Alert kind="warn">
            <strong>{result.skipped.length} Termin(e) nicht reserviert:</strong>
            <ul className="compact">
              {result.skipped.map((o) => (
                <li key={o.start}>
                  {formatDateFull(datePart(o.start))}: {o.conflict}
                </li>
              ))}
            </ul>
          </Alert>
        )}
        {!me.hasKey && forMode === 'me' && date === today && (
          <Alert kind="info">
            Du hast keinen Schlüssel. Bitte melde dich beim Betreten des Büros an.{' '}
            <Link to="/checkin">Jetzt einchecken</Link>
          </Alert>
        )}
        <div className="actions">
          <Link to={`/?date=${date}`} className="btn">
            Zum Plan
          </Link>
          <Link to="/meine" className="btn btn-primary">
            Meine Reservationen
          </Link>
        </div>
      </div>
    )
  }

  const occupied = (slot: string) => {
    const m = toMinutes(slot)
    return deskBookings.find((b) => toMinutes(timePart(b.start)) <= m && toMinutes(timePart(b.end)) > m)
  }

  const canSubmit = personReady && !book.isPending && (repeat ? weekdays.length > 0 && (preview.data?.freeCount ?? 0) > 0 : !singleConflict)

  return (
    <div className="page narrow">
      <button className="back-link" onClick={() => navigate(-1)}>
        <IconChevronLeft width={18} height={18} /> Zurück zum Plan
      </button>
      <div className="page-head">
        <h1>Pult {desk.name}</h1>
        {desk.description && <p className="muted">{desk.description}</p>}
      </div>

      {desk.permanentUser ? (
        <Alert kind="info">Dieses Pult ist fest vergeben an {desk.permanentUser.name} und kann nicht reserviert werden.</Alert>
      ) : (
        <form
          className="stack"
          onSubmit={(e) => {
            e.preventDefault()
            if (canSubmit) book.mutate()
          }}
        >
          <section className="card stack">
            <h2>Wann?</h2>
            <label className="field">
              <span>Datum</span>
              <input
                type="date"
                value={date}
                min={today}
                max={addDays(today, config.maxDaysAhead)}
                onChange={(e) => {
                  if (!e.target.value) return
                  setDate(e.target.value)
                  if (!repeat) setWeekdays([weekday(e.target.value)])
                }}
                required
              />
            </label>
            <div className="time-range">
              <TimeSelect id="book-from" label="Von" value={from} options={times.slice(0, -1)} onChange={(v) => { setFrom(v); if (v >= to) setTo(fromMinutes(toMinutes(v) + 30)) }} />
              <TimeSelect id="book-to" label="Bis" value={to} options={times.filter((t) => t > from)} onChange={setTo} />
            </div>

            <div>
              <div className="timeline-head">
                <span>Belegung am {formatDateLong(date)}</span>
                <span className="muted small">{pickEnd ? 'Jetzt Endzeit antippen' : 'Startzeit antippen'}</span>
              </div>
              <div className="timeline" role="group" aria-label="Halbstunden-Belegung">
                {times.slice(0, -1).map((slot) => {
                  const occ = occupied(slot)
                  const selected = slot >= from && slot < to
                  const past = slot < nowSlot
                  return (
                    <button
                      type="button"
                      key={slot}
                      className={`slot ${occ ? (occ.isMine ? 'slot-mine' : 'slot-busy') : ''} ${selected ? 'slot-selected' : ''} ${past ? 'slot-past' : ''}`}
                      onClick={() => !past && clickSlot(slot)}
                      disabled={past}
                      title={`${slot}–${fromMinutes(toMinutes(slot) + 30)}${occ ? ` · ${occ.userName ?? 'belegt'}` : ' · frei'}`}
                      aria-pressed={selected}
                    >
                      {slot.endsWith(':00') && <span className="slot-label">{slot.slice(0, 2)}</span>}
                    </button>
                  )
                })}
              </div>
              {deskBookings.length > 0 && (
                <ul className="booking-chips">
                  {deskBookings.map((b) => (
                    <li key={b.id} className={b.isMine ? 'chip chip-mine' : 'chip'}>
                      {timePart(b.start)}–{timePart(b.end)} · {b.userName ?? 'belegt'}
                    </li>
                  ))}
                </ul>
              )}
            </div>
          </section>

          {!me.isGuest && (
            <section className="card stack">
              <h2>Für wen?</h2>
              <div className="segmented" role="radiogroup">
                <button type="button" role="radio" aria-checked={forMode === 'me'} className={forMode === 'me' ? 'active' : ''} onClick={() => setForMode('me')}>
                  Für mich
                </button>
                <button type="button" role="radio" aria-checked={forMode === 'other'} className={forMode === 'other' ? 'active' : ''} onClick={() => setForMode('other')}>
                  Für eine andere Person
                </button>
              </div>
              {forMode === 'other' && (
                <div className="stack">
                  {person ? (
                    <div className="selected-person">
                      <span>
                        <strong>{person.name}</strong> <span className="muted">{person.email}</span>
                      </span>
                      <button type="button" className="btn btn-ghost btn-sm" onClick={() => setPerson(null)}>
                        Ändern
                      </button>
                    </div>
                  ) : newPerson ? (
                    <>
                      <label className="field">
                        <span>Name</span>
                        <input value={newName} onChange={(e) => setNewName(e.target.value)} required />
                      </label>
                      <label className="field">
                        <span>E-Mail (erhält die Bestätigung)</span>
                        <input type="email" value={newEmail} onChange={(e) => setNewEmail(e.target.value)} required />
                      </label>
                      <button type="button" className="btn btn-ghost btn-sm" onClick={() => setNewPerson(false)}>
                        Bestehende Person suchen
                      </button>
                    </>
                  ) : (
                    <>
                      <label className="field">
                        <span>Person suchen</span>
                        <input value={search} onChange={(e) => setSearch(e.target.value)} placeholder="Name oder E-Mail" autoComplete="off" />
                      </label>
                      <ul className="pick-list">
                        {(people.data ?? [])
                          .filter((p) => p.id !== me.id)
                          .map((p) => (
                            <li key={p.id}>
                              <button type="button" onClick={() => setPerson(p)}>
                                <strong>{p.name}</strong> <span className="muted">{p.email}</span>
                                {p.isGuest && <span className="badge">Gast</span>}
                              </button>
                            </li>
                          ))}
                      </ul>
                      <button type="button" className="btn btn-sm" onClick={() => setNewPerson(true)}>
                        Neue Person (z. B. Gast) erfassen
                      </button>
                    </>
                  )}
                </div>
              )}
            </section>
          )}

          <section className="card stack">
            <label className="check check-lg">
              <input type="checkbox" checked={repeat} onChange={(e) => setRepeat(e.target.checked)} />
              <IconRepeat width={20} height={20} /> Serie (wiederkehrend reservieren)
            </label>
            {repeat && (
              <>
                <div className="field">
                  <span>Wochentage</span>
                  <div className="weekday-chips">
                    {WEEKDAYS.map((w) => (
                      <button
                        type="button"
                        key={w.value}
                        aria-pressed={weekdays.includes(w.value)}
                        className={weekdays.includes(w.value) ? 'chip-toggle on' : 'chip-toggle'}
                        onClick={() => setWeekdays(weekdays.includes(w.value) ? weekdays.filter((x) => x !== w.value) : [...weekdays, w.value])}
                      >
                        {w.short}
                      </button>
                    ))}
                  </div>
                </div>
                <div className="time-range">
                  <label className="field">
                    <span>Wiederholung</span>
                    <select value={interval} onChange={(e) => setInterval(Number(e.target.value))}>
                      <option value={1}>Jede Woche</option>
                      <option value={2}>Alle 2 Wochen</option>
                      <option value={3}>Alle 3 Wochen</option>
                      <option value={4}>Alle 4 Wochen</option>
                    </select>
                  </label>
                  <label className="field">
                    <span>Bis und mit</span>
                    <input type="date" value={until} min={date} max={maxUntil} onChange={(e) => e.target.value && setUntil(e.target.value)} />
                  </label>
                </div>
                {preview.isFetching && <Spinner label="Prüfe Verfügbarkeit …" />}
                {preview.isError && <Alert kind="error">{errorMessage(preview.error)}</Alert>}
                {preview.data && !preview.isFetching && (
                  <SeriesPreview occurrences={preview.data.occurrences} freeCount={preview.data.freeCount} />
                )}
              </>
            )}
          </section>

          {singleConflict && <Alert kind="warn">{singleConflict}</Alert>}
          {book.isError && <Alert kind="error">{errorMessage(book.error)}</Alert>}

          <div className="sticky-actions">
            <button className="btn btn-primary btn-lg btn-block" disabled={!canSubmit}>
              {book.isPending
                ? 'Wird reserviert …'
                : repeat
                  ? `${preview.data?.freeCount ?? 0} Termine reservieren`
                  : `${desk.name} reservieren · ${from}–${to}`}
            </button>
          </div>
        </form>
      )}
    </div>
  )
}

function desks(day: DayData | undefined, b: Booking) {
  return day?.desks.find((d) => d.id === b.deskId)?.name ?? ''
}

function SeriesPreview({ occurrences, freeCount }: { occurrences: Occurrence[]; freeCount: number }) {
  const [showAll, setShowAll] = useState(false)
  const conflicts = occurrences.filter((o) => o.conflict)
  const shown = showAll ? occurrences : occurrences.slice(0, 8)
  return (
    <div className="series-preview">
      <p>
        <strong>{freeCount}</strong> von {occurrences.length} Terminen sind frei
        {conflicts.length > 0 && <> – {conflicts.length} werden übersprungen</>}.
      </p>
      <ul className="occ-list">
        {shown.map((o) => (
          <li key={o.start} className={o.conflict ? 'occ conflict' : 'occ'}>
            <span>{formatDateFull(datePart(o.start))}</span>
            <span>{o.conflict ?? `${timePart(o.start)}–${timePart(o.end)}`}</span>
          </li>
        ))}
      </ul>
      {occurrences.length > 8 && (
        <button type="button" className="btn btn-ghost btn-sm" onClick={() => setShowAll(!showAll)}>
          {showAll ? 'Weniger anzeigen' : `Alle ${occurrences.length} Termine anzeigen`}
        </button>
      )}
    </div>
  )
}
