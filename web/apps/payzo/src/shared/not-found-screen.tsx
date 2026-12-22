import { buttonStyle } from "@payzo/ui/button"
import { EmptyState } from "@payzo/ui/empty-state"
import { Link } from "@tanstack/react-router"
import { SearchX } from "lucide-react"
import { useTranslation } from "react-i18next"
import { usePageTitle } from "./page-title"
import { TopRow } from "./top-row"

/** For an address that leads nowhere, such as an old link. */
export function NotFoundScreen() {
  const { t } = useTranslation()
  usePageTitle(t("notFound.title"))
  return (
    <>
      <TopRow />
      <EmptyState
        heading="h1"
        icon={SearchX}
        title={t("notFound.title")}
        action={
          <Link to="/" className={buttonStyle({ wide: true })}>
            {t("notFound.home")}
          </Link>
        }
      />
    </>
  )
}
