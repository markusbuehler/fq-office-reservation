import { useEffect, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { api, errorMessage } from '../../lib/api'
import type { TextDoc } from '../../lib/types'
import { FormattedText } from '../../lib/text'
import { Alert, Spinner } from '../../components/Ui'

const META: Record<string, { title: string; help: string }> = {
  'checkin-declaration': {
    title: 'Check-in-Erklärung',
    help: 'Wird beim Check-in angezeigt und muss akzeptiert werden. Jede Änderung erzeugt eine neue Version; gespeichert wird, welche Version akzeptiert wurde.',
  },
  'house-rules': {
    title: 'Verhaltensregeln',
    help: 'Werden in jeder Bestätigungs-E-Mail (Reservation und Check-in) mitgeschickt.',
  },
}

export function AdminTextsPage() {
  const texts = useQuery({ queryKey: ['admin-texts'], queryFn: () => api.get<TextDoc[]>('/api/admin/texts') })
  if (texts.isLoading) return <Spinner />
  if (texts.isError) return <Alert kind="error">{errorMessage(texts.error)}</Alert>
  return (
    <div className="stack">
      <p className="muted small">
        Formatierung: Leerzeile = neuer Absatz, Zeilen mit «- » = Aufzählung, <code>**fett**</code>.
      </p>
      <div className="texts-grid">
        {texts.data!.map((t) => (
          <TextEditor key={t.key} doc={t} />
        ))}
      </div>
    </div>
  )
}

function TextEditor({ doc }: { doc: TextDoc }) {
  const qc = useQueryClient()
  const [content, setContent] = useState(doc.content)
  const [saved, setSaved] = useState(false)
  useEffect(() => setContent(doc.content), [doc.content])
  const save = useMutation({
    mutationFn: () => api.put<TextDoc>(`/api/admin/texts/${doc.key}`, { content }),
    onSuccess: () => {
      setSaved(true)
      setTimeout(() => setSaved(false), 2500)
      qc.invalidateQueries({ queryKey: ['admin-texts'] })
    },
  })
  const meta = META[doc.key] ?? { title: doc.key, help: '' }
  return (
    <section className="card stack">
      <div className="text-head">
        <h2>{meta.title}</h2>
        <span className="badge badge-soft">{doc.version === 0 ? 'Vorlage' : `Version ${doc.version}`}</span>
      </div>
      <p className="muted small">{meta.help}</p>
      <textarea rows={12} value={content} onChange={(e) => setContent(e.target.value)} aria-label={meta.title} />
      <details>
        <summary>Vorschau</summary>
        <div className="declaration">
          <FormattedText text={content} />
        </div>
      </details>
      {save.isError && <Alert kind="error">{errorMessage(save.error)}</Alert>}
      {saved && <Alert kind="success">Gespeichert.</Alert>}
      <div>
        <button className="btn btn-primary" onClick={() => save.mutate()} disabled={save.isPending || content === doc.content}>
          Speichern
        </button>
      </div>
    </section>
  )
}
