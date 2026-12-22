import { CloudAlert, WifiOff } from "lucide-react"
import { useLayoutEffect, useRef } from "react"
import { useTranslation } from "react-i18next"
import { Button } from "./button.tsx"

type ErrorStateProps = {
  /** No answer came ("unreachable"), or something went wrong at Payzo ("failed"). */
  problem: "unreachable" | "failed"
  onRetry: () => void
  retrying?: boolean
}

/** Says in plain words what went wrong, and offers to try again. */
export function ErrorState({
  problem,
  onRetry,
  retrying = false,
}: ErrorStateProps) {
  const { t } = useTranslation("ui")
  const retryButton = useRef<HTMLButtonElement>(null)
  const Icon = problem === "unreachable" ? WifiOff : CloudAlert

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
      <Icon aria-hidden className="mb-1 size-8 text-danger" />
      <h1 className="text-lg">{t(`error.${problem}.title`)}</h1>
      <p className="max-w-xs text-muted">{t(`error.${problem}.whatToDo`)}</p>
      <Button
        ref={retryButton}
        className="mt-3"
        busy={retrying}
        onClick={onRetry}
      >
        {t(retrying ? "error.retrying" : "error.retry")}
      </Button>
    </div>
  )
}
