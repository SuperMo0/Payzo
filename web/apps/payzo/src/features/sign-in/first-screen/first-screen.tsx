import { buttonStyle } from "@payzo/ui/button"
import { Link } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"
import { useMoney } from "@/shared/money"
import { usePageTitle } from "@/shared/page-title"
import { BrandRow } from "../brand-row"
import "./first-words"

/** What somebody sees who isn't signed in: what Payzo does, and the way in. The picture is the `Stage` around it. */
export function FirstScreen() {
  const { t } = useTranslation()
  usePageTitle()
  const isTest = useMoney(({ isTest }) => isTest)
  return (
    <>
      <BrandRow />
      <div
        data-first-words
        data-moves-itself
        className="relative order-2 -mx-3 -mb-3 px-6 on-structure"
      >
        {/* The ground of the picture goes on below the words. This one says so to whoever can't see it. */}
        <span
          data-part="under"
          aria-hidden
          className="absolute inset-0 bg-structure"
        />
        <div className="relative">
          <h1 className="text-hero">{t("first.title")}</h1>
          <p className="mt-1 text-muted">{t("first.text")}</p>
          <Link
            to="/sign-in"
            preload="render"
            className={`${buttonStyle({ wide: true })} mt-4`}
          >
            {t("first.start")}
          </Link>
          <Link
            to="/sign-in"
            className={`${buttonStyle({ variant: "ghost" })} w-full`}
          >
            {t("first.hasAccount")}
          </Link>
          {isTest ? (
            <p className="text-center text-sm text-muted">
              {t("first.testMoney")}
            </p>
          ) : null}
        </div>
      </div>
    </>
  )
}
