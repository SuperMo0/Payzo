import { noop } from "@tanstack/react-query"
import { createFileRoute } from "@tanstack/react-router"
import { ChooseBankScreen } from "@/features/banks/choose-bank-screen"

export const Route = createFileRoute("/_signed-in/link")({
  // Asks for the banks while the screen's own code is still downloading. The screen shows any error.
  loader: ({ context }) => {
    import("@/shared/api/generated/banks")
      .then(({ getGetBanksQueryOptions }) =>
        context.queryClient.query(getGetBanksQueryOptions()),
      )
      .catch(noop)
  },
  component: ChooseBankScreen,
})
