import { createFileRoute } from "@tanstack/react-router"
import { NeedsBank } from "@/features/banks/needs-bank"
import { FindScreen } from "@/features/payments/find-screen"
import { MayPay } from "@/features/payments/may-pay"

export const Route = createFileRoute("/_signed-in/_paying/pay_/phone")({
  component: Find,
})

function Find() {
  return (
    <NeedsBank>
      <MayPay>
        <FindScreen />
      </MayPay>
    </NeedsBank>
  )
}
