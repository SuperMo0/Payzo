import { createFileRoute } from "@tanstack/react-router"
import { NotFoundScreen } from "@/shared/not-found-screen"

/** Any address that no other route has. */
export const Route = createFileRoute("/_signed-in/$")({
  component: NotFoundScreen,
})
