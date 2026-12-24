import { Card } from "@payzo/ui/card"
import { List, ListRow, Tile } from "@payzo/ui/list"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { Link } from "@tanstack/react-router"
import { Landmark, Plus } from "lucide-react"
import { useTranslation } from "react-i18next"
import { useGetLinkedAccounts } from "@/shared/api/generated/linked-accounts"
import type { LinkedAccountResponse } from "@/shared/api/generated/model"
import { useLastError } from "@/shared/api/use-last-error"
import { QuietError } from "@/shared/quiet-error"
import "@/shared/i18n/customer-words"
import { AccountDetail, ArrivesNowhere } from "./account-detail"
import "./account-words"

/** In Me: the bank accounts a person has linked. Each leads to what they can change about it. */
export function AccountsInMe() {
  const { t } = useTranslation()
  const accounts = useGetLinkedAccounts()
  const error = useLastError(accounts)
  return (
    <Card className="p-2">
      <h2 className="px-3 pt-3 text-base text-muted">
        {t("home.accounts.title")}
      </h2>
      {accounts.data ? (
        <Accounts accounts={accounts.data} />
      ) : error ? (
        <QuietError query={accounts}>{t("accounts.failed")}</QuietError>
      ) : (
        <Loading className="p-3">
          <Skeleton className="h-28" />
        </Loading>
      )}
    </Card>
  )
}

function Accounts({ accounts }: { accounts: LinkedAccountResponse[] }) {
  const { t } = useTranslation()
  return (
    <>
      <ArrivesNowhere accounts={accounts} />
      <List>
        {accounts.map((account) => (
          <ListRow
            key={account.id}
            render={<Link to="/me/account/$id" params={{ id: account.id }} />}
            start={<Tile icon={Landmark} />}
            title={account.bank}
            detail={
              <AccountDetail
                account={account}
                isOnly={accounts.length === 1}
                withName
              />
            }
            arrow
          />
        ))}
        <ListRow
          render={<Link to="/link" />}
          start={<Tile icon={Plus} />}
          title={t(
            accounts.length > 0 ? "home.accounts.another" : "home.link.button",
          )}
          arrow
        />
      </List>
    </>
  )
}
