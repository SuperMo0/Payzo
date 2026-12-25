import { createFileRoute, Outlet, redirect } from "@tanstack/react-router"
import { UnlockFirst } from "@/features/lock/unlock-first"
import { useLock, whoIsSignedIn } from "@/shared/api/session"
import { CheckingSession, SessionError } from "@/shared/session-screens"
import { recordError } from "@/shared/telemetry/record-error"

/** Every screen for customers goes into this folder. Without one signed in, the sign-in takes its place. */
export const Route = createFileRoute("/_signed-in")({
  beforeLoad: async ({ context }) => {
    const who = await whoIsSignedIn()
    if (who === "customer") return
    if (who === "ended") {
      // Every phone whose session the server has ended comes through here, however it hears of that.
      void import("@/shared/notifications/subscription")
        .then((phone) => phone.forgetWhoWasHere())
        .catch(recordError)
      throw redirect({ to: "/sign-in", state: { notice: "signedOut" } })
    }
    const { currentStep, STEPS } = await import("@/features/sign-in/steps")
    const step = await currentStep(context.queryClient)
    // Whoever is in the middle of signing in goes on there.
    throw redirect({ to: step === "phone" ? "/welcome" : STEPS[step] })
  },
  component: SignedIn,
  pendingComponent: CheckingSession,
  pendingMs: 0,
  pendingMinMs: 0,
  errorComponent: SessionError,
})

function SignedIn() {
  const person = useLock(({ person }) => person)
  return (
    <UnlockFirst>
      <Outlet key={person} />
    </UnlockFirst>
  )
}
