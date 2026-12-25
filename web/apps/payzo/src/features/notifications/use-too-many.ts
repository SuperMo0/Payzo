import { waitText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { useTranslation } from "react-i18next"
import { refusalOf } from "@/shared/api/problem-of"
import { ServerError } from "@/shared/api/send"
import "./page-words"

/** The words for somebody who has asked for too many codes by email, and how long they have to wait. Nothing for other errors. */
export function useTooMany() {
  const { t } = useTranslation()
  const look = useLook()
  return (error: unknown) =>
    error instanceof ServerError && refusalOf(error) === "too-many-email-codes"
      ? t("notify.address.tooMany", {
          wait: waitText(error.retryAfterSeconds ?? 60, look),
        })
      : undefined
}
