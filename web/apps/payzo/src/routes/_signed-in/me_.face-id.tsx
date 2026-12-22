import { createFileRoute } from "@tanstack/react-router"
import { FaceIdScreen } from "@/features/me/face-id-screen"

export const Route = createFileRoute("/_signed-in/me_/face-id")({
  component: FaceIdScreen,
})
