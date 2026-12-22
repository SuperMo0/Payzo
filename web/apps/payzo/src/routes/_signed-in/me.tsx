import { createFileRoute } from "@tanstack/react-router"
import { InstallEntry } from "@/features/install/install-offer"
import { MeScreen } from "@/features/me/me-screen"
import { UpdateOffer } from "@/shared/releases/update-offer"

export const Route = createFileRoute("/_signed-in/me")({ component: Me })

function Me() {
  return (
    <MeScreen>
      <InstallEntry />
      <UpdateOffer />
    </MeScreen>
  )
}
