import { createFileRoute } from "@tanstack/react-router"
import { AccountScreen } from "@/features/banks/account-screen"

export const Route = createFileRoute("/_signed-in/me_/account/$id")({
  component: Account,
})

function Account() {
  const { id } = Route.useParams()
  return <AccountScreen key={id} id={id} /> // each account begins from the start
}
