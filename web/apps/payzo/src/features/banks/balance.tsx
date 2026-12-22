import { Amount } from "@payzo/ui/amount"
import { Button, buttonStyle } from "@payzo/ui/button"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { useLook } from "@payzo/ui/lib/look"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { Link } from "@tanstack/react-router"
import { useRef } from "react"
import { useTranslation } from "react-i18next"
import { useGetBalance } from "@/shared/api/generated/linked-accounts"
import type { LinkedAccountResponse } from "@/shared/api/generated/model"
import { refusalOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import "./account-words"

/** What is in an account, as far as the bank says it and the person wants to see it. */
export function Balance({ account }: { account: LinkedAccountResponse }) {
  const { t } = useTranslation()
  const isHidden = useLook((look) => look.balance === "hidden")
  if (!account.showsBalance)
    return <p className="text-sm text-muted">{t("balance.notShown")}</p>
  useGetBalance(account.id, { query: { gcTime: 0, retry: false } })
  if (isHidden)
    return (
      <p className="text-figure">
        <span role="img" aria-label={t("balance.hidden")}>
          ••••••
        </span>
      </p>
    )
  return <LiveBalance id={account.id} />
}

/** Asks the bank each time it is on screen, and remembers nothing afterwards. */
function LiveBalance({ id }: { id: string }) {
  const balance = useGetBalance(id, {
    // The server has already asked the bank twice when there is no answer.
    query: { staleTime: 0, gcTime: 0, retry: false },
  })
  // After an error, a number from before would look like the one from now.
  const data = balance.data
  const error = useLastError({ error: balance.error, data })
  if (error)
    return (
      <NoBalance
        why={refusalOf(error)}
        retrying={balance.isFetching}
        onRetry={() => void balance.refetch()}
      />
    )
  if (data)
    return (
      <p>
        <Amount amount={data.amount} large />
      </p>
    )
  return (
    <Loading>
      <Skeleton className="h-13 w-48" />
    </Loading>
  )
}

type NoBalanceProps = {
  /** The server's name for the reason, if it has one. */
  why: string | undefined
  retrying: boolean
  onRetry: () => void
}

function NoBalance({ why, retrying, onRetry }: NoBalanceProps) {
  const { t } = useTranslation()
  const text = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(text) // the button goes away when trying again works
  if (why === "link-ended")
    return (
      <div role="alert">
        <p>{t("balance.ended")}</p>
        <Link to="/link" className={`${buttonStyle()} mt-3`}>
          {t("balance.linkAgain")}
        </Link>
      </div>
    )
  return (
    <div ref={text} role="alert">
      <p>
        {t(
          why === "bank-silent"
            ? "balance.silent"
            : why === "too-many-balances"
              ? "balance.tooMany"
              : "balance.failed",
        )}
      </p>
      <Button
        variant="secondary"
        className="mt-3"
        busy={retrying}
        onClick={onRetry}
      >
        {t(retrying ? "error.retrying" : "error.retry", { ns: "ui" })}
      </Button>
    </div>
  )
}
