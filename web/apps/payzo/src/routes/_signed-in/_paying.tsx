import {
  CatchBoundary,
  createFileRoute,
  Outlet,
  useChildMatches,
} from "@tanstack/react-router"
import { ApproveProblem } from "@/features/payments/approve-problem"
import { PayingSteps } from "@/features/payments/paying-steps"

/** The steps of a payment, one after the other. The bar isn't there: whoever pays does nothing else. */
export const Route = createFileRoute("/_signed-in/_paying")({
  component: Paying,
})

function Paying() {
  // The step that is really there. The address changes before that, and the error of the old step would come back.
  const step = useChildMatches({ select: ([child]) => child?.id ?? "" })
  return (
    <PayingSteps>
      {/* Only for the page of an approval, which leaves its errors to this one. Every other step has the usual page for them. */}
      <CatchBoundary getResetKey={() => step} errorComponent={ApproveProblem}>
        <Outlet />
      </CatchBoundary>
    </PayingSteps>
  )
}
