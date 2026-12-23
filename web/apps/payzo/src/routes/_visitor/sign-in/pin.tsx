import { createFileRoute } from "@tanstack/react-router"
import { PinScreen } from "@/features/sign-in/pin-screen"

export const Route = createFileRoute("/_visitor/sign-in/pin")({
  beforeLoad: async (match) => {
    const { requireStep } = await import("@/features/sign-in/steps")
    await requireStep("verifyPin", match)
  },
  component: PinScreen,
})
