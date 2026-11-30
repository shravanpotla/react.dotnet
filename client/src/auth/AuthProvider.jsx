import { createContext, useCallback, useContext, useEffect, useMemo, useState } from 'react'
import { api } from '../api/client'

const STORAGE_KEY = 'auth.session'

const AuthContext = createContext(null)

export function AuthProvider({ children }) {
  const [session, setSession] = useState(null)
  const [loading, setLoading] = useState(true)

  // On a page refresh the React state is gone but the token is not. Read it
  // back, then ask the API whether it is still good: the session may have been
  // revoked by a logout in another tab.
  useEffect(() => {
    const stored = localStorage.getItem(STORAGE_KEY)
    if (!stored) {
      setLoading(false)
      return
    }

    const parsed = JSON.parse(stored)
    api
      .me(parsed.token)
      .then((user) => setSession({ token: parsed.token, user }))
      .catch(() => localStorage.removeItem(STORAGE_KEY))
      .finally(() => setLoading(false))
  }, [])

  const persist = useCallback((result) => {
    const next = { token: result.token, user: result.user }
    localStorage.setItem(STORAGE_KEY, JSON.stringify(next))
    setSession(next)
    return next
  }, [])

  const signUp = useCallback(
    async (email, password) => persist(await api.signUp(email, password)),
    [persist]
  )

  const signIn = useCallback(
    async (email, password) => persist(await api.signIn(email, password)),
    [persist]
  )

  const signOut = useCallback(async () => {
    try {
      if (session?.token) await api.signOut(session.token)
    } finally {
      // Clear locally whatever the server said. If the call failed, the user
      // still expects to be signed out on this machine.
      localStorage.removeItem(STORAGE_KEY)
      setSession(null)
    }
  }, [session])

  const value = useMemo(
    () => ({ user: session?.user ?? null, token: session?.token ?? null, loading, signUp, signIn, signOut }),
    [session, loading, signUp, signIn, signOut]
  )

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

export function useAuth() {
  const context = useContext(AuthContext)
  if (!context) throw new Error('useAuth must be used inside an AuthProvider.')
  return context
}
