import { Loading, Skeleton } from "@payzo/ui/loading"
import { useTranslation } from "react-i18next"
import { usePageTitle } from "@/shared/page-title"

/**
 * For the moment in which the server asks the bank. It has a file of its own, because every visitor downloads it: the
 * router wants it at once.
 */
export function FinishingLink() {
  const { t } = useTranslation()
  usePageTitle(t("link.finishing"))
  return (
    <>
      <h1 className="text-xl">{t("link.finishing")}</h1>
      <p className="mt-2 text-muted">{t("link.finishingText")}</p>
      <Loading className="mt-8">
        <Skeleton className="h-24 rounded-lg" />
      </Loading>
    </>
  )
}
