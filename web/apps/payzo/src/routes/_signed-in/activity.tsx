import { EmptyState } from "@payzo/ui/empty-state"
import { createFileRoute } from "@tanstack/react-router"
import { ReceiptText } from "lucide-react"
import { useTranslation } from "react-i18next"
import { Screen } from "@/shared/screen"

export const Route = createFileRoute("/_signed-in/activity")({
  component: Activity,
})

function Activity() {
  const { t } = useTranslation()
  return (
    <Screen title={t("tabs.activity")}>
      <EmptyState icon={ReceiptText} title={t("activity.title")}>
        {t("activity.text")}
      </EmptyState>
    </Screen>
  )
}
