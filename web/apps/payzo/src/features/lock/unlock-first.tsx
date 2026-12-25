import { lazy, type ReactNode, Suspense, useEffect } from "react"
import { useLock } from "@/shared/api/session"
import { CheckingSession } from "@/shared/session-screens"

const loadLockScreen = () => import("./lock-screen")
const LazyLockScreen = lazy(async () => ({
  default: (await loadLockScreen()).LockScreen,
}))

/**
 * While the app is locked, the lock screen takes the place of the screen, and nothing of it stays in the
 * page. The address stays, so the person comes back to where they were.
 */
export function UnlockFirst({ children }: { children: ReactNode }) {
  const locked = useLock(({ locked }) => locked)
  useEffect(() => {
    // Ready before it is needed. If it doesn't arrive, it is asked for again then.
    loadLockScreen().catch(() => undefined)
  }, [])
  if (!locked || window.location.pathname.startsWith("/activity/"))
    return children
  return (
    <Suspense fallback={<CheckingSession />}>
      <LazyLockScreen />
    </Suspense>
  )
}
