import { Card } from "@payzo/ui/card"
import type { ReactNode } from "react"
import { useTranslation } from "react-i18next"

/** The first thing a person reads. */
export function Welcome({
  message,
  children,
}: {
  message: string
  /** The person's bank accounts. */
  children: ReactNode
}) {
  const { t } = useTranslation()
  return (
    <>
      <h1 className="mt-8 text-2xl">{message}</h1>
      <p className="mt-2 text-muted">{t("home.whatItDoes")}</p>
      <div className="mt-8">{children}</div>
      <Card className="mt-4">
        <h2 className="text-base">{t("home.money.title")}</h2>
        <p className="mt-1 text-sm text-muted">{t("home.money.text")}</p>
      </Card>
    </>
  )
}
