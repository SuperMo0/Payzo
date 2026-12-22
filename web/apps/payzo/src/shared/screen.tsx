import { type ReactNode, useEffect } from "react"
import { useTranslation } from "react-i18next"

/** A screen with its name at the top. The browser, or the phone's list of open apps, shows it too. */
export function Screen({
  title,
  children,
}: {
  title: string
  children: ReactNode
}) {
  const { t } = useTranslation()
  const pageTitle = `${title} · ${t("appName")}`
  useEffect(() => {
    document.title = pageTitle
  }, [pageTitle])

  return (
    <>
      <h1 className="text-xl">{title}</h1>
      {children}
    </>
  )
}
