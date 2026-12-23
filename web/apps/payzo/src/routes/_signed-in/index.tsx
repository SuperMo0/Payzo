import { noop } from "@tanstack/react-query"
import { createFileRoute } from "@tanstack/react-router"
import { MyAccounts } from "@/features/banks/my-accounts"
import { HomeScreen } from "@/features/home/home-screen"
import { InstallOffer } from "@/features/install/install-offer"
import { RecentPayments } from "@/features/payments/recent-payments"
import { SendAndReceive } from "@/features/payments/send-and-receive"
import { getGetLinkedAccountsQueryOptions } from "@/shared/api/generated/linked-accounts"
import { getGetMeQueryOptions } from "@/shared/api/generated/me"
import { getGetWelcomeQueryOptions } from "@/shared/api/generated/welcome"
import { UpdateOffer } from "@/shared/releases/update-offer"

export const Route = createFileRoute("/_signed-in/")({
  // Asks for the data while the screen's own code is still downloading. The screen shows any error.
  loader: ({ context }) => {
    context.queryClient.query(getGetWelcomeQueryOptions()).catch(noop)
    context.queryClient.query(getGetLinkedAccountsQueryOptions()).catch(noop)
    context.queryClient.query(getGetMeQueryOptions()).catch(noop)
  },
  component: Home,
})

function Home() {
  return (
    <HomeScreen>
      <MyAccounts actions={<SendAndReceive />}>
        <RecentPayments />
      </MyAccounts>
      <InstallOffer />
      <UpdateOffer />
    </HomeScreen>
  )
}
