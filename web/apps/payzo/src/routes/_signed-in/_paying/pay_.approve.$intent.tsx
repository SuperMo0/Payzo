import { createFileRoute } from "@tanstack/react-router"
import { ApproveScreen } from "@/features/payments/approve-screen"

export const Route = createFileRoute(
  "/_signed-in/_paying/pay_/approve/$intent",
)({ component: Approve })

function Approve() {
  const { intent } = Route.useParams()
  return <ApproveScreen key={intent} intent={intent} /> // each one begins from the start
}
