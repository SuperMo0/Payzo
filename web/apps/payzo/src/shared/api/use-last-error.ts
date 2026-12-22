import { useState } from "react"

/**
 * The error from the last try, kept while the next one runs. TanStack Query forgets it as soon as a
 * retry starts, which would make the error screen, and the keyboard focus on its button, jump away.
 */
export function useLastError(query: { error: Error | null; data: unknown }) {
  const [lastError, setLastError] = useState(query.error)
  if (query.error && query.error !== lastError) setLastError(query.error)
  return query.data === undefined ? lastError : null
}
