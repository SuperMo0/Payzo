import { createFileRoute } from "@tanstack/react-router"
import { AmountScreen } from "@/features/payments/amount-screen"
import { MayPay } from "@/features/payments/may-pay"

export const Route = createFileRoute("/_signed-in/_paying/pay_/amount")({
  component: Amount,
})

function Amount() {
  return (
    <MayPay>
      <AmountScreen />
    </MayPay>
  )
}
