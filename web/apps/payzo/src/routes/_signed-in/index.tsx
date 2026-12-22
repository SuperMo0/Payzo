import { noop } from "@tanstack/react-query"
import { createFileRoute } from "@tanstack/react-router"
import { MyAccounts } from "@/features/banks/my-accounts"
import { InstallOffer } from "@/features/install/install-offer"
import { WelcomeScreen } from "@/features/welcome/welcome-screen"
import { getGetLinkedAccountsQueryOptions } from "@/shared/api/generated/linked-accounts"
import { getGetWelcomeQueryOptions } from "@/shared/api/generated/welcome"
import { UpdateOffer } from "@/shared/releases/update-offer"

export const Route = createFileRoute("/_signed-in/")({
  // Asks for the data while the screen's own code is still downloading. The screen shows any error.
  loader: ({ context }) => {
    context.queryClient.query(getGetWelcomeQueryOptions()).catch(noop)
    context.queryClient.query(getGetLinkedAccountsQueryOptions()).catch(noop)
  },
  component: Home,
})

function Home() {
  return (
    <WelcomeScreen accounts={<MyAccounts />}>
      <InstallOffer />
      <UpdateOffer />
    </WelcomeScreen>
  )
}
