import { createFileRoute, Outlet } from "@tanstack/react-router"
import { PayingSteps } from "@/features/payments/paying-steps"

/** The steps of a payment, one after the other. The bar isn't there: whoever pays does nothing else. */
export const Route = createFileRoute("/_signed-in/_paying")({
  component: Paying,
  staticData: { hasNoBar: true },
})

function Paying() {
  return (
    <PayingSteps>
      <Outlet />
    </PayingSteps>
  )
}
