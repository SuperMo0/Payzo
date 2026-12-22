import { Loading, Skeleton } from "@payzo/ui/loading"
import { useTranslation } from "react-i18next"
import { Question } from "@/shared/screen"

/**
 * For the moment in which the server asks the bank. It has a file of its own, because every visitor downloads it: the
 * router wants it at once.
 */
export function FinishingLink() {
  const { t } = useTranslation()
  return (
    <Question title={t("link.finishing")} text={t("link.finishingText")}>
      <Loading className="flex">
        <Skeleton className="h-40 grow rounded-panel bg-surface" />
      </Loading>
    </Question>
  )
}
