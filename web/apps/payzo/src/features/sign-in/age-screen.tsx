import { Button, buttonStyle } from "@payzo/ui/button"
import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Link, useNavigate } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"
import { BackLink } from "@/shared/back-link"
import { usePageTitle } from "@/shared/page-title"
import { ADULT } from "./steps"

/** Only somebody new sees this. Their answer goes to the server together with their PIN. */
export function AgeScreen() {
  const { t } = useTranslation()
  const age = inDigits(ADULT, useLook())
  const navigate = useNavigate()
  usePageTitle(t("signIn.age.title", { age }))

  return (
    <>
      <BackLink to="/sign-in" />
      <h1 className="text-xl">{t("signIn.age.title", { age })}</h1>
      <p className="mt-2 text-muted">{t("signIn.age.text", { age })}</p>
      <div className="mt-8 flex flex-col gap-3">
        <Button
          wide
          onClick={() =>
            void navigate({ to: "/sign-in/new-pin", state: { isAdult: true } })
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
      </div>
    </>
  )
}
