import { NavLink, Outlet } from 'react-router-dom'

export function AdminLayout() {
  const tabs = [
    { to: 'plan', label: 'Grundriss & Pulte' },
    { to: 'benutzer', label: 'Benutzer' },
    { to: 'anwesenheit', label: 'Anwesenheit' },
    { to: 'texte', label: 'Texte' },
    { to: 'qr', label: 'QR-Code' },
  ]
  return (
    <div className="page wide">
      <div className="page-head">
        <h1>Administration</h1>
      </div>
      <nav className="tabs admin-tabs" aria-label="Admin-Bereiche">
        {tabs.map((t) => (
          <NavLink key={t.to} to={t.to} className={({ isActive }) => (isActive ? 'tab active' : 'tab')}>
            {t.label}
          </NavLink>
        ))}
      </nav>
      <Outlet />
    </div>
  )
}
