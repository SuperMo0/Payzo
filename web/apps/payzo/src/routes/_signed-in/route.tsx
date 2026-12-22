import { createFileRoute, Outlet, redirect } from "@tanstack/react-router"
import { lazy, Suspense, useEffect } from "react"
import { useLock, whoIsSignedIn } from "@/shared/api/session"
import { CheckingSession, SessionError } from "@/shared/session-screens"

const loadLockScreen = () => import("@/features/lock/lock-screen")
const LazyLockScreen = lazy(async () => ({
  default: (await loadLockScreen()).LockScreen,
}))

/** Every screen for customers goes into this folder. Without one signed in, the sign-in takes its place. */
export const Route = createFileRoute("/_signed-in")({
  beforeLoad: async ({ context }) => {
    const who = await whoIsSignedIn()
    if (who === "customer") return
    if (who === "ended")
      throw redirect({ to: "/sign-in", state: { notice: "signedOut" } })
    const { currentStep, STEPS } = await import("@/features/sign-in/steps")
    const step = await currentStep(context.queryClient)
    throw redirect({ to: STEPS[step] })
  },
  component: SignedIn,
  pendingComponent: CheckingSession,
  pendingMs: 0,
  pendingMinMs: 0,
  errorComponent: SessionError,
})

/**
 * While the app is locked, the lock screen takes the place of the screen, and nothing of it stays in the
 * page. The address stays, so the person comes back to where they were.
 */
function SignedIn() {
  const locked = useLock(({ locked }) => locked)
  useEffect(() => {
    // Ready before it is needed. If it doesn't arrive, it is asked for again then.
    loadLockScreen().catch(() => undefined)
  }, [])
  if (!locked) return <Outlet />
  return (
    <Suspense fallback={<CheckingSession />}>
      <LazyLockScreen />
    </Suspense>
  )
}
