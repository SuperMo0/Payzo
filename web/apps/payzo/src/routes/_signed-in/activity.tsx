import { createFileRoute } from "@tanstack/react-router"
import { ActivityScreen } from "@/features/payments/activity-screen"

export const Route = createFileRoute("/_signed-in/activity")({
  component: ActivityScreen,
})
