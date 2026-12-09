import { useEffect, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import QRCode from 'qrcode'
import { api } from '../../lib/api'
import { useApp } from '../../lib/app'
import { Spinner } from '../../components/Ui'

export function AdminQrPage() {
  const { config } = useApp()
  const url = useQuery({ queryKey: ['checkin-url'], queryFn: () => api.get<{ url: string }>('/api/admin/checkin-url') })
  const [svg, setSvg] = useState<string>('')

  useEffect(() => {
    if (!url.data) return
    QRCode.toString(url.data.url, { type: 'svg', errorCorrectionLevel: 'M', margin: 1, color: { dark: '#23314c', light: '#ffffff' } }).then(setSvg)
  }, [url.data])

  if (url.isLoading || !svg) return <Spinner />

  return (
    <div className="stack">
      <p className="muted small no-print">
        Diesen Aushang beim Eingang aufhängen. Personen ohne Schlüssel scannen ihn beim Betreten des Büros. Die Adresse kommt aus der
        Einstellung <code>Office:PublicBaseUrl</code> (sonst aus der aktuellen Adresse).
      </p>
      <div className="no-print">
        <button className="btn btn-primary" onClick={() => window.print()}>
          Aushang drucken
        </button>
      </div>
      <div className="poster card">
        <div className="poster-brand">{config.officeName}</div>
        <h2>Willkommen! Bitte hier anmelden.</h2>
        <p>Alle Personen ohne Büroschlüssel melden sich beim Betreten des Büros an – auch ohne Reservation.</p>
        <div className="poster-qr" dangerouslySetInnerHTML={{ __html: svg }} />
        <p className="poster-url">{url.data!.url}</p>
        <p className="muted">QR-Code mit der Handy-Kamera scannen → anmelden → Erklärung bestätigen. Beim Gehen bitte auschecken.</p>
      </div>
    </div>
  )
}
