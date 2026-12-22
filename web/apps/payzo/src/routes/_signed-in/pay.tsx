import { EmptyState } from "@payzo/ui/empty-state"
import { createFileRoute } from "@tanstack/react-router"
import { ArrowRightLeft } from "lucide-react"
import { useTranslation } from "react-i18next"
import { NeedsBank } from "@/features/banks/needs-bank"
import { Screen } from "@/shared/screen"

export const Route = createFileRoute("/_signed-in/pay")({ component: Pay })

function Pay() {
  const { t } = useTranslation()
  return (
    <Screen title={t("tabs.pay")}>
      <NeedsBank>
        <EmptyState icon={ArrowRightLeft} title={t("pay.title")}>
          {t("pay.text")}
        </EmptyState>
      </NeedsBank>
    </Screen>
  )
}
