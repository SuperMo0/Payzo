import { Badge } from "@payzo/ui/badge"
import { buttonStyle } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Link } from "@tanstack/react-router"
import { useTranslation } from "react-i18next"
import type { LinkedAccountResponse } from "@/shared/api/generated/model"
import "@/shared/i18n/customer-words"
import "./account-words"

/**
 * Below the bank's name in a list: how the account's number ends, and whether money arrives there. With a single account
 * that goes without saying. It has a line of its own, so that it fits on a narrow phone too.
 */
export function AccountDetail({
  account: { ending, name, receives },
  isOnly = false,
  withName = false,
}: {
  account: LinkedAccountResponse
  isOnly?: boolean
  /** The name of whoever has it at the bank. Others see it if money arrives there. */
  withName?: boolean
}) {
  const { t } = useTranslation()
  const look = useLook()
  return (
    <>
      {t("home.accounts.ending", { digits: inDigits(ending, look) })}
      {withName ? <bdi className="block">{name}</bdi> : null}
      {receives && !isOnly ? (
        <span className="mt-1 block">
          <Badge>{t("accounts.receives")}</Badge>
        </span>
      ) : null}
    </>
  )
}

/**
 * Says that nobody can send this person money, and what to do. That is so if the account where it should arrive can't get any,
 * such as one at a bank that Payzo doesn't reach now, or sends no money to.
 */
export function ArrivesNowhere({
  accounts,
  onHome = false,
}: {
  accounts: LinkedAccountResponse[]
  /** There, the way to choose is a link. In Me, the accounts are right below. */
  onHome?: boolean
}) {
  const { t } = useTranslation()
  if (accounts.length === 0 || accounts.some(({ receives }) => receives))
    return null
  const words = (
    <p role="status" className="font-bold">
      {t("accounts.nowhere")}
    </p>
  )
  return onHome ? (
    <Card className="mb-3">
      {words}
      <Link
        to="/me"
        className={`${buttonStyle({ variant: "secondary" })} mt-3`}
      >
        {t("accounts.choose")}
      </Link>
    </Card>
  ) : (
    <div className="px-3 pt-2">{words}</div>
  )
}
