import { createFileRoute, redirect } from "@tanstack/react-router"
import { SignInLayout } from "@/features/sign-in/sign-in-layout"
import { whoIsSignedIn } from "@/shared/api/session"
import { CheckingSession, SessionError } from "@/shared/session-screens"

export const Route = createFileRoute("/sign-in")({
  beforeLoad: async () => {
    if ((await whoIsSignedIn()) === "customer")
      throw redirect({ to: "/", replace: true })
  },
  component: SignInLayout,
  pendingComponent: CheckingSession,
  pendingMs: 0,
  pendingMinMs: 0,
  errorComponent: SessionError,
})
