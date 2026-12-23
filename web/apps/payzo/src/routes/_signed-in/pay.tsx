import { createFileRoute } from "@tanstack/react-router"
import { NeedsBank } from "@/features/banks/needs-bank"
import { MayPay } from "@/features/payments/may-pay"
import { WhomScreen } from "@/features/payments/whom-screen"

export const Route = createFileRoute("/_signed-in/pay")({ component: Pay })

function Pay() {
  return (
    <NeedsBank>
      <MayPay>
        <WhomScreen />
      </MayPay>
    </NeedsBank>
  )
}
