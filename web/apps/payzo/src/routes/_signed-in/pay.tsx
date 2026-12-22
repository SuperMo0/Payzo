import { EmptyState } from "@payzo/ui/empty-state"
import { createFileRoute } from "@tanstack/react-router"
import { Send } from "lucide-react"
import { useTranslation } from "react-i18next"
import { Screen } from "@/shared/screen"

export const Route = createFileRoute("/_signed-in/pay")({ component: Pay })

function Pay() {
  const { t } = useTranslation()
  return (
    <Screen title={t("tabs.pay")}>
      <EmptyState icon={Send} title={t("pay.title")}>
        {t("pay.text")}
      </EmptyState>
    </Screen>
  )
}
