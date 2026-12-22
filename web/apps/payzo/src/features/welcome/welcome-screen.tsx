import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { Wordmark } from "@payzo/ui/logo"
import type { ReactNode } from "react"
import { useGetLinkedAccounts } from "@/shared/api/generated/linked-accounts"
import { useGetWelcome } from "@/shared/api/generated/welcome"
import { problemOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import { usePageTitle } from "@/shared/page-title"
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
      <Wordmark className="h-8 self-start text-brand" />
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
    <Loading className="flex flex-col pt-8">
      <Skeleton className="h-11 w-64" />
      <Skeleton className="mt-3 h-6 w-full" />
      <Skeleton className="mt-8 h-40 rounded-lg" />
      <Skeleton className="mt-4 h-24 rounded-lg" />
    </Loading>
  )
}
