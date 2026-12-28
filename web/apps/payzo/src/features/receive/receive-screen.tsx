import { buttonStyle } from "@payzo/ui/button"
import { EmptyState } from "@payzo/ui/empty-state"
import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { useQuery } from "@tanstack/react-query"
import { Link } from "@tanstack/react-router"
import { Landmark } from "lucide-react"
import { useEffect, useEffectEvent } from "react"
import { useTranslation } from "react-i18next"
import { getMyQrCode } from "@/shared/api/generated/qr-code"
import { problemOf, refusalOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import { useOffline } from "@/shared/connection/connection"
import "@/shared/i18n/qr-words"
import { useLatePart } from "@/shared/late-part"

/**
 * My own code, for somebody who wants to pay me. The app keeps it only in its memory: whoever uses this phone next would otherwise show the
 * code of somebody else, and get no money. So it is there without a connection for as long as the app stays open.
 */
export function ReceiveScreen() {
  const { t } = useTranslation()
  const code = useQuery({
    queryKey: ["my-qr-code"],
    // Not a mutation, although it is a POST: whether the code was there already makes no difference to anybody.
    queryFn: ({ signal }) => getMyQrCode({ signal }),
    gcTime: Infinity,
  })
  const error = useLastError(code)
  const drawing = useLatePart(() => import("./my-code"))
  const isOffline = useOffline()
  const fetchDrawing = useEffectEvent(() => {
    if (!drawing.part) drawing.open()
  })
  useEffect(() => {
    fetchDrawing() // and again when the connection is back, as TanStack Query does with the code
  }, [isOffline])

  // Also if the app has the code from before: nobody should show one at which nobody can pay.
  if (refusalOf(code.error) === "no-receiving-account")
    return (
      <EmptyState
        icon={Landmark}
        title={t("receive.nowhere")}
        action={
          <Link to="/me" className={buttonStyle({ wide: true })}>
            {t("accounts.choose")}
          </Link>
        }
      >
        {t("accounts.nowhere")}
      </EmptyState>
    )
  if (code.data && drawing.part)
    return <drawing.part.MyCode text={code.data.text} name={code.data.name} />
  if (error || drawing.hasFailed) {
    const problem = error ? problemOf(error) : "unreachable"
    const isUnreachable = problem === "unreachable"
    return (
      <ErrorState
        problem={problem}
        title={isUnreachable ? t("receive.offline.title") : undefined}
        retrying={code.isFetching || drawing.isComing}
        onRetry={() => {
          if (error) void code.refetch()
          if (drawing.hasFailed) drawing.open()
        }}
      >
        {isUnreachable ? t("receive.offline.text") : undefined}
      </ErrorState>
    )
  }
  return (
    <Loading className="flex grow">
      <Skeleton className="grow rounded-panel bg-surface" />
    </Loading>
  )
}
