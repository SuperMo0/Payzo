import { createFileRoute, redirect } from "@tanstack/react-router"
import { NewPinScreen } from "@/features/sign-in/new-pin-screen"

export const Route = createFileRoute("/_visitor/sign-in/new-pin")({
  beforeLoad: async (match) => {
    const { requireStep } = await import("@/features/sign-in/steps")
    await requireStep("choosePin", match)
    if (!match.location.state.isAdult) throw redirect({ to: "/sign-in/age" })
  },
  component: NewPinScreen,
})
