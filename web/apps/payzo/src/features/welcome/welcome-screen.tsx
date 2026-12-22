import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { Wordmark } from "@payzo/ui/logo"
import { LogoObject } from "@payzo/ui/logo-object"
import type { ReactNode } from "react"
import { useGetLinkedAccounts } from "@/shared/api/generated/linked-accounts"
import { useGetWelcome } from "@/shared/api/generated/welcome"
import { problemOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import { usePageTitle } from "@/shared/page-title"
import { TopRow } from "@/shared/top-row"
import { Welcome } from "./welcome"

type WelcomeProps = {
  /** The person's bank accounts. */
  accounts: ReactNode
  /** What comes last, once the message is there. */
  children?: ReactNode
}

export function WelcomeScreen(props: WelcomeProps) {
  usePageTitle()
  return (
    <>
      <TopRow>
        <Wordmark className="h-8" />
      </TopRow>
      <LogoObject className="h-logo" />
      <WelcomeContent {...props} />
    </>
  )
}

function WelcomeContent({ accounts, children }: WelcomeProps) {
  const welcome = useGetWelcome()
  const error = useLastError(welcome)
  // Both come at once, and are shown at once, so nothing moves under a finger. An error is an answer too, and it stays
  // there while somebody tries again.
  const { isFetched } = useGetLinkedAccounts()

  if (welcome.data && isFetched) {
    return (
      <>
        <Welcome message={welcome.data.message}>{accounts}</Welcome>
        {children}
      </>
    )
  }

  if (error) {
    return (
      <ErrorState
        heading="h1"
        problem={problemOf(error)}
        retrying={welcome.isFetching}
        onRetry={() => void welcome.refetch()}
      />
    )
  }

  return (
    <Loading className="flex flex-col items-center">
      <Skeleton className="mt-4 h-9 w-64" />
      <Skeleton className="mt-3 mb-5 h-6 w-80" />
      <Skeleton className="h-52 w-full rounded-panel bg-surface" />
      <Skeleton className="mt-3 h-32 w-full rounded-panel bg-surface" />
    </Loading>
  )
}
