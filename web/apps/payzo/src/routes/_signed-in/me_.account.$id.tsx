import { createFileRoute } from "@tanstack/react-router"
import { AccountScreen } from "@/features/banks/account-screen"

export const Route = createFileRoute("/_signed-in/me_/account/$id")({
  component: Account,
})

function Account() {
  return <AccountScreen id={Route.useParams().id} />
}
