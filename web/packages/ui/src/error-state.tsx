import { CloudAlert, WifiOff } from "lucide-react"
import { useLayoutEffect, useRef } from "react"
import { useTranslation } from "react-i18next"
import { Button } from "./button.tsx"
import { Notice, type NoticeProps } from "./notice.tsx"

/** No answer came ("unreachable"), or something went wrong at Payzo ("failed"). */
export type Problem = "unreachable" | "failed"

type ErrorStateProps = Partial<NoticeProps> & {
  problem: Problem
  /** Tries again. Give an `action` instead when something else helps, such as another bank. */
  onRetry?: () => void
  retrying?: boolean
}

/**
 * Says in plain words what went wrong, and offers to try again. The words fit most problems. Give a
 * `title` and a text when you know more about this one.
 */
export function ErrorState({
  problem,
  onRetry,
  retrying = false,
  title,
  children,
  action,
  heading,
}: ErrorStateProps) {
  const { t } = useTranslation("ui")
  const state = useRef<HTMLDivElement>(null)

  // When trying again works, the button goes away. Its keyboard focus moves to the new content, or
  // people who use a keyboard or a screen reader would have to start again from the top.
  useLayoutEffect(() => {
    const element = state.current
    return () => {
      if (element?.contains(document.activeElement))
        document.querySelector("main")?.focus()
    }
  }, [])

  return (
    <div ref={state} role="alert" className="flex grow flex-col">
      <Notice
        icon={problem === "unreachable" ? WifiOff : CloudAlert}
        tone="danger"
        heading={heading}
        title={title ?? t(`error.${problem}.title`)}
        action={
          action ??
          (onRetry ? (
            <Button busy={retrying} onClick={onRetry}>
              {t(retrying ? "error.retrying" : "error.retry")}
            </Button>
          ) : null)
        }
      >
        {children ?? t(`error.${problem}.whatToDo`)}
      </Notice>
    </div>
  )
}
