import { buttonStyle } from "@payzo/ui/button"
import { EmptyState } from "@payzo/ui/empty-state"
import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { Link, useLocation } from "@tanstack/react-router"
import { SearchX } from "lucide-react"
import { useState } from "react"
import { useTranslation } from "react-i18next"
import { problemOf, refusalOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import { TopRow } from "@/shared/top-row"
import { ArrivedPage } from "./arrived-page"
import { usePayment } from "./asking"
import { type Kind, kindOf } from "./kind"
import { OutcomePage } from "./outcome-page"
import "./outcome-words"
import "./payment-words"

/** One payment, opened from a list. It goes on asking while the payment has no ending. */
export function PaymentScreen({ id }: { id: string }) {
  const { t } = useTranslation()
  const { from } = useLocation().state
  const back =
    from === "home" ? "/" : from === "receive" ? "/receive" : "/activity"
  const payment = usePayment(id)
  const error = useLastError(payment)
  const kind = payment.data && kindOf(payment.data)
  const [first, setFirst] = useState<Kind>()
  if (kind && !first) setFirst(kind)
  return (
    <>
      {payment.data && kind ? (
        kind === "received" ? (
          <ArrivedPage
            payment={payment.data}
            back={back}
            isNow={first !== kind}
          />
        ) : (
          <OutcomePage payment={payment.data} kind={kind} back={back} />
        )
      ) : (
        <>
          <TopRow back={back} />
          {refusalOf(error) === "unknown-payment" ? (
            <EmptyState
              heading="h1"
              icon={SearchX}
              title={t("payment.unknown")}
              action={
                <Link to="/activity" className={buttonStyle({ wide: true })}>
                  {t("tabs.activity")}
                </Link>
              }
            />
          ) : error ? (
            <ErrorState
              heading="h1"
              problem={problemOf(error)}
              retrying={payment.isFetching}
              onRetry={() => void payment.refetch()}
            />
          ) : (
            <Loading className="flex grow">
              <Skeleton className="grow rounded-panel bg-surface" />
            </Loading>
          )}
        </>
      )}
      {/* Whoever listens has heard the page when it came. This is for what changes while it is open. */}
      <p role="status" className="sr-only">
        {kind && kind !== first ? t(`outcome.${kind}.title`) : null}
      </p>
    </>
  )
}
