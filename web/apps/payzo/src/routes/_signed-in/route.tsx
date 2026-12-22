import { createFileRoute, redirect } from "@tanstack/react-router"
import { whoIsSignedIn } from "@/shared/api/session"
import { CheckingSession, SessionError } from "@/shared/session-screens"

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
  pendingComponent: CheckingSession,
  pendingMs: 0,
  pendingMinMs: 0,
  errorComponent: SessionError,
})
