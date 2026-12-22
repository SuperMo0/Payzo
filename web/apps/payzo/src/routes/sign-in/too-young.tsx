import { createFileRoute } from "@tanstack/react-router"
import { requireStep } from "@/features/sign-in/steps"
import { TooYoungScreen } from "@/features/sign-in/too-young-screen"

export const Route = createFileRoute("/sign-in/too-young")({
  beforeLoad: (match) => requireStep("choosePin", match),
  component: TooYoungScreen,
})
