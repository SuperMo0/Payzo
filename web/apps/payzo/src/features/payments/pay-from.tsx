import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Tile } from "@payzo/ui/list"
import { ChevronsUpDown, Landmark } from "lucide-react"
import { type ReactNode, useEffect, useEffectEvent } from "react"
import { useTranslation } from "react-i18next"
import type { LinkedAccountResponse } from "@/shared/api/generated/model"
import "@/shared/i18n/customer-words"
import { useLatePart } from "@/shared/late-part"
import "./pay-words"

const loadChooseAccount = () => import("./choose-account")

type PayFromProps = {
  account: LinkedAccountResponse
  accounts: LinkedAccountResponse[]
  /** Another one stood here a moment ago. The two can be at the same bank. */
  isNew?: boolean
  /** What is in it. Nothing if the bank doesn't show that. */
  balance?: ReactNode
  /** Begins with the question which one. */
  mustChoose?: boolean
  onChoose: (account: string) => void
  /** The list of accounts didn't arrive. */
  onFail: () => void
}

/** The account that a payment comes from. Whoever has several can choose another one. */
export function PayFrom({
  account,
  accounts,
  isNew = false,
  balance,
  mustChoose = false,
  onChoose,
  onFail,
}: PayFromProps) {
  const { t } = useTranslation()
  const look = useLook()
  const list = useLatePart(loadChooseAccount, {
    onFail: isNew ? onFail : undefined,
  })
  const hasSeveral = accounts.length > 1
  useEffect(() => {
    // Ready before the tap. If it doesn't arrive, it is asked for again then.
    if (hasSeveral) loadChooseAccount().catch(() => undefined)
  }, [hasSeveral])
  const begin = useEffectEvent(() => {
    if (mustChoose) list.open()
  })
  useEffect(() => {
    begin()
  }, [])

  const about = (
    <>
      <Tile icon={Landmark} />
      <span className="flex min-w-0 flex-1 flex-wrap justify-between gap-x-3">
        <span className="min-w-0">
          <span className="block text-xs text-muted">
            {t("pay.amount.from")}
          </span>
          <span className="block font-bold">{account.bank}</span>
          {hasSeveral || isNew ? (
            <span className="block text-xs text-muted">
              {t("home.accounts.short", {
                digits: inDigits(account.ending, look),
              })}
            </span>
          ) : null}
        </span>
        {balance ? (
          <span>
            <span className="block text-xs text-muted lowest:inline">
              {t("pay.amount.has")}{" "}
            </span>
            <span className="block font-bold lowest:inline">{balance}</span>
          </span>
        ) : null}
      </span>
    </>
  )
  const box =
    "stands-out -mx-3 mt-2 flex min-h-15 lowest:-mx-1 items-center gap-3 self-stretch rounded-field px-3 py-2 text-start text-sm lowest:py-1 leading-tight"
  if (!hasSeveral) return <div className={box}>{about}</div>
  return (
    <>
      <button type="button" className={box} onClick={list.open}>
        <span className="sr-only">{t("pay.amount.change")}</span>
        {about}
        <ChevronsUpDown aria-hidden className="size-5 shrink-0 text-muted" />
      </button>
      {list.part ? (
        <list.part.ChooseAccount
          account={account}
          accounts={accounts}
          onChoose={onChoose}
          onClose={list.close}
        />
      ) : null}
    </>
  )
}
