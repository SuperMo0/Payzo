import { Button } from "@payzo/ui/button"
import { useTranslation } from "react-i18next"
import { useLocksSoon } from "./lock"

/**
 * One line above the tabs, half a minute before the app locks. Any tap keeps it open. The button is for
 * people who hear the screen, and so have something to tap.
 */
export function LockNotice() {
  const { t } = useTranslation()
  const soon = useLocksSoon(({ soon }) => soon)
  if (!soon) return null
  return (
    <div className="panel">
      <div className="mx-auto flex max-w-md flex-wrap items-center justify-between gap-x-3 px-6 py-2 text-sm">
        <p>{t("lock.soon")}</p>
        <Button variant="ghost" className="-mx-6">
          {t("lock.stay")}
        </Button>
      </div>
    </div>
  )
}
