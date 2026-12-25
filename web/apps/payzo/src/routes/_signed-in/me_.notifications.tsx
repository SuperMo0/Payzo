import { createFileRoute } from "@tanstack/react-router"
import { InstallEntry } from "@/features/install/install-offer"
import { NotificationsScreen } from "@/features/notifications/notifications-screen"

export const Route = createFileRoute("/_signed-in/me_/notifications")({
  component: Notifications,
})

function Notifications() {
  return <NotificationsScreen howToAdd={<InstallEntry />} />
}
