import { Button, buttonStyle } from "@payzo/ui/button"
import { ErrorState } from "@payzo/ui/error-state"
import { Link } from "@tanstack/react-router"
import { useState } from "react"
import { useTranslation } from "react-i18next"
import { askForConnection } from "@/shared/connection/connection"
import { usePageTitle } from "@/shared/page-title"
import { TopRow } from "@/shared/top-row"
import "./pay-words"

/**
 * Takes the place of `ApproveScreen` when that breaks, or when its code doesn't arrive. Somebody may have paid already, so it never
 * says "try again". Opening the page again is safe: from its address, it finds out what became of the payment.
 */
export function ApproveProblem() {
  const { t } = useTranslation()
  usePageTitle(t("pay.approve.title"))
  const [loading, setLoading] = useState(false)
  const loadAgain = async () => {
    setLoading(true)
    // Without a connection, that could leave the person with no app at all.
    if (await askForConnection()) window.location.reload()
    else setLoading(false)
  }
  return (
    <>
      <TopRow />
      <ErrorState
        heading="h1"
        problem="failed"
        title={t("pay.approve.unknown")}
        action={
          <>
            <Link to="/activity" className={buttonStyle({ wide: true })}>
              {t("tabs.activity")}
            </Link>
            <Button
              wide
              variant="secondary"
              busy={loading}
              onClick={() => void loadAgain()}
            >
              {t("missingFile.loadAgain")}
            </Button>
          </>
        }
      >
        {t("pay.approve.broken")}
      </ErrorState>
    </>
  )
}
