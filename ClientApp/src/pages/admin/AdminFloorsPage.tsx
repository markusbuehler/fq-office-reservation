import { useEffect, useMemo, useRef, useState, type PointerEvent as RPointerEvent } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, ApiError, errorMessage } from '../../lib/api'
import type { DeskEdit, Floor, UserAdmin } from '../../lib/types'
import { PlanCanvas } from '../../components/FloorPlan'
import { Alert, ConfirmModal, Modal, Spinner } from '../../components/Ui'
import { IconPlus } from '../../components/Icons'

type EditDesk = DeskEdit & { key: string }

const round = (v: number) => Math.round(v * 4) / 4 // snap to 0.25 %
let keySeq = 0
const newKey = () => `k${++keySeq}`

export function AdminFloorsPage() {
  const qc = useQueryClient()
  const floors = useQuery({ queryKey: ['floors'], queryFn: () => api.get<Floor[]>('/api/floors') })
  const users = useQuery({ queryKey: ['admin-users'], queryFn: () => api.get<UserAdmin[]>('/api/admin/users') })
  const [floorId, setFloorId] = useState<string | null>(null)
  const floor = floors.data?.find((f) => f.id === (floorId ?? floors.data?.[0]?.id))

  const [floorModal, setFloorModal] = useState<{ mode: 'new' | 'edit'; name: string } | null>(null)
  const [deleteFloor, setDeleteFloor] = useState(false)
  const [message, setMessage] = useState<{ kind: 'success' | 'error'; text: string } | null>(null)

  const saveFloor = useMutation({
    mutationFn: (m: { mode: 'new' | 'edit'; name: string }) =>
      m.mode === 'new'
        ? api.post<Floor>('/api/admin/floors', { name: m.name, sortOrder: floors.data?.length ?? 0 })
        : api.put<Floor>(`/api/admin/floors/${floor!.id}`, { name: m.name, sortOrder: floor!.sortOrder }),
    onSuccess: (f) => {
      setFloorModal(null)
      setFloorId(f.id)
      qc.invalidateQueries({ queryKey: ['floors'] })
    },
  })
  const removeFloor = useMutation({
    mutationFn: () => api.del(`/api/admin/floors/${floor!.id}`),
    onSuccess: () => {
      setDeleteFloor(false)
      setFloorId(null)
      qc.invalidateQueries({ queryKey: ['floors'] })
    },
  })

  if (floors.isLoading) return <Spinner />

  return (
    <div className="stack">
      <div className="floor-bar">
        <div className="tabs" role="tablist">
          {floors.data?.map((f) => (
            <button key={f.id} role="tab" aria-selected={f.id === floor?.id} className={f.id === floor?.id ? 'tab active' : 'tab'} onClick={() => setFloorId(f.id)}>
              {f.name}
            </button>
          ))}
        </div>
        <div className="row-gap">
          <button className="btn btn-sm" onClick={() => setFloorModal({ mode: 'new', name: '' })}>
            <IconPlus width={16} height={16} /> Bereich
          </button>
          {floor && (
            <>
              <button className="btn btn-sm btn-ghost" onClick={() => setFloorModal({ mode: 'edit', name: floor.name })}>
                Umbenennen
              </button>
              <button className="btn btn-sm btn-ghost danger" onClick={() => setDeleteFloor(true)} disabled={(floors.data?.length ?? 0) <= 1}>
                Löschen
              </button>
            </>
          )}
        </div>
      </div>

      {message && <Alert kind={message.kind}>{message.text}</Alert>}
      {floor && <FloorEditor key={floor.id} floor={floor} users={users.data ?? []} onMessage={setMessage} />}

      <Modal
        open={!!floorModal}
        title={floorModal?.mode === 'new' ? 'Neuer Bereich' : 'Bereich umbenennen'}
        onClose={() => setFloorModal(null)}
        footer={
          <>
            <button className="btn btn-ghost" onClick={() => setFloorModal(null)}>
              Abbrechen
            </button>
            <button className="btn btn-primary" disabled={!floorModal?.name.trim() || saveFloor.isPending} onClick={() => floorModal && saveFloor.mutate(floorModal)}>
              Speichern
            </button>
          </>
        }
      >
        <label className="field">
          <span>Name (z. B. «2. OG» oder «Open Space»)</span>
          <input value={floorModal?.name ?? ''} onChange={(e) => floorModal && setFloorModal({ ...floorModal, name: e.target.value })} autoFocus />
        </label>
        {saveFloor.isError && <Alert kind="error">{errorMessage(saveFloor.error)}</Alert>}
      </Modal>

      <ConfirmModal
        open={deleteFloor}
        title="Bereich löschen?"
        message={
          <>
            <p>Der Bereich «{floor?.name}» mit Grundriss und allen Pulten wird gelöscht.</p>
            {removeFloor.isError && <Alert kind="error">{errorMessage(removeFloor.error)}</Alert>}
          </>
        }
        confirmLabel="Löschen"
        danger
        busy={removeFloor.isPending}
        onConfirm={() => removeFloor.mutate()}
        onCancel={() => {
          setDeleteFloor(false)
          removeFloor.reset()
        }}
      />
    </div>
  )
}

