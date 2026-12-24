import { createFileRoute } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"
import { NeedsBank } from "@/features/banks/needs-bank"
import { FindScreen } from "@/features/payments/find-screen"
import { MayPay } from "@/features/payments/may-pay"

export const Route = createFileRoute("/_signed-in/_paying/pay_/phone")({
  component: Find,
})

function Find() {
  const { t } = useTranslation()
  return (
    <NeedsBank title={t("pay.whom.title")} back="/pay">
      <MayPay>
        <FindScreen />
      </MayPay>
    </NeedsBank>
  )
}
