import { Button } from "@payzo/ui/button"
import { Card } from "@payzo/ui/card"
import { EmptyState } from "@payzo/ui/empty-state"
import { ErrorState } from "@payzo/ui/error-state"
import { dayOf, useDates } from "@payzo/ui/lib/dates"
import { List } from "@payzo/ui/list"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { useInfiniteQuery } from "@tanstack/react-query"
import { Link } from "@tanstack/react-router"
import { List as ListIcon } from "lucide-react"
import { useTranslation } from "react-i18next"
import {
  getGetPaymentsQueryKey,
  getPayments,
} from "@/shared/api/generated/payments"
import type { PaymentResponse } from "@/shared/api/generated/model"
import { problemOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import { Screen } from "@/shared/screen"
import { recordError } from "@/shared/telemetry/record-error"
import { isOpen } from "./kind"
import { growsFromHere } from "./list-movement"
import { PaymentRow } from "./payment-row"
import "./payment-words"

const ASK_AGAIN_MS = 5_000

/** Everything that somebody has paid and received, one card for each day. Search and filters come with #42. */
export function ActivityScreen() {
  const { t } = useTranslation()
  const pages = useInfiniteQuery({
    queryKey: [...getGetPaymentsQueryKey(), "pages"],
    queryFn: ({ pageParam, signal }) =>
      getPayments({ before: pageParam }, { signal }),
    initialPageParam: undefined as string | undefined,
    getNextPageParam: ({ older }) => older ?? undefined,
    // Only the first page: what is older has been waiting for longer than anybody looks at a list.
    refetchInterval: ({ state }) =>
      state.data?.pages.length === 1 &&
      state.data.pages[0]!.payments.some(isOpen) &&
      ASK_AGAIN_MS,
  })
  const error = useLastError(pages)
  const payments = pages.data?.pages.flatMap((page) => page.payments)
  return (
    <Screen title={t("tabs.activity")}>
      {error ? (
        <ErrorState
          problem={problemOf(error)}
          retrying={pages.isFetching}
          onRetry={() => void pages.refetch()}
        />
      ) : !payments ? (
        <Loading className="flex grow">
          <Skeleton className="grow rounded-panel bg-surface" />
        </Loading>
      ) : payments.length === 0 ? (
        <EmptyState icon={ListIcon} title={t("activity.title")}>
          {t("activity.text")}
        </EmptyState>
      ) : (
        <div className="flex flex-col gap-5">
          <Days payments={payments} />
          {pages.hasNextPage ? (
            <div>
              {pages.isFetchNextPageError ? (
                <p role="alert" className="mb-3 px-2 font-bold text-danger">
                  {t("payment.failed")}
                </p>
              ) : null}
              <Button
                wide
                variant="secondary"
                busy={pages.isFetchingNextPage}
                onClick={() => void pages.fetchNextPage()}
              >
                {t("activity.older")}
              </Button>
            </div>
          ) : null}
        </div>
      )}
    </Screen>
  )
}

/** The payments as they came, with a heading where another day begins. */
function Days({ payments }: { payments: PaymentResponse[] }) {
  const { day, time } = useDates(recordError)
  const days = Map.groupBy(payments, ({ at }) => dayOf(at))
  return [...days].map(([date, ofThisDay]) => (
    <section key={date}>
      {date ? (
        <h2 className="mb-2 px-4 text-base text-muted">
          {day(ofThisDay[0]!.at)}
        </h2>
      ) : null}
      <Card className="p-2">
        <List>
          {ofThisDay.map((payment) => (
            <PaymentRow
              key={payment.id}
              payment={payment}
              time={time(payment.at)} // the day stands above
              render={
                <Link
                  {...growsFromHere}
                  to="/activity/$payment"
                  params={{ payment: payment.id }}
                />
              }
            />
          ))}
        </List>
      </Card>
    </section>
  ))
}
