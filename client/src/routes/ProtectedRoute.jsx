import { Navigate } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'

export default function ProtectedRoute({ children }) {
  const { user, loading } = useAuth()

  // Without this check the page flashes the sign-in screen on every refresh,
  // because the token has not been verified yet.
  if (loading) return <p className="muted">Checking your session...</p>

  return user ? children : <Navigate to="/signin" replace />
}
