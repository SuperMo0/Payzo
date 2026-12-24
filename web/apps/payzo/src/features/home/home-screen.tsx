import { iconButtonStyle } from "@payzo/ui/button"
import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { LogoObject } from "@payzo/ui/logo-object"
import { Link } from "@tanstack/react-router"
import { User } from "lucide-react"
import { type ReactNode, useLayoutEffect } from "react"
import { useTranslation } from "react-i18next"
import { useGetLinkedAccounts } from "@/shared/api/generated/linked-accounts"
import { useGetMe } from "@/shared/api/generated/me"
import { useGetWelcome } from "@/shared/api/generated/welcome"
import { problemOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import { contentComes, untilSettled } from "@/shared/movement"
import { usePageTitle } from "@/shared/page-title"
import { TestMoneyNote } from "@/shared/test-money-note"
import { TopRow } from "@/shared/top-row"
import "@/shared/i18n/customer-words"

/** The first thing a customer sees. `children` is what the other features put on it. */
export function HomeScreen({ children }: { children: ReactNode }) {
  usePageTitle()
  const welcome = useGetWelcome()
  const error = useLastError(welcome)
  // All come at once, and are shown at once, so nothing moves under a finger. An error is an answer too.
  const hasAccounts = useGetLinkedAccounts().isFetched
  const me = useGetMe()
  const isReady = !!welcome.data && hasAccounts && me.isFetched
  useLayoutEffect(() => {
    // Right after signing in, the logo is still on its way here.
    if (isReady && untilSettled()) contentComes(document.querySelector("main")!)
  }, [isReady])
  return (
    <>
      <TopRow end={<></>}>
        {/* The bar has the same link, for a keyboard and a screen reader. */}
        <Link to="/me" aria-hidden tabIndex={-1} className={iconButtonStyle()}>
          <User className="size-5.5" />
        </Link>
        {/* The note goes below, so that a full name has the whole line. */}
        <div className="min-w-0 flex-1">
          {isReady ? (
            <Greeting name={me.data?.name} otherwise={welcome.data.message} />
          ) : null}
          <TestMoneyNote className="mt-1 px-2 py-px" />
        </div>
      </TopRow>
      <LogoObject className="h-logo lowest:-mt-2 lowest:h-20" hops />
      {isReady ? (
        children
      ) : error ? (
        <ErrorState
          heading="h1"
          problem={problemOf(error)}
          retrying={welcome.isFetching}
          onRetry={() => void welcome.refetch()}
        />
      ) : (
        <HomeLoading />
      )}
    </>
  )
}

/** By name, as soon as a bank has said it. */
function Greeting({
  name,
  otherwise,
}: {
  name?: string | null
  otherwise: string
}) {
  const { t } = useTranslation()
  return (
    <h1 className="text-lg">{name ? t("home.hello", { name }) : otherwise}</h1>
  )
}

/** As large as the balance and what is below it. */
const HomeLoading = () => (
  <Loading className="flex flex-col items-center">
    <Skeleton className="my-2 h-16 w-60" />
    <Skeleton className="mt-3 mb-5 h-5 w-52" />
    <div className="grid w-full grid-cols-2 gap-2">
      <Skeleton className="h-15.5 rounded-button" />
      <Skeleton className="h-15.5 rounded-button" />
    </div>
    <Skeleton className="mt-4 h-32 w-full rounded-panel bg-surface" />
  </Loading>
)
