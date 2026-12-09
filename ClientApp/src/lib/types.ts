export interface AppConfig {
  officeName: string
  openFrom: string
  openTo: string
  slotMinutes: number
  maxDaysAhead: number
  maxSeriesDays: number
  today: string
  now: string
  microsoftLogin: boolean
  devLogin: boolean
  employeeDomains: string[]
}

export interface Me {
  id: string
  name: string
  email: string
  isGuest: boolean
  hasKey: boolean
  isAdmin: boolean
  isActive: boolean
  lastLoginUtc: string | null
}

export interface Person {
  id: string
  name: string
}

export interface Floor {
  id: string
  name: string
  sortOrder: number
  hasPlan: boolean
  planVersion: number
}

export interface Desk {
  id: string
  floorId: string
  name: string
  description: string | null
  x: number
  y: number
  width: number
  height: number
  isActive: boolean
  permanentUser: Person | null
}

export interface Booking {
  id: string
  deskId: string
  deskName: string | null
  userId: string
  userName: string | null
  createdByUserId: string
  createdByName: string | null
  start: string
  end: string
  seriesId: string | null
  isMine: boolean
  canCancel: boolean
}

export interface DayData {
  date: string
  desks: Desk[]
  bookings: Booking[]
}

export interface Occurrence {
  start: string
  end: string
  conflict: string | null
}

export interface CheckIn {
  id: string
  checkedInAt: string
  checkedOutAt: string | null
  declarationVersion: number
  bookingId: string | null
  source: string
}

export interface CheckInStatus {
  needsCheckIn: boolean
  active: CheckIn | null
  todayBookings: Booking[]
  declaration: { version: number; content: string }
  freeDesks: { id: string; name: string; floorId: string; description: string | null }[]
  now: string
}

export interface UserAdmin extends Me {}

export interface DeskEdit {
  id: string | null
  name: string
  description: string | null
  x: number
  y: number
  width: number
  height: number
  isActive: boolean
  permanentUserId: string | null
}

export interface TextDoc {
  key: string
  version: number
  content: string
}

export interface PresenceEntry {
  user: { id: string; name: string; email: string; isGuest: boolean; hasKey: boolean }
  checkIn: CheckIn | null
  bookings: { id: string; start: string; end: string; desk: string }[]
}
