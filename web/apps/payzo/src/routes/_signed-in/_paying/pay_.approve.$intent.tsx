import { createFileRoute } from "@tanstack/react-router"
import { ApproveScreen } from "@/features/payments/approve-screen"

export const Route = createFileRoute(
  "/_signed-in/_paying/pay_/approve/$intent",
)({
  component: Approve,
  // `_paying.tsx` has the page for them. It is there before this one, also when the code of this one doesn't arrive.
  errorComponent: undefined,
})

function Approve() {
  const { intent } = Route.useParams()
  return <ApproveScreen key={intent} intent={intent} /> // each one begins from the start
}
