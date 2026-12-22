import { noop } from "@tanstack/react-query"
import { createFileRoute } from "@tanstack/react-router"
import { WelcomeScreen } from "@/features/welcome/welcome-screen"
import { getGetWelcomeQueryOptions } from "@/shared/api/generated/payzo"

export const Route = createFileRoute("/_signed-in/")({
  // Asks for the data while the screen's own code is still downloading. The screen shows any error.
  loader: ({ context }) => {
    context.queryClient.query(getGetWelcomeQueryOptions()).catch(noop)
  },
  component: WelcomeScreen,
})
