import { createFileRoute } from "@tanstack/react-router"
import { ChangePinScreen } from "@/features/me/change-pin-screen"

export const Route = createFileRoute("/_signed-in/me_/pin")({
  component: ChangePinScreen,
})
