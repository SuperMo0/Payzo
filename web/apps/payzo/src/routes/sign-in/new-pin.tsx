import { createFileRoute, redirect } from "@tanstack/react-router"
import { NewPinScreen } from "@/features/sign-in/new-pin-screen"
import { requireStep } from "@/features/sign-in/steps"

export const Route = createFileRoute("/sign-in/new-pin")({
  beforeLoad: async (match) => {
    await requireStep("choosePin", match)
    if (!match.location.state.isAdult) throw redirect({ to: "/sign-in/age" })
  },
  component: NewPinScreen,
})
