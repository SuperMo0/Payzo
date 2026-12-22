import { Button } from "@payzo/ui/button"
import { useTranslation } from "react-i18next"
import { useLocksSoon } from "./lock"
import { NoticeLine } from "./notice-line"

/**
 * Above the tabs, half a minute before the app locks. Any tap keeps it open. The button is for people who
 * hear the screen, and so have something to tap.
 */
export function LockNotice() {
  const { t } = useTranslation()
  const soon = useLocksSoon(({ soon }) => soon)
  if (!soon) return null
  return (
    <NoticeLine>
      <p className="me-auto">{t("lock.soon")}</p>
      <Button variant="secondary" className="px-3 text-sm outline-on-strong">
        {t("lock.stay")}
      </Button>
    </NoticeLine>
  )
}
