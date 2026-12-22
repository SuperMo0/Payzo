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
      <div className="mt-3 mb-5 px-2 text-center">
        <h1 className="text-2xl">{message}</h1>
        <p className="mt-1 text-muted">{t("home.whatItDoes")}</p>
      </div>
      {children}
      <Card className="mt-3">
        <h2 className="text-md">{t("home.money.title")}</h2>
        <p className="mt-1 text-sm text-muted">{t("home.money.text")}</p>
      </Card>
    </>
  )
}
