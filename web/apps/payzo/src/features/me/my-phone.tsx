import { PhoneNumber } from "@payzo/ui/amount"
import { Card } from "@payzo/ui/card"
import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { useTranslation } from "react-i18next"
import { useGetMe } from "@/shared/api/generated/me"
import { problemOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import "./me-words"

/** The number this phone is signed in with, mostly hidden from whoever looks over a shoulder. */
export function MyPhone() {
  const { t } = useTranslation()
  const me = useGetMe()
  const error = useLastError(me)

  if (error) {
    return (
      <ErrorState
        problem={problemOf(error)}
        retrying={me.isFetching}
        onRetry={() => void me.refetch()}
      />
    )
  }

  return (
    <Card>
      <h2 className="text-base text-muted">{t("me.phone")}</h2>
      {me.data ? (
        <p className="@container mt-1 font-bold">
          <span className="text-phone">
            <PhoneNumber phone={me.data.phone} />
          </span>
        </p>
      ) : (
        <Loading className="mt-1">
          <Skeleton className="h-9 w-60" />
        </Loading>
      )}
    </Card>
  )
}
