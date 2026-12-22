import { createFileRoute } from "@tanstack/react-router"
import { AgeScreen } from "@/features/sign-in/age-screen"

export const Route = createFileRoute("/_visitor/sign-in/age")({
  beforeLoad: async (match) => {
    const { requireStep } = await import("@/features/sign-in/steps")
    await requireStep("choosePin", match)
  },
  component: AgeScreen,
})
