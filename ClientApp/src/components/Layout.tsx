import { NavLink, Outlet, useNavigate } from 'react-router-dom'
import { useQueryClient } from '@tanstack/react-query'
import { useApp, useMe } from '../lib/app'
import { api } from '../lib/api'
import { IconDoor, IconList, IconLogout, IconPlan, IconSettings } from './Icons'

export function Layout() {
  const { config } = useApp()
  const me = useMe()
  const navigate = useNavigate()
  const qc = useQueryClient()

  async function logout() {
    await api.post('/api/auth/logout')
    qc.clear()
    await qc.invalidateQueries()
    navigate('/login', { replace: true })
    window.location.reload()
  }

  const links = [
    { to: '/', label: 'Plan', icon: <IconPlan />, end: true },
    { to: '/meine', label: 'Meine', icon: <IconList /> },
    { to: '/checkin', label: me.hasKey ? 'Check-in' : 'Check-in', icon: <IconDoor /> },
    ...(me.isAdmin ? [{ to: '/admin', label: 'Admin', icon: <IconSettings /> }] : []),
  ]

  return (
    <div className="app">
      <a className="skip-link" href="#main">
        Zum Inhalt
      </a>
      <header className="topbar">
        <NavLink to="/" className="brand">
          <img src="/favicon.svg" alt="" width={30} height={30} />
          <span>{config.officeName}</span>
        </NavLink>
        <nav className="topnav" aria-label="Hauptnavigation">
          {links.map((l) => (
            <NavLink key={l.to} to={l.to} end={l.end}>
              {l.icon}
              {l.label === 'Meine' ? 'Meine Reservationen' : l.label}
            </NavLink>
          ))}
        </nav>
        <div className="user-menu">
          <span className="user-name" title={me.email}>
            {me.name}
            {me.isGuest && <span className="badge">Gast</span>}
          </span>
          <button className="icon-btn" onClick={logout} title="Abmelden" aria-label="Abmelden">
            <IconLogout />
          </button>
        </div>
      </header>
      <main id="main" className="main">
        <Outlet />
      </main>
      <nav className="bottomnav" aria-label="Hauptnavigation">
        {links.map((l) => (
          <NavLink key={l.to} to={l.to} end={l.end}>
            {l.icon}
            <span>{l.label}</span>
          </NavLink>
        ))}
      </nav>
    </div>
  )
}
