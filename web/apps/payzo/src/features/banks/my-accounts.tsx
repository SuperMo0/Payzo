import { buttonStyle } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { ErrorState } from "@payzo/ui/error-state"
import { inDigits } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { List } from "@payzo/ui/list"
import { Link } from "@tanstack/react-router"
import { type ReactNode, useState } from "react"
import { useTranslation } from "react-i18next"
import { useGetLinkedAccounts } from "@/shared/api/generated/linked-accounts"
import type { LinkedAccountResponse } from "@/shared/api/generated/model"
import { problemOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import "@/shared/i18n/customer-words"
import { ArrivesNowhere } from "./account-detail"
import { AccountRow, LargeBalance } from "./balance"
import { takeNews } from "./news"
import "./account-words"

type MyAccountsProps = {
  /** What somebody can do with their money, right below it. */
  actions: ReactNode
  /** What comes after the accounts. */
  children: ReactNode
}

/** On Home, for somebody with a bank: what they have, and everything that needs one. Otherwise the way to link it. */
export function MyAccounts({ actions, children }: MyAccountsProps) {
  // Home has just asked, and shows this only after the answer. So this never asks by itself, not even after an error:
  // whoever looks at it taps the button, or comes back to Home.
  const accounts = useGetLinkedAccounts({
    query: { refetchOnMount: false, retryOnMount: false },
  })
  const error = useLastError(accounts)
  if (error)
    return (
      <ErrorState
        problem={problemOf(error)}
        retrying={accounts.isFetching}
        onRetry={() => void accounts.refetch()}
      />
    )
  const all = accounts.data ?? []
  // The one that others send money to. If there is none, `ArrivesNowhere` says so, and the oldest stands there.
  const main = all.find(({ receives }) => receives) ?? all[0]
  const others = all.filter((account) => account !== main)
  return (
    <>
      <News />
      {main ? (
        <>
          <ArrivesNowhere accounts={all} onHome />
          <LargeBalance account={main} others={others} />
          {actions}
          {others.length > 0 ? <Others accounts={others} main={main} /> : null}
          {children}
        </>
      ) : (
        <LinkFirst />
      )}
    </>
  )
}

const TONES = {
  linked: "bg-success-soft text-success",
  unsure: "bg-warning-soft text-warning",
}

/** How the link ended that the person has just come from. It stands above everything else. */
function News() {
  const { t } = useTranslation()
  const [news] = useState(takeNews)
  return news ? (
    <p
      role="status"
      className={`mb-3 rounded-panel border border-transparent px-5 py-4 font-bold ${TONES[news]}`}
    >
      {t(`home.news.${news}`)}
    </p>
  ) : null
}

/** The one next step for somebody without a bank, and why they can take it. */
function LinkFirst() {
  const { t } = useTranslation()
  return (
    <>
      <div className="mt-3 px-2 text-center">
        <h2 className="text-2xl">{t("home.link.title")}</h2>
        <p className="mt-1 text-muted">{t("home.link.text")}</p>
      </div>
      <Link to="/link" className={`${buttonStyle({ wide: true })} mt-5`}>
        {t("home.link.button")}
      </Link>
      <Card className="mt-3">
        <h2 className="text-md">{t("home.money.title")}</h2>
        <p className="mt-1 text-sm text-muted">{t("home.money.text")}</p>
      </Card>
    </>
  )
}

type OthersProps = {
  accounts: LinkedAccountResponse[]
  /** The large one. */
  main: LinkedAccountResponse
}

/**
 * The accounts besides the large one, each with its balance. Nothing adds them up: each number is from another bank
 * and another moment, and some banks show none.
 */
function Others({ accounts, main }: OthersProps) {
  const { t } = useTranslation()
  const look = useLook()
  // Two people can share a phone number. Then each account says whose it is.
  const hasSeveralNames = accounts.some(({ name }) => name !== main.name)
  return (
    <Card className="mt-4 px-2 pt-4 pb-2 lowest:mt-3 lowest:pt-3">
      <h2 className="px-3 text-base text-muted lowest:text-sm">
        {t("home.accounts.others")}
      </h2>
      <List>
        {accounts.map((account) => (
          <AccountRow
            key={account.id}
            account={account}
            detail={
              <>
                {t("home.accounts.short", {
                  digits: inDigits(account.ending, look),
                })}
                {hasSeveralNames ? (
                  <bdi className="block">{account.name}</bdi>
                ) : null}
              </>
            }
          />
        ))}
      </List>
    </Card>
  )
}
