import { buttonStyle } from "@payzo/ui/button"
import { EmptyState } from "@payzo/ui/empty-state"
import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Link } from "@tanstack/react-router"
import { CalendarHeart } from "lucide-react"
import { useTranslation } from "react-i18next"
import { usePageTitle } from "@/shared/page-title"
import { TopRow } from "@/shared/top-row"
import "@/shared/i18n/step-words"
import { ADULT } from "./steps"

export function TooYoungScreen() {
  const { t } = useTranslation()
  const age = inDigits(ADULT, useLook())
  usePageTitle(t("signIn.tooYoung.title", { age }))
  return (
    <>
      <TopRow />
      <EmptyState
        heading="h1"
        icon={CalendarHeart}
        title={t("signIn.tooYoung.title", { age })}
        action={
          <Link to="/sign-in/age" className={buttonStyle({ wide: true })}>
            {t("signIn.tooYoung.back")}
          </Link>
        }
      >
        {t("signIn.tooYoung.text")}
      </EmptyState>
    </>
  )
}
