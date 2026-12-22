import { createFileRoute } from "@tanstack/react-router"
import { TooYoungScreen } from "@/features/sign-in/too-young-screen"

export const Route = createFileRoute("/_visitor/sign-in/too-young")({
  beforeLoad: async (match) => {
    const { requireStep } = await import("@/features/sign-in/steps")
    await requireStep("choosePin", match)
  },
  component: TooYoungScreen,
})
