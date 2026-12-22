import { createFileRoute } from "@tanstack/react-router"
import { CodeScreen } from "@/features/sign-in/code-screen"
import { requireStep } from "@/features/sign-in/steps"

export const Route = createFileRoute("/sign-in/code")({
  beforeLoad: (match) => requireStep("code", match),
  component: CodeScreen,
})
