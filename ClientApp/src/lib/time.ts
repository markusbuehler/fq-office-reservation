// All server times are office-local strings like "2026-12-09T08:00:00". We never convert them through the
// browser's time zone; dates are handled as "yyyy-MM-dd" strings and times as "HH:mm" strings.

export const datePart = (dt: string) => dt.slice(0, 10)
export const timePart = (dt: string) => dt.slice(11, 16)

export function toMinutes(hhmm: string): number {
  const [h, m] = hhmm.split(':').map(Number)
  return h * 60 + m
}

export function fromMinutes(min: number): string {
  if (min >= 24 * 60) return '24:00'
  return `${String(Math.floor(min / 60)).padStart(2, '0')}:${String(min % 60).padStart(2, '0')}`
}

export function slotTimes(from: string, to: string, step = 30): string[] {
  const res: string[] = []
  for (let m = toMinutes(from); m <= toMinutes(to); m += step) res.push(fromMinutes(m))
  return res
}

/** Floors an "HH:mm" time to the slot grid. */
export const floorSlot = (hhmm: string, step = 30) => fromMinutes(Math.floor(toMinutes(hhmm) / step) * step)

function parseDate(d: string): Date {
  const [y, m, day] = d.split('-').map(Number)
  return new Date(Date.UTC(y, m - 1, day))
}

export function addDays(d: string, days: number): string {
  const dt = parseDate(d)
  dt.setUTCDate(dt.getUTCDate() + days)
  return dt.toISOString().slice(0, 10)
}

export const weekday = (d: string) => parseDate(d).getUTCDay()

const fmtLong = new Intl.DateTimeFormat('de-CH', { weekday: 'long', day: 'numeric', month: 'long', timeZone: 'UTC' })
const fmtShort = new Intl.DateTimeFormat('de-CH', { weekday: 'short', day: 'numeric', month: 'numeric', timeZone: 'UTC' })
const fmtFull = new Intl.DateTimeFormat('de-CH', { weekday: 'short', day: 'numeric', month: 'short', year: 'numeric', timeZone: 'UTC' })

export const formatDateLong = (d: string) => fmtLong.format(parseDate(d))
export const formatDateShort = (d: string) => fmtShort.format(parseDate(d))
export const formatDateFull = (d: string) => fmtFull.format(parseDate(d))

export function relativeDay(d: string, today: string): string | null {
  if (d === today) return 'Heute'
  if (d === addDays(today, 1)) return 'Morgen'
  return null
}

export const WEEKDAYS: { value: number; short: string }[] = [
  { value: 1, short: 'Mo' },
  { value: 2, short: 'Di' },
  { value: 3, short: 'Mi' },
  { value: 4, short: 'Do' },
  { value: 5, short: 'Fr' },
  { value: 6, short: 'Sa' },
  { value: 0, short: 'So' },
]

/** Office-local "now" derived from the server clock at load time plus elapsed browser time. */
export function officeNow(serverNow: string, loadedAt: number): { date: string; time: string } {
  const [d, t] = serverNow.split('T')
  const [y, mo, da] = d.split('-').map(Number)
  const [h, mi, s] = t.split(':').map(Number)
  const base = Date.UTC(y, mo - 1, da, h, mi, Math.floor(s || 0))
  const now = new Date(base + (Date.now() - loadedAt))
  const iso = now.toISOString()
  return { date: iso.slice(0, 10), time: iso.slice(11, 16) }
}
