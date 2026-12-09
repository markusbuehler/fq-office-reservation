import { useState, type FormEvent } from 'react'
import { Navigate, useSearchParams } from 'react-router-dom'
import { useApp } from '../lib/app'
import { api, errorMessage } from '../lib/api'
import { Alert } from '../components/Ui'

const ERRORS: Record<string, string> = {
  link: 'Der Anmeldelink ist ungültig oder abgelaufen. Bitte fordere einen neuen an.',
  inactive: 'Dein Zugang ist deaktiviert. Bitte wende dich an das Büro-Team.',
  microsoft: 'Die Microsoft-Anmeldung hat nicht geklappt. Bitte versuche es erneut oder wende dich an das Büro-Team.',
}

export function LoginPage() {
  const { config, me } = useApp()
  const [params] = useSearchParams()
  const returnUrl = params.get('returnUrl') || '/'
  const safeReturn = returnUrl.startsWith('/') && !returnUrl.startsWith('//') ? returnUrl : '/'
  const isCheckIn = safeReturn.startsWith('/checkin')

  const [mode, setMode] = useState<'choose' | 'guest' | 'sent' | 'dev'>('choose')
  const [email, setEmail] = useState('')
  const [name, setName] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(params.get('error') ? ERRORS[params.get('error')!] ?? 'Anmeldung fehlgeschlagen.' : null)
  const [dev, setDev] = useState({ admin: false, hasKey: false, guest: false })

  if (me) return <Navigate to={safeReturn} replace />

  async function sendGuestLink(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await api.post('/api/auth/guest', { email, name, returnUrl: safeReturn })
      setMode('sent')
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      setBusy(false)
    }
  }

  async function devLogin(e: FormEvent) {
    e.preventDefault()
    setBusy(true)
    setError(null)
    try {
      await api.post('/api/auth/dev', { email, name, ...dev })
      window.location.assign(safeReturn)
    } catch (err) {
      setError(errorMessage(err))
      setBusy(false)
    }
  }

  return (
    <div className="login-page">
      <div className="login-card">
        <div className="login-brand">
          <img src="/favicon.svg" alt="" width={48} height={48} />
          <div>
            <h1>{config.officeName}</h1>
            <p>{isCheckIn ? 'Anmelden, um im Büro einzuchecken' : 'Pulte reservieren und im Büro einchecken'}</p>
          </div>
        </div>

        {error && <Alert kind="error">{error}</Alert>}

        {mode === 'choose' && (
          <div className="stack">
            {config.microsoftLogin && (
              <a className="btn btn-primary btn-lg btn-block" href={`/auth/microsoft?returnUrl=${encodeURIComponent(safeReturn)}`}>
                <MicrosoftLogo /> Mit Microsoft anmelden
              </a>
            )}
            <button className="btn btn-lg btn-block" onClick={() => setMode('guest')}>
              Als Gast anmelden (E-Mail-Link)
            </button>
            {config.devLogin && (
              <button className="btn btn-ghost btn-block" onClick={() => setMode('dev')}>
                Entwickler-Anmeldung
              </button>
            )}
            {config.microsoftLogin && <p className="hint">Mitarbeitende melden sich mit ihrem Microsoft-Firmenkonto an.</p>}
          </div>
        )}

        {mode === 'guest' && (
          <form className="stack" onSubmit={sendGuestLink}>
            <p className="hint">Wir senden dir einen Anmeldelink per E-Mail. Ein Passwort brauchst du nicht.</p>
            <label className="field">
              <span>Vor- und Nachname</span>
              <input value={name} onChange={(e) => setName(e.target.value)} required minLength={2} autoComplete="name" />
            </label>
            <label className="field">
              <span>E-Mail</span>
              <input type="email" value={email} onChange={(e) => setEmail(e.target.value)} required autoComplete="email" inputMode="email" />
            </label>
            <button className="btn btn-primary btn-lg btn-block" disabled={busy}>
              {busy ? 'Wird gesendet …' : 'Anmeldelink senden'}
            </button>
            <button type="button" className="btn btn-ghost btn-block" onClick={() => setMode('choose')}>
              Zurück
            </button>
          </form>
        )}

        {mode === 'sent' && (
          <div className="stack">
            <Alert kind="success">
              Wir haben einen Anmeldelink an <strong>{email}</strong> gesendet. Öffne ihn auf diesem Gerät, um dich anzumelden.
            </Alert>
            <p className="hint">Keine E-Mail erhalten? Prüfe den Spam-Ordner oder fordere den Link erneut an.</p>
            <button className="btn btn-block" onClick={() => setMode('guest')}>
              Erneut senden
            </button>
          </div>
        )}

        {mode === 'dev' && (
          <form className="stack" onSubmit={devLogin}>
            <Alert kind="warn">Nur in der Entwicklungsumgebung verfügbar.</Alert>
            <label className="field">
              <span>Name</span>
              <input value={name} onChange={(e) => setName(e.target.value)} />
            </label>
            <label className="field">
              <span>E-Mail</span>
              <input type="email" value={email} onChange={(e) => setEmail(e.target.value)} required />
            </label>
            <label className="check">
              <input type="checkbox" checked={dev.admin} onChange={(e) => setDev({ ...dev, admin: e.target.checked })} /> Admin
            </label>
            <label className="check">
              <input type="checkbox" checked={dev.hasKey} onChange={(e) => setDev({ ...dev, hasKey: e.target.checked })} /> Hat Schlüssel
            </label>
            <label className="check">
              <input type="checkbox" checked={dev.guest} onChange={(e) => setDev({ ...dev, guest: e.target.checked })} /> Gast
            </label>
            <button className="btn btn-primary btn-block" disabled={busy}>
              Anmelden
            </button>
            <button type="button" className="btn btn-ghost btn-block" onClick={() => setMode('choose')}>
              Zurück
            </button>
          </form>
        )}
      </div>
    </div>
  )
}

function MicrosoftLogo() {
  return (
    <svg width="18" height="18" viewBox="0 0 21 21" aria-hidden="true">
      <rect x="1" y="1" width="9" height="9" fill="#f25022" />
      <rect x="11" y="1" width="9" height="9" fill="#7fba00" />
      <rect x="1" y="11" width="9" height="9" fill="#00a4ef" />
      <rect x="11" y="11" width="9" height="9" fill="#ffb900" />
    </svg>
  )
}
