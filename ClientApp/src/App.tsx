import type { ReactNode } from 'react'
import { Navigate, Route, Routes, useLocation } from 'react-router-dom'
import { AppProvider, useApp } from './lib/app'
import { Layout } from './components/Layout'
import { LoginPage } from './pages/LoginPage'
import { PlanPage } from './pages/PlanPage'
import { BookPage } from './pages/BookPage'
import { MyBookingsPage } from './pages/MyBookingsPage'
import { CheckInPage } from './pages/CheckInPage'
import { AdminLayout } from './pages/admin/AdminLayout'
import { AdminFloorsPage } from './pages/admin/AdminFloorsPage'
import { AdminUsersPage } from './pages/admin/AdminUsersPage'
import { AdminTextsPage } from './pages/admin/AdminTextsPage'
import { AdminPresencePage } from './pages/admin/AdminPresencePage'
import { AdminQrPage } from './pages/admin/AdminQrPage'

function RequireLogin({ children }: { children: ReactNode }) {
  const { me } = useApp()
  const location = useLocation()
  if (!me) return <Navigate to={`/login?returnUrl=${encodeURIComponent(location.pathname + location.search)}`} replace />
  return <>{children}</>
}

function RequireAdmin({ children }: { children: ReactNode }) {
  const { me } = useApp()
  if (!me?.isAdmin) return <Navigate to="/" replace />
  return <>{children}</>
}

export function App() {
  return (
    <AppProvider>
      {(state) =>
        state === 'loading' ? (
          <div className="splash" aria-busy="true">
            <div className="spinner" />
          </div>
        ) : state === 'error' ? (
          <div className="splash">
            <p>Die App konnte nicht geladen werden. Bitte prüfe die Verbindung.</p>
            <button className="btn" onClick={() => window.location.reload()}>
              Erneut versuchen
            </button>
          </div>
        ) : (
          <Routes>
            <Route path="/login" element={<LoginPage />} />
            <Route
              element={
                <RequireLogin>
                  <Layout />
                </RequireLogin>
              }
            >
              <Route index element={<PlanPage />} />
              <Route path="buchen/:deskId" element={<BookPage />} />
              <Route path="meine" element={<MyBookingsPage />} />
              <Route path="checkin" element={<CheckInPage />} />
              <Route
                path="admin"
                element={
                  <RequireAdmin>
                    <AdminLayout />
                  </RequireAdmin>
                }
              >
                <Route index element={<Navigate to="plan" replace />} />
                <Route path="plan" element={<AdminFloorsPage />} />
                <Route path="benutzer" element={<AdminUsersPage />} />
                <Route path="texte" element={<AdminTextsPage />} />
                <Route path="anwesenheit" element={<AdminPresencePage />} />
                <Route path="qr" element={<AdminQrPage />} />
              </Route>
              <Route path="*" element={<Navigate to="/" replace />} />
            </Route>
          </Routes>
        )
      }
    </AppProvider>
  )
}
