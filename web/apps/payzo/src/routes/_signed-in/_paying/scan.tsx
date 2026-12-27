import { createFileRoute } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"
import { NeedsBank } from "@/features/banks/needs-bank"
import { MayPay } from "@/features/payments/may-pay"
import { ScanScreen } from "@/features/payments/scan/scan-screen"

/** It is the first step of a payment, and also one of the places in the bar. */
export const Route = createFileRoute("/_signed-in/_paying/scan")({
  component: Scan,
})

function Scan() {
  const { t } = useTranslation()
  return (
    <NeedsBank title={t("scan.name")}>
      <MayPay>
        <ScanScreen />
      </MayPay>
    </NeedsBank>
  )
}
