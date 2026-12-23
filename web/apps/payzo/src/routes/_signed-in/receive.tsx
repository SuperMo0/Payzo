import { EmptyState } from "@payzo/ui/empty-state"
import { createFileRoute } from "@tanstack/react-router"
import { ArrowDownLeft } from "lucide-react"
import { useTranslation } from "react-i18next"
import { NeedsBank } from "@/features/banks/needs-bank"
import { Screen } from "@/shared/screen"

export const Route = createFileRoute("/_signed-in/receive")({
  component: Receive,
})

function Receive() {
  const { t } = useTranslation()
  return (
    <Screen title={t("home.receive")}>
      <NeedsBank>
        <EmptyState icon={ArrowDownLeft} title={t("receive.title")}>
          {t("receive.text")}
        </EmptyState>
      </NeedsBank>
    </Screen>
  )
}
