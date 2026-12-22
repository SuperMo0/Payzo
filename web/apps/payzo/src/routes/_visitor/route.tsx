import { createFileRoute, redirect } from "@tanstack/react-router"
import { VisitorLayout } from "@/features/sign-in/visitor-layout"
import { whoIsSignedIn } from "@/shared/api/session"
import { CheckingSession, SessionError } from "@/shared/session-screens"

/** The first screen and the sign-in. Whoever is signed in has no use for them. */
export const Route = createFileRoute("/_visitor")({
  beforeLoad: async () => {
    if ((await whoIsSignedIn()) === "customer")
      throw redirect({ to: "/", replace: true })
  },
  component: VisitorLayout,
  pendingComponent: CheckingSession,
  pendingMs: 0,
  pendingMinMs: 0,
  errorComponent: SessionError,
})
