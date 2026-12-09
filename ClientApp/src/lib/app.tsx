import { createContext, useContext, useMemo, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { api, ApiError } from './api'
import type { AppConfig, Me } from './types'
import { officeNow } from './time'

interface AppContextValue {
  config: AppConfig
  me: Me | null
  loadedAt: number
  /** Current office-local date/time (refreshes on every render). */
  now: () => { date: string; time: string }
}

const AppContext = createContext<AppContextValue | null>(null)

export function useApp(): AppContextValue {
  const ctx = useContext(AppContext)
  if (!ctx) throw new Error('AppContext missing')
  return ctx
}

export function useMe() {
  const { me } = useApp()
  if (!me) throw new Error('Nicht angemeldet')
  return me
}

export function AppProvider({ children }: { children: (state: 'loading' | 'error' | 'ready') => ReactNode }) {
  const config = useQuery({ queryKey: ['config'], queryFn: () => api.get<AppConfig>('/api/config'), staleTime: 5 * 60_000 })
  const me = useQuery({
    queryKey: ['me'],
    queryFn: async () => {
      try {
        return await api.get<Me>('/api/me')
      } catch (e) {
        if (e instanceof ApiError && e.status === 401) return null
        throw e
      }
    },
    staleTime: 60_000,
  })

  const loadedAt = config.dataUpdatedAt
  const value = useMemo<AppContextValue | null>(() => {
    if (!config.data || me.data === undefined) return null
    const cfg = config.data
    return { config: cfg, me: me.data, loadedAt, now: () => officeNow(cfg.now, loadedAt) }
  }, [config.data, me.data, loadedAt])

  if (config.isError || me.isError) return <>{children('error')}</>
  if (!value) return <>{children('loading')}</>
  return <AppContext.Provider value={value}>{children('ready')}</AppContext.Provider>
}
