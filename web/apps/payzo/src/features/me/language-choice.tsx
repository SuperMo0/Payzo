import { Choice } from "@payzo/ui/choice"
import { useTranslation } from "react-i18next"
import { useLanguage } from "@/shared/use-language"
import "./me-words"

/** Each language in its own words, so whoever took the wrong one finds the way back. */
const LANGUAGES = [
  { value: "ar", label: <span lang="ar">العربية</span> },
  { value: "en", label: <span lang="en">English</span> },
] as const

export function LanguageChoice() {
  const { t } = useTranslation()
  const { shownLanguage, changeLanguage, failed } = useLanguage()
  return (
    <div>
      <Choice
        label={t("me.language")}
        value={shownLanguage}
        options={LANGUAGES}
        onValueChange={changeLanguage}
      />
      {failed ? (
        <p role="alert" className="mt-2 text-sm font-bold text-danger">
          {t("me.languageFailed")}
        </p>
      ) : null}
    </div>
  )
}
