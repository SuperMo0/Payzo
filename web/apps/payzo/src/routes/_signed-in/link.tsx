import { noop } from "@tanstack/react-query"
import { createFileRoute } from "@tanstack/react-router"
import { ChooseBankScreen } from "@/features/banks/choose-bank-screen"
import { getGetBanksQueryOptions } from "@/shared/api/generated/banks"

export const Route = createFileRoute("/_signed-in/link")({
  loader: ({ context }) => {
    context.queryClient.query(getGetBanksQueryOptions()).catch(noop)
  },
  component: ChooseBankScreen,
})
