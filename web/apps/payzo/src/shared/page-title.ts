import { useDocumentTitle } from "@mantine/hooks"
import { useTranslation } from "react-i18next"

/** Names the page for the browser and the phone's list of open apps: "Pay · Payzo", or "Payzo". */
export function usePageTitle(screen?: string) {
  const { t } = useTranslation()
  useDocumentTitle(screen ? `${screen} · ${t("appName")}` : t("appName"))
}
