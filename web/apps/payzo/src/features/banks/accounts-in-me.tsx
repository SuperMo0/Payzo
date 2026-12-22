import { Badge } from "@payzo/ui/badge"
import { Button } from "@payzo/ui/button"
import { Avatar, List, ListRow } from "@payzo/ui/list"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { Link } from "@tanstack/react-router"
import { Landmark, Plus } from "lucide-react"
import { useTranslation } from "react-i18next"
import { useGetLinkedAccounts } from "@/shared/api/generated/linked-accounts"
import type { LinkedAccountResponse } from "@/shared/api/generated/model"
import { useLastError } from "@/shared/api/use-last-error"
import { AccountDetail } from "./account-detail"
import "./account-words"

/** In Me: the bank accounts a person has linked. Each leads to what they can change about it. */
export function AccountsInMe() {
  const { t } = useTranslation()
  const accounts = useGetLinkedAccounts()
  const error = useLastError(accounts)
  return (
    <div>
      <h2 className="text-sm">{t("home.accounts.title")}</h2>
      {accounts.data ? (
        <Accounts accounts={accounts.data} />
      ) : error ? (
        // Said quietly: nobody tapped anything, and without a connection the screen has an alert already.
        <div className="mt-2">
          <p role="status">{t("accounts.failed")}</p>
          <Button
            variant="secondary"
            className="mt-3"
            busy={accounts.isFetching}
            onClick={() => void accounts.refetch()}
          >
            {t(accounts.isFetching ? "error.retrying" : "error.retry", {
              ns: "ui",
            })}
          </Button>
        </div>
      ) : (
        <Loading className="mt-1">
          <Skeleton className="h-32 rounded-md" />
        </Loading>
      )}
    </div>
  )
}

function Accounts({ accounts }: { accounts: LinkedAccountResponse[] }) {
  const { t } = useTranslation()
  return (
    <List className="mt-1">
      {accounts.map((account) => (
        <ListRow
          key={account.id}
          render={<Link to="/me/account/$id" params={{ id: account.id }} />}
          start={<Avatar icon={Landmark} />}
          title={account.bank}
          detail={
            <AccountDetail account={account} isOnly={accounts.length === 1} />
          }
          end={
            account.receives && accounts.length > 1 ? (
              <Badge>{t("accounts.receives")}</Badge>
            ) : undefined
          }
          arrow
        />
      ))}
      <ListRow
        render={<Link to="/link" />}
        start={<Avatar icon={Plus} />}
        title={t(
          accounts.length > 0 ? "home.accounts.another" : "home.link.button",
        )}
        arrow
      />
    </List>
  )
}
