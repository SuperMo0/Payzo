import { Button } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { useDates } from "@payzo/ui/lib/dates"
import { List } from "@payzo/ui/list"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { Link } from "@tanstack/react-router"
import { useLayoutEffect, useRef } from "react"
import { useTranslation } from "react-i18next"
import { useGetLatestPayments } from "@/shared/api/generated/payments"
import { useLastError } from "@/shared/api/use-last-error"
import "@/shared/i18n/customer-words"
import { isOpen } from "./kind"
import { growsFromHere, land } from "./list-movement"
import { PaymentRow } from "./payment-row"
import "./payment-words"

declare module "@tanstack/react-router" {
  interface HistoryState {
    /** From where somebody opened a payment. The way back leads there. */
    from?: "home"
  }
}

/** How often to ask while the bank still has to answer for one of them. */
const ASK_AGAIN_MS = 5_000

/** On Home: the latest payments. The server decides which, and puts those without an answer from the bank on top. */
export function RecentPayments() {
  const { t } = useTranslation()
  const { when } = useDates()
  const latest = useGetLatestPayments(undefined, {
    query: {
      refetchInterval: ({ state }) =>
        state.data?.payments.some(isOpen) && ASK_AGAIN_MS,
    },
  })
  const error = useLastError(latest)
  const payments = latest.data?.payments
  const list = useRef<HTMLUListElement>(null)
  const seen = useRef<string>(undefined)
  const newest = payments?.[0]?.id
  useLayoutEffect(() => {
    if (newest && seen.current && newest !== seen.current)
      land(list.current!.firstElementChild)
    seen.current = newest
  }, [newest])
  if (payments?.length === 0)
    return (
      <Card className="mt-4 lowest:mt-3 lowest:py-4">
        <h2 className="text-md">{t("activity.title")}</h2>
        <p className="mt-1 text-sm text-muted">{t("activity.text")}</p>
      </Card>
    )
  return (
    <Card className="mt-4 px-2 pt-4 pb-2 lowest:mt-3 lowest:pt-3">
      <h2 className="px-3 text-base text-muted lowest:text-sm">
        {t("home.recent")}
      </h2>
      {payments ? (
        <List ref={list}>
          {payments.map((payment) => (
            <PaymentRow
              key={payment.id}
              payment={payment}
              time={when(payment.at)}
              // The server has put those that aren't finished on top.
              standsOut={isOpen(payment)}
              render={
                <Link
                  {...growsFromHere}
                  to="/activity/$payment"
                  params={{ payment: payment.id }}
                  state={{ from: "home" }}
                />
              }
            />
          ))}
        </List>
      ) : error ? (
        // Said quietly: nobody tapped anything, and without a connection the screen says so already.
        <div className="p-3">
          <p role="status">{t("payment.failed")}</p>
          <Button
            variant="secondary"
            className="mt-3"
            busy={latest.isFetching}
            onClick={() => void latest.refetch()}
          >
            {t(latest.isFetching ? "error.retrying" : "error.retry", {
              ns: "ui",
            })}
          </Button>
        </div>
      ) : (
        <Loading>
          <Skeleton className="m-3 h-11" />
          <Skeleton className="m-3 h-11" />
        </Loading>
      )}
    </Card>
  )
}
