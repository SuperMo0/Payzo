import { WifiOff } from "lucide-react"
import { useTranslation } from "react-i18next"
import { NoticeLine } from "@/shared/notice-line"
import { useOffline } from "./connection"

/** Above the tabs, on every screen, while there is no internet. It has nothing to tap. */
export function OfflineNotice() {
  const { t } = useTranslation()
  const offline = useOffline()
  if (!offline) return null
  return (
    <NoticeLine>
      <WifiOff aria-hidden className="size-5.5 shrink-0" />
      <p className="min-w-0 flex-1">{t("offline")}</p>
    </NoticeLine>
  )
}
