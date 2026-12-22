import { createFileRoute } from "@tanstack/react-router"
import { InstallEntry } from "@/features/install/install-offer"
import { MeScreen } from "@/features/me/me-screen"

export const Route = createFileRoute("/me")({ component: Me })

function Me() {
  return (
    <MeScreen>
      <InstallEntry />
    </MeScreen>
  )
}
