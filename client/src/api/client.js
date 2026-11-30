// One place that knows how to talk to the API. Every call goes through here, so
// the base URL, the token header and error handling are written once.

const BASE_URL = import.meta.env.VITE_API_BASE_URL ?? 'http://localhost:5080'

export class ApiError extends Error {
  constructor(status, code, message) {
    super(message)
    this.status = status
    this.code = code
  }
}

async function request(path, { method = 'GET', body, token } = {}) {
  const headers = {}
  if (body !== undefined) headers['Content-Type'] = 'application/json'
  if (token) headers['Authorization'] = `Bearer ${token}`

  let response
  try {
    response = await fetch(`${BASE_URL}${path}`, {
      method,
      headers,
      body: body === undefined ? undefined : JSON.stringify(body),
    })
  } catch {
    // fetch only rejects when the request never reached the server: the API is
    // not running, or the browser blocked it before it left. A 401 is a
    // successful round trip and lands below, not here.
    throw new ApiError(0, 'NETWORK', 'Could not reach the API. Is it running on ' + BASE_URL + '?')
  }

  if (response.status === 204) return null

  const text = await response.text()
  const payload = text ? JSON.parse(text) : null

  if (!response.ok) {
    throw new ApiError(
      response.status,
      payload?.code ?? 'UNKNOWN',
      payload?.message ?? `Request failed with ${response.status}.`
    )
  }

  return payload
}

export const api = {
  signUp: (email, password) =>
    request('/api/auth/signup', { method: 'POST', body: { email, password } }),

  signIn: (email, password) =>
    request('/api/auth/signin', { method: 'POST', body: { email, password } }),

  signOut: (token) =>
    request('/api/auth/logout', { method: 'POST', token }),

  me: (token) => request('/api/auth/me', { token }),
}
