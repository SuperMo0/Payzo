import { EmptyState } from "@payzo/ui/empty-state"
import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { WifiOff } from "lucide-react"
import { useEffect, useEffectEvent } from "react"
import { useTranslation } from "react-i18next"
import { useOffline } from "@/shared/connection/connection"
import "@/shared/i18n/code-words"
import { useLatePart } from "@/shared/late-part"
import { Screen } from "@/shared/screen"

/**
 * Pays somebody by their QR code. The phone keeps this much of it, so that it can say without a connection why it doesn't work. The camera
 * and what reads the codes come after that.
 */
export function ScanScreen() {
  const { t } = useTranslation()
  const isOffline = useOffline()
  const scanner = useLatePart(() => import("./scanner"))
  const fetchScanner = useEffectEvent(scanner.open)
  useEffect(() => {
    if (!isOffline) fetchScanner()
  }, [isOffline])
  return (
    <Screen title={t("scan.name")}>
      {isOffline ? (
        <EmptyState icon={WifiOff} title={t("scan.offline.title")}>
          {t("scan.offline.text")}
        </EmptyState>
      ) : scanner.part ? (
        <scanner.part.Scanner />
      ) : scanner.hasFailed ? (
        <ErrorState problem="unreachable" onRetry={scanner.open} />
      ) : (
        <Loading className="flex grow">
          <Skeleton className="grow rounded-panel bg-surface" />
        </Loading>
      )}
    </Screen>
  )
}
