import { useState } from 'react'
import { useNavigate } from 'react-router-dom'
import { useAuth } from '../auth/AuthProvider'

export default function Dashboard() {
  const { user, token, signOut } = useAuth()
  const navigate = useNavigate()
  const [busy, setBusy] = useState(false)

  async function handleSignOut() {
    setBusy(true)
    await signOut()
    navigate('/signin', { replace: true })
  }

  return (
    <div className="card">
      <h1>You are signed in</h1>
      <p className="muted">{user.email}</p>

      <h2>Your token</h2>
      <p className="hint">
        Paste this into jwt.io and look at the payload. Everything in it is
        readable by anyone holding the token, which is why a password is never
        put inside one.
      </p>
      <textarea readOnly rows={5} value={token} />

      <button type="button" onClick={handleSignOut} disabled={busy}>
        {busy ? 'Signing out...' : 'Sign out'}
      </button>
    </div>
  )
}
