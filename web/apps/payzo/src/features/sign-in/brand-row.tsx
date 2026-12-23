import { Button } from "@payzo/ui/button"
import { Wordmark } from "@payzo/ui/logo"
import type { LinkProps } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"
import { TopRow } from "@/shared/top-row"
import { useLanguage } from "@/shared/use-language"

/** Somebody who can't read Arabic finds their language on the first screen. */
export function BrandRow({ back }: { back?: LinkProps["to"] }) {
  const { t } = useTranslation()
  const { shownLanguage, changeLanguage, failed } = useLanguage()
  const other = shownLanguage === "ar" ? "en" : "ar"
  return (
    <>
      <TopRow
        back={back}
        end={
          <Button
            variant="secondary"
            className="bg-surface"
            onClick={() => {
              changeLanguage(other)
            }}
          >
            <span lang={other}>{other === "en" ? "English" : "العربية"}</span>
          </Button>
        }
      >
        <Wordmark className="h-8" />
      </TopRow>
      {failed ? (
        <p role="alert" className="mt-2 text-sm text-danger">
          {t("me.languageFailed")}
        </p>
      ) : null}
    </>
  )
}
