export class ApiError extends Error {
  status: number
  data: unknown
  constructor(status: number, message: string, data?: unknown) {
    super(message)
    this.status = status
    this.data = data
  }
}

async function request<T>(method: string, url: string, body?: unknown): Promise<T> {
  const headers: Record<string, string> = { Accept: 'application/json' }
  let payload: BodyInit | undefined
  if (method !== 'GET') headers['X-CSRF'] = '1'
  if (body instanceof FormData) {
    payload = body
  } else if (body !== undefined) {
    headers['Content-Type'] = 'application/json'
    payload = JSON.stringify(body)
  }
  const res = await fetch(url, { method, headers, body: payload, credentials: 'same-origin' })
  if (res.status === 401 && !url.startsWith('/api/me') && !url.startsWith('/api/auth')) {
    const here = window.location.pathname + window.location.search
    window.location.assign(`/login?returnUrl=${encodeURIComponent(here)}`)
    throw new ApiError(401, 'Nicht angemeldet.')
  }
  const text = await res.text()
  const data = text ? safeJson(text) : undefined
  if (!res.ok) {
    const serverError = data && typeof data === 'object' ? (data as { error?: unknown }).error : undefined
    const message =
      typeof serverError === 'string' && serverError
        ? serverError
        : res.status === 403 ? 'Keine Berechtigung.' : res.status === 404 ? 'Nicht gefunden.' : `Fehler ${res.status}`
    throw new ApiError(res.status, message, data)
  }
  return data as T
}

function safeJson(text: string): unknown {
  try {
    return JSON.parse(text)
  } catch {
    return text
  }
}

export const api = {
  get: <T>(url: string) => request<T>('GET', url),
  post: <T>(url: string, body?: unknown) => request<T>('POST', url, body ?? {}),
  put: <T>(url: string, body?: unknown) => request<T>('PUT', url, body ?? {}),
  del: <T>(url: string) => request<T>('DELETE', url),
}

export function errorMessage(e: unknown): string {
  if (e instanceof ApiError) return e.message
  if (e instanceof TypeError) return 'Keine Verbindung zum Server. Bitte später erneut versuchen.'
  return e instanceof Error ? e.message : 'Unbekannter Fehler'
}
