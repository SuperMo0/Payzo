import { createFileRoute } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"
import { NeedsBank } from "@/features/banks/needs-bank"
import { MayPay } from "@/features/payments/may-pay"
import { WhomScreen } from "@/features/payments/whom-screen"

export const Route = createFileRoute("/_signed-in/pay")({ component: Pay })

function Pay() {
  const { t } = useTranslation()
  return (
    <NeedsBank title={t("pay.whom.title")}>
      <MayPay>
        <WhomScreen />
      </MayPay>
    </NeedsBank>
  )
}
