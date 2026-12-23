import { buttonStyle, IconButton } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { ErrorState } from "@payzo/ui/error-state"
import { changeLook, useLook } from "@payzo/ui/lib/look"
import { List, ListRow, Tile } from "@payzo/ui/list"
import { Link } from "@tanstack/react-router"
import { Eye, EyeOff, Landmark } from "lucide-react"
import { useState } from "react"
import { useTranslation } from "react-i18next"
import { useGetLinkedAccounts } from "@/shared/api/generated/linked-accounts"
import { useGetMe } from "@/shared/api/generated/me"
import type { LinkedAccountResponse } from "@/shared/api/generated/model"
import { problemOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import { AccountDetail, ArrivesNowhere } from "./account-detail"
import { Balance } from "./balance"
import { takeNews } from "./news"
import "./account-words"

/** On Home: the bank accounts a person has linked, or the way to link the first one. */
export function MyAccounts() {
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
  if (!accounts.data) return null // Home shows nothing before they are here
  return accounts.data.length > 0 ? (
    <Accounts accounts={accounts.data} />
  ) : (
    <LinkFirst />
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

/** The one next step for somebody without a bank. */
function LinkFirst() {
  const { t } = useTranslation()
  return (
    <>
      <News />
      <Card>
        <h2 className="text-lg">{t("home.link.title")}</h2>
        <p className="mt-1 text-muted">{t("home.link.text")}</p>
        <Link to="/link" className={`${buttonStyle({ wide: true })} mt-5`}>
          {t("home.link.button")}
        </Link>
      </Card>
    </>
  )
}

function Accounts({ accounts }: { accounts: LinkedAccountResponse[] }) {
  const { t } = useTranslation()
  const look = useLook()
  const isHidden = look.balance === "hidden"
  const name = useGetMe().data?.name
  return (
    <>
      <News />
      <ArrivesNowhere accounts={accounts} onHome />
      <Card className="p-2">
        <div className="flex items-center justify-between gap-3 ps-3">
          <h2 className="text-lg">{name ?? t("home.accounts.title")}</h2>
          {accounts.some(({ showsBalance }) => showsBalance) ? (
            <IconButton
              icon={isHidden ? EyeOff : Eye}
              label={t(isHidden ? "balance.show" : "balance.hide")}
              className="bg-control"
              onClick={() =>
                void changeLook({ balance: isHidden ? "shown" : "hidden" })
              }
            />
          ) : null}
        </div>
        <List className="mt-2">
          {accounts.map((account) => (
            <ListRow
              key={account.id}
              start={<Tile icon={Landmark} />}
              title={account.bank}
              detail={
                <AccountDetail
                  account={account}
                  isOnly={accounts.length === 1}
                />
              }
              below={<Balance account={account} />}
            />
          ))}
        </List>
        <Link
          to="/link"
          className={`${buttonStyle({ variant: "secondary", wide: true })} mt-4`}
        >
          {t("home.accounts.another")}
        </Link>
      </Card>
    </>
  )
}
