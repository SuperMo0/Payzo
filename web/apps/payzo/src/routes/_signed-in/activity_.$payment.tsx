import { createFileRoute } from "@tanstack/react-router"
import { PaymentScreen } from "@/features/payments/payment-screen"

export const Route = createFileRoute("/_signed-in/activity_/$payment")({
  component: Payment,
  staticData: { hasNoBar: true },
})

function Payment() {
  const { payment } = Route.useParams()
  return <PaymentScreen key={payment} id={payment} />
}
