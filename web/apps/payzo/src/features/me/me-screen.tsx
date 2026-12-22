import { Choice } from "@payzo/ui/choice"
import { amountText, inDigits } from "@payzo/ui/lib/format"
import { changeLook, type Preferences, useLook } from "@payzo/ui/lib/look"
import { type ReactNode, startTransition, useOptimistic, useState } from "react"
import { useTranslation } from "react-i18next"
import { Screen } from "@/shared/screen"

/** Each language in its own words, so whoever took the wrong one finds the way back. */
const LANGUAGES = [
  { value: "ar", label: <span lang="ar">العربية</span> },
  { value: "en", label: <span lang="en">English</span> },
] as const

/** `children` are what other features add, below the choices. */
export function MeScreen({ children }: { children?: ReactNode }) {
  const { t } = useTranslation()
  const { language, digits, theme } = useLook()
  // The tap shows at once. If the new language's words don't arrive, it goes back to the old one.
  const [shownLanguage, showLanguage] = useOptimistic(language)
  const [languageFailed, setLanguageFailed] = useState(false)

  const changeLanguage = (language: Preferences["language"]) => {
    startTransition(async () => {
      showLanguage(language)
      try {
        await changeLook({ language })
        setLanguageFailed(false)
      } catch {
        setLanguageFailed(true)
      }
    })
  }

  return (
    <Screen title={t("tabs.me")}>
      <div className="mt-8 flex flex-col gap-8">
        <div>
          <Choice
            label={t("me.language")}
            value={shownLanguage}
            options={LANGUAGES}
            onValueChange={changeLanguage}
          />
          {languageFailed ? (
            <p role="alert" className="mt-2 text-sm text-danger">
              {t("me.languageFailed")}
            </p>
          ) : null}
        </div>
        <div>
          <Choice
            label={t("me.digits.label")}
            value={digits}
            options={(["western", "arabic"] as const).map((digits) => ({
              value: digits,
              label: `${t(`me.digits.${digits}`)} ${inDigits("123", { digits })}`,
            }))}
            onValueChange={(digits) => {
              void changeLook({ digits })
            }}
          />
          <p className="mt-2 text-sm text-muted">
            {t("me.digits.example", {
              amount: amountText(125_050, { language, digits }),
            })}
          </p>
        </div>
        <Choice
          label={t("me.theme.label")}
          value={theme}
          options={(["system", "light", "dark"] as const).map((theme) => ({
            value: theme,
            label: t(`me.theme.${theme}`),
          }))}
          onValueChange={(theme) => {
            void changeLook({ theme })
          }}
        />
        <p className="text-sm text-muted">{t("me.remembered")}</p>
        {children}
      </div>
    </Screen>
  )
}
