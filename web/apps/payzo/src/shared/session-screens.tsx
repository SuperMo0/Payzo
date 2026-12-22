import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { type ErrorComponentProps, useRouter } from "@tanstack/react-router"
import { useTransition } from "react"
import { problemOf } from "./api/problem-of"
import { whoIsSignedIn } from "./api/session"
import { recordError } from "./telemetry/record-error"

/** While the app finds out who is signed in, before it knows which screen to show. */
export function CheckingSession() {
  return (
    <Loading className="flex flex-col">
      <Skeleton className="h-9 w-32" />
      <Skeleton className="mt-8 h-40 rounded-lg" />
    </Loading>
  )
}

/** Nobody could say who is signed in. It stays on screen until somebody can. */
export function SessionError({ error }: ErrorComponentProps) {
  const router = useRouter()
  const [retrying, startRetry] = useTransition()
  const retry = () => {
    startRetry(async () => {
      try {
        await whoIsSignedIn()
      } catch (error) {
        recordError(error)
        return
      }
      await router.invalidate()
    })
  }
  return (
    <ErrorState
      heading="h1"
      problem={problemOf(error)}
      retrying={retrying}
      onRetry={retry}
    />
  )
}
