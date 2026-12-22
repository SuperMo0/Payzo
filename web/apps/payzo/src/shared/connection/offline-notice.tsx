import { WifiOff } from "lucide-react"
import { useTranslation } from "react-i18next"
import { useConnection } from "./connection"

/** One line above the tabs, on every screen, while there is no internet. It has nothing to tap. */
export function OfflineNotice() {
  const { t } = useTranslation()
  const offline = useConnection(({ offline }) => offline)
  return (
    // Always in the page, because screen readers only say what appears inside of it.
    <div role="status">
      {offline ? (
        <div className="panel">
          <div className="mx-auto flex max-w-md items-center gap-3 px-6 py-3 text-sm">
            <WifiOff aria-hidden className="size-5 shrink-0" />
            <p className="min-w-0 flex-1">{t("offline")}</p>
          </div>
        </div>
      ) : null}
    </div>
  )
}
