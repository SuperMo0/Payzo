import { Card } from "@payzo/ui/card"
import { Choice } from "@payzo/ui/choice"
import { amountText, inDigits } from "@payzo/ui/lib/format"
import { changeLook, useLook } from "@payzo/ui/lib/look"
import type { ReactNode } from "react"
import { useTranslation } from "react-i18next"
import { Screen } from "@/shared/screen"
import { LanguageChoice } from "./language-choice"
import { MyPhone } from "./my-phone"
import { Security } from "./security"
import { SignOut } from "./sign-out"
import "./me-words"

/** `children` are what other features add, below the choices. */
export function MeScreen({ children }: { children?: ReactNode }) {
  const { t } = useTranslation()
  const { language, digits, theme } = useLook()
  return (
    <Screen title={t("tabs.me")}>
      <div className="flex flex-col gap-3">
        <MyPhone />
        <Security />
        <Card className="flex flex-col gap-5">
          <LanguageChoice />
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
        </Card>
        <SignOut />
        {children}
      </div>
    </Screen>
  )
}
