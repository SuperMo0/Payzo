import { Badge } from "@payzo/ui/badge"
import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { useTranslation } from "react-i18next"
import type { LinkedAccountResponse } from "@/shared/api/generated/model"
import "./account-words"

/**
 * Below the bank's name in a list: how the account's number ends, and whether money arrives there. With a single account
 * that goes without saying. It has a line of its own, so that it fits on a narrow phone too. The digits are never cut off,
 * because they alone tell two accounts at one bank apart.
 */
export function AccountDetail({
  account: { ending, receives },
  isOnly,
}: {
  account: LinkedAccountResponse
  isOnly: boolean
}) {
  const { t } = useTranslation()
  const look = useLook()
  return (
    <>
      <span className="block whitespace-normal">
        {t("home.accounts.ending", { digits: inDigits(ending, look) })}
      </span>
      {receives && !isOnly ? (
        <span className="block">
          <Badge>{t("accounts.receives")}</Badge>
        </span>
      ) : null}
    </>
  )
}
