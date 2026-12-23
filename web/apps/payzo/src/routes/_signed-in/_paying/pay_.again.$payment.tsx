import { noop } from "@tanstack/react-query"
import { createFileRoute } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"
import { NeedsBank } from "@/features/banks/needs-bank"
import { PayAgainScreen } from "@/features/payments/amount-screen"
import { MayPay } from "@/features/payments/may-pay"

export const Route = createFileRoute("/_signed-in/_paying/pay_/again/$payment")(
  {
    // Asks for the name while the screen's own code is still downloading. The screen shows any error.
    loader: ({ context, params }) => {
      import("@/shared/api/generated/payments")
        .then(({ getGetPaymentQueryOptions }) =>
          context.queryClient.query(getGetPaymentQueryOptions(params.payment)),
        )
        .catch(noop)
    },
    component: PayAgain,
  },
)

function PayAgain() {
  const { payment } = Route.useParams()
  const { t } = useTranslation()
  return (
    <NeedsBank title={t("pay.whom.title")} back="/pay">
      <MayPay>
        <PayAgainScreen key={payment} payment={payment} />
      </MayPay>
    </NeedsBank>
  )
}
