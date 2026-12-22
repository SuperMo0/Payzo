import { EmptyState } from "@payzo/ui/empty-state"
import { createFileRoute } from "@tanstack/react-router"
import { ScanLine } from "lucide-react"
import { useTranslation } from "react-i18next"
import { Screen } from "@/shared/screen"

export const Route = createFileRoute("/_signed-in/scan")({ component: Scan })

function Scan() {
  const { t } = useTranslation()
  return (
    <Screen title={t("scan.name")}>
      <EmptyState icon={ScanLine} title={t("scan.title")}>
        {t("scan.text")}
      </EmptyState>
    </Screen>
  )
}
