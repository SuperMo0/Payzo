import { Button, buttonStyle } from "@payzo/ui/button"
import { EmptyState } from "@payzo/ui/empty-state"
import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Link, useNavigate } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"
import { usePageTitle } from "@/shared/page-title"
import { TopRow } from "@/shared/top-row"
import "@/shared/i18n/step-words"
import { ADULT } from "./steps"

/** Only somebody new sees this. Their answer goes to the server together with their PIN. */
export function AgeScreen() {
  const { t } = useTranslation()
  const age = inDigits(ADULT, useLook())
  const navigate = useNavigate()
  usePageTitle(t("signIn.age.title", { age }))

  return (
    <>
      <TopRow back="/sign-in" />
      <EmptyState
        heading="h1"
        picture={<span className="text-giant font-bold">{age}</span>}
        title={t("signIn.age.title", { age })}
        action={
          <>
            <Button
              wide
              onClick={() =>
                void navigate({
                  to: "/sign-in/new-pin",
                  state: { isAdult: true },
                })
              }
            >
              {t("signIn.age.yes", { age })}
            </Button>
            <Link
              to="/sign-in/too-young"
              className={buttonStyle({ variant: "secondary", wide: true })}
            >
              {t("signIn.age.no")}
            </Link>
          </>
        }
      >
        {t("signIn.age.text", { age })}
      </EmptyState>
    </>
  )
}
