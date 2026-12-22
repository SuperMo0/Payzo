import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { Wordmark } from "@payzo/ui/logo"
import type { ReactNode } from "react"
import { useGetWelcome } from "@/shared/api/generated/welcome"
import { problemOf } from "@/shared/api/problem-of"
import { useLastError } from "@/shared/api/use-last-error"
import { usePageTitle } from "@/shared/page-title"
import { Welcome } from "./welcome"

/** `children` come after the message, once it is there. */
export function WelcomeScreen({ children }: { children?: ReactNode }) {
  usePageTitle()
  return (
    <>
      <Wordmark className="h-8 self-start text-brand" />
      <WelcomeContent>{children}</WelcomeContent>
    </>
  )
}

function WelcomeContent({ children }: { children?: ReactNode }) {
  const welcome = useGetWelcome()
  const error = useLastError(welcome)

  if (welcome.data) {
    return (
      <>
        <Welcome message={welcome.data.message} />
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