function FloorEditor({ floor, users, onMessage }: {
  floor: Floor
  users: UserAdmin[]
  onMessage: (m: { kind: 'success' | 'error'; text: string } | null) => void
}) {
  const qc = useQueryClient()
  const server = useQuery({ queryKey: ['admin-desks', floor.id], queryFn: () => api.get<DeskEdit[]>(`/api/admin/floors/${floor.id}/desks`) })
  const [desks, setDesks] = useState<EditDesk[]>([])
  const [dirty, setDirty] = useState(false)
  const [selected, setSelected] = useState<string | null>(null)
  const [confirm, setConfirm] = useState<string | null>(null)
  const canvasRef = useRef<HTMLDivElement>(null)
  const drag = useRef<{ key: string; mode: 'move' | 'resize'; startX: number; startY: number; orig: EditDesk; rect: DOMRect } | null>(null)
  const fileRef = useRef<HTMLInputElement>(null)

  useEffect(() => {
    if (server.data && !dirty) setDesks(server.data.map((d) => ({ ...d, key: d.id ?? newKey() })))
  }, [server.data, dirty])

  useEffect(() => {
    const warn = (e: BeforeUnloadEvent) => {
      if (dirty) e.preventDefault()
    }
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [dirty])

  const sel = desks.find((d) => d.key === selected) ?? null
  const update = (key: string, patch: Partial<EditDesk>) => {
    setDesks((ds) => ds.map((d) => (d.key === key ? { ...d, ...patch } : d)))
    setDirty(true)
  }

  const save = useMutation({
    mutationFn: (cancelAffectedBookings: boolean) =>
      api.put<{ saved: number; deleted: number; cancelled: number }>(`/api/admin/floors/${floor.id}/desks`, {
        desks: desks.map(({ key: _key, ...d }) => d),
        cancelAffectedBookings,
      }),
    onSuccess: (r) => {
      setDirty(false)
      setConfirm(null)
      onMessage({ kind: 'success', text: `Gespeichert: ${r.saved} Pulte${r.deleted ? `, ${r.deleted} entfernt` : ''}${r.cancelled ? `, ${r.cancelled} Reservation(en) storniert` : ''}.` })
      qc.invalidateQueries({ queryKey: ['admin-desks', floor.id] })
      qc.invalidateQueries({ queryKey: ['day'] })
    },
    onError: (e) => {
      if (e instanceof ApiError && e.status === 409) setConfirm(e.message)
      else onMessage({ kind: 'error', text: errorMessage(e) })
    },
  })

  const upload = useMutation({
    mutationFn: (file: File) => {
      const fd = new FormData()
      fd.append('file', file)
      return api.put<Floor>(`/api/admin/floors/${floor.id}/plan`, fd)
    },
    onSuccess: () => {
      onMessage({ kind: 'success', text: 'Grundriss hochgeladen. Platziere die Pulte jetzt auf dem Plan.' })
      qc.invalidateQueries({ queryKey: ['floors'] })
    },
    onError: (e) => onMessage({ kind: 'error', text: errorMessage(e) }),
  })
  const removePlan = useMutation({
    mutationFn: () => api.del(`/api/admin/floors/${floor.id}/plan`),
    onSuccess: () => qc.invalidateQueries({ queryKey: ['floors'] }),
  })

  function nextName() {
    const nums = desks.map((d) => /^P(\d+)$/.exec(d.name)?.[1]).filter(Boolean).map(Number)
    return `P${String((nums.length ? Math.max(...nums) : 0) + 1).padStart(2, '0')}`
  }

  function addDesk(base?: EditDesk) {
    const d: EditDesk = base
      ? { ...base, id: null, key: newKey(), name: nextName(), x: Math.min(base.x + 2, 100 - base.width), y: Math.min(base.y + 2, 100 - base.height), permanentUserId: null }
      : { id: null, key: newKey(), name: nextName(), description: null, x: 45, y: 45, width: 8, height: 10, isActive: true, permanentUserId: null }
    setDesks((ds) => [...ds, d])
    setSelected(d.key)
    setDirty(true)
  }

  function onPointerDown(e: RPointerEvent, d: EditDesk, mode: 'move' | 'resize') {
    e.stopPropagation()
    e.preventDefault()
    setSelected(d.key)
    const rect = canvasRef.current!.getBoundingClientRect()
    drag.current = { key: d.key, mode, startX: e.clientX, startY: e.clientY, orig: d, rect }
    ;(e.target as Element).setPointerCapture(e.pointerId)
  }

  function onPointerMove(e: RPointerEvent) {
    const g = drag.current
    if (!g) return
    const dx = ((e.clientX - g.startX) / g.rect.width) * 100
    const dy = ((e.clientY - g.startY) / g.rect.height) * 100
    if (g.mode === 'move') {
      update(g.key, {
        x: round(Math.min(Math.max(g.orig.x + dx, 0), 100 - g.orig.width)),
        y: round(Math.min(Math.max(g.orig.y + dy, 0), 100 - g.orig.height)),
      })
    } else {
      update(g.key, {
        width: round(Math.min(Math.max(g.orig.width + dx, 1.5), 100 - g.orig.x)),
        height: round(Math.min(Math.max(g.orig.height + dy, 1.5), 100 - g.orig.y)),
      })
    }
  }

  function onKey(e: React.KeyboardEvent) {
    if (!sel || (e.target as HTMLElement).closest('input,select,textarea')) return
    const step = e.shiftKey ? 2 : 0.25
    const moves: Record<string, [number, number]> = { ArrowLeft: [-step, 0], ArrowRight: [step, 0], ArrowUp: [0, -step], ArrowDown: [0, step] }
    if (moves[e.key]) {
      e.preventDefault()
      const [mx, my] = moves[e.key]
      update(sel.key, { x: round(Math.min(Math.max(sel.x + mx, 0), 100 - sel.width)), y: round(Math.min(Math.max(sel.y + my, 0), 100 - sel.height)) })
    } else if (e.key === 'Delete') {
      setDesks((ds) => ds.filter((d) => d.key !== sel.key))
      setSelected(null)
      setDirty(true)
    }
  }

  const activeUsers = useMemo(() => users.filter((u) => u.isActive), [users])
  const userName = (id: string | null) => users.find((u) => u.id === id)?.name

  if (server.isLoading) return <Spinner />

  return (
    <div className="editor" onKeyDown={onKey}>
      <div className="editor-toolbar card">
        <div className="row-gap">
          <button className="btn btn-sm" onClick={() => addDesk()}>
            <IconPlus width={16} height={16} /> Pult
          </button>
          <button className="btn btn-sm" onClick={() => sel && addDesk(sel)} disabled={!sel}>
            Duplizieren
          </button>
          <span className="sep" />
          <input ref={fileRef} type="file" accept="image/png,image/jpeg,image/webp" hidden onChange={(e) => e.target.files?.[0] && upload.mutate(e.target.files[0])} />
          <button className="btn btn-sm" onClick={() => fileRef.current?.click()} disabled={upload.isPending}>
            {upload.isPending ? 'Lädt hoch …' : floor.hasPlan ? 'Grundriss ersetzen' : 'Grundriss hochladen'}
          </button>
          {floor.hasPlan && (
            <button className="btn btn-sm btn-ghost" onClick={() => removePlan.mutate()}>
              Grundriss entfernen
            </button>
          )}
        </div>
        <div className="row-gap">
          {dirty && <span className="dirty">Ungespeicherte Änderungen</span>}
          <button className="btn btn-sm btn-ghost" disabled={!dirty} onClick={() => { setDirty(false); setSelected(null) }}>
            Verwerfen
          </button>
          <button className="btn btn-sm btn-primary" disabled={!dirty || save.isPending} onClick={() => save.mutate(false)}>
            {save.isPending ? 'Speichert …' : 'Speichern'}
          </button>
        </div>
      </div>

      <div className="editor-body">
        <div className="card editor-canvas-card">
          <div ref={canvasRef} onPointerMove={onPointerMove} onPointerUp={() => (drag.current = null)} onPointerDown={() => setSelected(null)} tabIndex={0} className="editor-canvas" aria-label="Plan-Editor: Pulte verschieben mit Maus, Finger oder Pfeiltasten">
            <PlanCanvas floor={floor} className="editing">
              {desks.map((d) => (
                <div
                  key={d.key}
                  className={`desk edit-desk ${d.key === selected ? 'selected' : ''} ${!d.isActive ? 'desk-inactive' : d.permanentUserId ? 'desk-permanent' : 'desk-free'}`}
                  style={{ left: `${d.x}%`, top: `${d.y}%`, width: `${d.width}%`, height: `${d.height}%` }}
                  onPointerDown={(e) => onPointerDown(e, d, 'move')}
                  title={d.name}
                >
                  <span className="desk-name">{d.name}</span>
                  <span className="resize-handle" onPointerDown={(e) => onPointerDown(e, d, 'resize')} aria-hidden="true" />
                </div>
              ))}
            </PlanCanvas>
          </div>
          <p className="muted small">
            Pulte ziehen zum Verschieben, Ecke unten rechts zum Vergrössern. Pfeiltasten verschieben fein (mit Shift grob), Entf löscht.
            {!floor.hasPlan && ' Lade einen Grundriss (PNG/JPG) hoch – PDFs bitte vorher als Bild exportieren.'}
          </p>
        </div>

        <aside className="card editor-panel">
          {sel ? (
            <div className="stack">
              <h2>Pult bearbeiten</h2>
              <label className="field">
                <span>Name</span>
                <input value={sel.name} maxLength={40} onChange={(e) => update(sel.key, { name: e.target.value })} />
              </label>
              <label className="field">
                <span>Beschreibung / Ausstattung</span>
                <input value={sel.description ?? ''} placeholder="z. B. 2 Monitore, Stehpult" onChange={(e) => update(sel.key, { description: e.target.value || null })} />
              </label>
              <label className="field">
                <span>Fest vergeben an</span>
                <select value={sel.permanentUserId ?? ''} onChange={(e) => update(sel.key, { permanentUserId: e.target.value || null })}>
                  <option value="">– nicht fest vergeben (reservierbar) –</option>
                  {activeUsers.map((u) => (
                    <option key={u.id} value={u.id}>
                      {u.name} ({u.email})
                    </option>
                  ))}
                </select>
              </label>
              <label className="check">
                <input type="checkbox" checked={sel.isActive} onChange={(e) => update(sel.key, { isActive: e.target.checked })} />
                Verfügbar (aktiv)
              </label>
              <div className="dims muted small">
                Position {sel.x.toFixed(1)} / {sel.y.toFixed(1)} % · Grösse {sel.width.toFixed(1)} × {sel.height.toFixed(1)} %
              </div>
              <button
                className="btn btn-sm btn-ghost danger"
                onClick={() => {
                  setDesks((ds) => ds.filter((d) => d.key !== sel.key))
                  setSelected(null)
                  setDirty(true)
                }}
              >
                Pult entfernen
              </button>
            </div>
          ) : (
            <div className="stack">
              <h2>Pulte ({desks.length})</h2>
              <p className="muted small">Pult im Plan oder in der Liste auswählen, um es zu bearbeiten.</p>
              <ul className="mini-list">
                {desks
                  .slice()
                  .sort((a, b) => a.name.localeCompare(b.name, 'de', { numeric: true }))
                  .map((d) => (
                    <li key={d.key}>
                      <button onClick={() => setSelected(d.key)}>
                        <strong>{d.name}</strong>
                        <span className="muted small">
                          {!d.isActive ? 'inaktiv' : d.permanentUserId ? `fest: ${userName(d.permanentUserId) ?? '?'}` : 'reservierbar'}
                        </span>
                      </button>
                    </li>
                  ))}
              </ul>
            </div>
          )}
        </aside>
      </div>

      <ConfirmModal
        open={!!confirm}
        title="Reservationen betroffen"
        message={<p>{confirm}</p>}
        confirmLabel="Speichern und stornieren"
        danger
        busy={save.isPending}
        onConfirm={() => save.mutate(true)}
        onCancel={() => setConfirm(null)}
      />
    </div>
  )
}
