import { ErrorState } from "@payzo/ui/error-state"
import { Loading, Skeleton } from "@payzo/ui/loading"
import { onlineManager } from "@tanstack/react-query"
import { type ErrorComponentProps, useRouter } from "@tanstack/react-router"
import { useEffect, useEffectEvent, useTransition } from "react"
import { problemOf } from "./api/problem-of"
import { whoIsSignedIn } from "./api/session"
import { isMissingFile } from "./releases/missing-file"
import { ScreenProblem } from "./screen-problem"
import { recordError } from "./telemetry/record-error"
import { TopRow } from "./top-row"

/** While the app finds out who is signed in, before it knows which screen to show. */
export function CheckingSession() {
  return (
    <>
      <TopRow />
      <Loading className="flex grow flex-col gap-3">
        <Skeleton className="grow rounded-panel bg-surface" />
        <Skeleton className="h-14.5 rounded-button" />
      </Loading>
    </>
  )
}

/**
 * Nobody could say who is signed in, or the sign-in's code didn't arrive. It stays on screen until the
 * person tries again, or until the connection is back.
 */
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
  const retryNow = useEffectEvent(retry)
  useEffect(
    () =>
      onlineManager.subscribe((online) => {
        if (online) retryNow()
      }),
    [],
  )

  if (isMissingFile(error)) return <ScreenProblem error={error} />
  return (
    <>
      <TopRow />
      <ErrorState
        heading="h1"
        problem={problemOf(error)}
        retrying={retrying}
        onRetry={retry}
      />
    </>
  )
}
