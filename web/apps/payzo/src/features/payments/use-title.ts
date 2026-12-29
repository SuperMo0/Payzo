import { amountText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { useTranslation } from "react-i18next"
import type { Kind } from "./kind"
import type { Page } from "./outcome-page"
import "./outcome-words"

/** What happened to a payment: the largest line of its page, which whoever listens hears when it changes. */
export function useTitle() {
  const { t } = useTranslation()
  const look = useLook()
  return (page: Page | Kind, about?: { amountBack?: number | null }) =>
    t(`outcome.${page}.title`, {
      amount: amountText(about?.amountBack ?? 0, look),
    })
}
