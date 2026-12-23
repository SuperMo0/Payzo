import { Amount } from "@payzo/ui/amount"
import { Button, buttonStyle } from "@payzo/ui/button"
import { useFocusOnContentAfter } from "@payzo/ui/lib/focus"
import { waitText } from "@payzo/ui/lib/format"
import { useLook } from "@payzo/ui/lib/look"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { Link } from "@tanstack/react-router"
import { useRef } from "react"
import { useTranslation } from "react-i18next"
import { useGetBalance } from "@/shared/api/generated/linked-accounts"
import type { LinkedAccountResponse } from "@/shared/api/generated/model"
import { refusalOf } from "@/shared/api/problem-of"
import { ServerError } from "@/shared/api/send"
import { useLastError } from "@/shared/api/use-last-error"
import "./account-words"

/** What is in an account, as far as the bank says it and the person wants to see it. */
export function Balance({ account }: { account: LinkedAccountResponse }) {
  const { t } = useTranslation()
  const isHidden = useLook((look) => look.balance === "hidden")
  if (!account.showsBalance)
    return <p className="text-muted">{t("balance.notShown")}</p>
  if (isHidden)
    return (
      <p className="flex min-h-15 items-center text-2xl">
        <span role="img" aria-label={t("balance.hidden")}>
          ••••••
        </span>
      </p>
    )
  return <LiveBalance id={account.id} />
}

/** After this, a number is from before: the person may have bought something since. */
const COUNTS_FOR = 60_000

/** Asks the bank each time somebody looks, and remembers nothing afterwards. */
function LiveBalance({ id }: { id: string }) {
  const balance = useGetBalance(id, {
    query: {
      staleTime: COUNTS_FOR,
      refetchOnWindowFocus: "always",
      gcTime: 0,
      retry: false, // the server has already asked the bank twice when there is no answer
    },
  })
  // After an error, a number from before would look like the one from now.
  const data = balance.error ? undefined : balance.data
  const error = useLastError({ error: balance.error, data })
  if (error)
    return (
      <NoBalance
        error={error}
        retrying={balance.isFetching}
        onRetry={() => void balance.refetch()}
      />
    )
  if (data && !(balance.isStale && balance.isFetching))
    return (
      <p className="flex min-h-15 items-center">
        <Amount amount={data.amount} large />
      </p>
    )
  return (
    <Loading>
      <Skeleton className="h-15 w-60" />
    </Loading>
  )
}

type NoBalanceProps = {
  error: Error
  retrying: boolean
  onRetry: () => void
}

function NoBalance({ error, retrying, onRetry }: NoBalanceProps) {
  const { t } = useTranslation()
  const look = useLook()
  const text = useRef<HTMLDivElement>(null)
  useFocusOnContentAfter(text) // the button goes away when trying again works
  const why = refusalOf(error)
  const seconds =
    error instanceof ServerError ? error.retryAfterSeconds : undefined
  if (why === "link-ended")
    return (
      <div role="alert">
        <p>{t("balance.ended")}</p>
        {/* Not orange: the links of several accounts can have ended. */}
        <Link
          to="/link"
          className={`${buttonStyle({ variant: "secondary" })} mt-3`}
        >
          {t("balance.linkAgain")}
        </Link>
      </div>
    )
  return (
    <div ref={text} role="alert">
      <p>
        {why === "bank-silent"
          ? t("balance.silent")
          : why === "too-many-balances"
            ? t("balance.tooMany", { wait: waitText(seconds ?? 60, look) })
            : t("balance.failed")}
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
