import { useLayoutEffect, useRef } from "react"
import { useTranslation } from "react-i18next"
import { UnreachableError } from "@/shared/api/request"
import { Button } from "./button"

type ErrorStateProps = {
  error: unknown
  onRetry: () => void
  retrying?: boolean
}

/** Says in plain words what went wrong, and offers to try again. */
export function ErrorState({
  error,
  onRetry,
  retrying = false,
}: ErrorStateProps) {
  const { t } = useTranslation()
  const retryButton = useRef<HTMLButtonElement>(null)
  const problem = error instanceof UnreachableError ? "unreachable" : "failed"

  // When trying again works, the button goes away. Its keyboard focus moves to the new content, or
  // people who use a keyboard or a screen reader would have to start again from the top.
  useLayoutEffect(() => {
    const button = retryButton.current
    return () => {
      if (button === document.activeElement)
        document.querySelector("main")?.focus()
    }
  }, [])

  return (
    <div role="alert" className="flex flex-col items-center gap-3 text-center">
      <h1 className="text-xl font-bold text-balance">
        {t(`error.${problem}.title`)}
      </h1>
      <p className="text-pretty text-muted-foreground">
        {t(`error.${problem}.whatToDo`)}
      </p>
      <Button
        ref={retryButton}
        className="mt-3"
        disabled={retrying}
        focusableWhenDisabled
        onClick={onRetry}
      >
        {t(retrying ? "error.retrying" : "error.retry")}
      </Button>
    </div>
  )
}
