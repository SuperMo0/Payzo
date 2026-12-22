import { createFileRoute } from "@tanstack/react-router"
import { PinScreen } from "@/features/sign-in/pin-screen"
import { requireStep } from "@/features/sign-in/steps"

export const Route = createFileRoute("/sign-in/pin")({
  beforeLoad: (match) => requireStep("verifyPin", match),
  component: PinScreen,
})
