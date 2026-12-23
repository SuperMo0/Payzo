import { createFileRoute } from "@tanstack/react-router"
import { CodeScreen } from "@/features/sign-in/code-screen"

export const Route = createFileRoute("/_visitor/sign-in/code")({
  beforeLoad: async (match) => {
    const { requireStep } = await import("@/features/sign-in/steps")
    await requireStep("code", match)
  },
  component: CodeScreen,
})
