import { createFileRoute } from "@tanstack/react-router"
import { AgeScreen } from "@/features/sign-in/age-screen"
import { requireStep } from "@/features/sign-in/steps"

export const Route = createFileRoute("/sign-in/age")({
  beforeLoad: (match) => requireStep("choosePin", match),
  component: AgeScreen,
})
