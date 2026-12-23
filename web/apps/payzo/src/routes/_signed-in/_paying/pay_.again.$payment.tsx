import { noop } from "@tanstack/react-query"
import { createFileRoute } from "@tanstack/react-router"
import { NeedsBank } from "@/features/banks/needs-bank"
import { PayAgainScreen } from "@/features/payments/amount-screen"
import { MayPay } from "@/features/payments/may-pay"
import { getGetPaymentQueryOptions } from "@/shared/api/generated/payments"

export const Route = createFileRoute("/_signed-in/_paying/pay_/again/$payment")(
  {
    // Asks for the name while the screen's own code is still downloading. The screen shows any error.
    loader: ({ context, params }) => {
      context.queryClient
        .query(getGetPaymentQueryOptions(params.payment))
        .catch(noop)
    },
    component: PayAgain,
  },
)

function PayAgain() {
  const { payment } = Route.useParams()
  return (
    <NeedsBank>
      <MayPay>
        <PayAgainScreen key={payment} payment={payment} />
      </MayPay>
    </NeedsBank>
  )
}
