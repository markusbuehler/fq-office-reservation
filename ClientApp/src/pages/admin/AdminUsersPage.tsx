import { useState, type FormEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, errorMessage } from '../../lib/api'
import { useMe } from '../../lib/app'
import type { UserAdmin } from '../../lib/types'
import { Alert, Modal, Spinner } from '../../components/Ui'
import { IconPlus } from '../../components/Icons'

export function AdminUsersPage() {
  const me = useMe()
  const qc = useQueryClient()
  const users = useQuery({ queryKey: ['admin-users'], queryFn: () => api.get<UserAdmin[]>('/api/admin/users') })
  const [q, setQ] = useState('')
  const [filter, setFilter] = useState<'all' | 'nokey' | 'guests' | 'inactive'>('all')
  const [adding, setAdding] = useState(false)
  const [form, setForm] = useState({ email: '', name: '', hasKey: false, isAdmin: false })
  const [error, setError] = useState<string | null>(null)

  const update = useMutation({
    mutationFn: (u: UserAdmin) => api.put<UserAdmin>(`/api/admin/users/${u.id}`, { name: u.name, hasKey: u.hasKey, isAdmin: u.isAdmin, isActive: u.isActive }),
    onSuccess: () => {
      setError(null)
      qc.invalidateQueries({ queryKey: ['admin-users'] })
      qc.invalidateQueries({ queryKey: ['me'] })
    },
    onError: (e) => setError(errorMessage(e)),
  })
  const create = useMutation({
    mutationFn: () => api.post<UserAdmin>('/api/admin/users', form),
    onSuccess: () => {
      setAdding(false)
      setForm({ email: '', name: '', hasKey: false, isAdmin: false })
      qc.invalidateQueries({ queryKey: ['admin-users'] })
    },
  })

  const list = (users.data ?? [])
    .filter((u) => !q || u.name.toLowerCase().includes(q.toLowerCase()) || u.email.toLowerCase().includes(q.toLowerCase()))
    .filter((u) => (filter === 'nokey' ? !u.hasKey && u.isActive : filter === 'guests' ? u.isGuest : filter === 'inactive' ? !u.isActive : true))

  return (
    <div className="stack">
      <div className="card toolbar-row">
        <input className="search" type="search" placeholder="Name oder E-Mail suchen" value={q} onChange={(e) => setQ(e.target.value)} aria-label="Suchen" />
        <select value={filter} onChange={(e) => setFilter(e.target.value as typeof filter)} aria-label="Filter">
          <option value="all">Alle</option>
          <option value="nokey">Ohne Schlüssel</option>
          <option value="guests">Gäste</option>
          <option value="inactive">Deaktiviert</option>
        </select>
        <button className="btn btn-sm btn-primary" onClick={() => setAdding(true)}>
          <IconPlus width={16} height={16} /> Person erfassen
        </button>
      </div>
      <p className="muted small">
        Mitarbeitende werden bei der ersten Microsoft-Anmeldung automatisch erfasst. Personen <strong>ohne Schlüssel</strong> müssen beim
        Betreten des Büros einchecken.
      </p>
      {error && <Alert kind="error">{error}</Alert>}
      {users.isLoading && <Spinner />}

      <div className="card table-wrap">
        <table className="table">
          <thead>
            <tr>
              <th>Name</th>
              <th>Typ</th>
              <th className="center">Schlüssel</th>
              <th className="center">Admin</th>
              <th className="center">Aktiv</th>
              <th>Letzte Anmeldung</th>
            </tr>
          </thead>
          <tbody>
            {list.map((u) => (
              <tr key={u.id} className={!u.isActive ? 'inactive' : ''}>
                <td>
                  <strong>{u.name}</strong>
                  <div className="muted small">{u.email}</div>
                </td>
                <td>{u.isGuest ? <span className="badge">Gast</span> : 'Mitarbeitend'}</td>
                <td className="center">
                  <input type="checkbox" aria-label={`Schlüssel ${u.name}`} checked={u.hasKey} onChange={(e) => update.mutate({ ...u, hasKey: e.target.checked })} />
                </td>
                <td className="center">
                  <input type="checkbox" aria-label={`Admin ${u.name}`} checked={u.isAdmin} disabled={u.id === me.id} onChange={(e) => update.mutate({ ...u, isAdmin: e.target.checked })} />
                </td>
                <td className="center">
                  <input type="checkbox" aria-label={`Aktiv ${u.name}`} checked={u.isActive} disabled={u.id === me.id} onChange={(e) => update.mutate({ ...u, isActive: e.target.checked })} />
                </td>
                <td className="small muted">{u.lastLoginUtc ? new Date(u.lastLoginUtc).toLocaleString('de-CH', { dateStyle: 'short', timeStyle: 'short' }) : '–'}</td>
              </tr>
            ))}
          </tbody>
        </table>
      </div>

      <Modal
        open={adding}
        title="Person erfassen"
        onClose={() => setAdding(false)}
        footer={
          <>
            <button className="btn btn-ghost" onClick={() => setAdding(false)}>
              Abbrechen
            </button>
            <button className="btn btn-primary" form="add-user" disabled={create.isPending}>
              Erfassen
            </button>
          </>
        }
      >
        <form
          id="add-user"
          className="stack"
          onSubmit={(e: FormEvent) => {
            e.preventDefault()
            create.mutate()
          }}
        >
          <label className="field">
            <span>Name</span>
            <input value={form.name} onChange={(e) => setForm({ ...form, name: e.target.value })} required />
          </label>
          <label className="field">
            <span>E-Mail</span>
            <input type="email" value={form.email} onChange={(e) => setForm({ ...form, email: e.target.value })} required />
          </label>
          <label className="check">
            <input type="checkbox" checked={form.hasKey} onChange={(e) => setForm({ ...form, hasKey: e.target.checked })} /> Hat einen Büroschlüssel
          </label>
          <label className="check">
            <input type="checkbox" checked={form.isAdmin} onChange={(e) => setForm({ ...form, isAdmin: e.target.checked })} /> Administrator
          </label>
          {create.isError && <Alert kind="error">{errorMessage(create.error)}</Alert>}
        </form>
      </Modal>
    </div>
  )
}
