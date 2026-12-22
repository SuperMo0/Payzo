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
  const problem = error instanceof UnreachableError ? "unreachable" : "failed"
  return (
    <div role="alert" className="flex flex-col items-center gap-3 text-center">
      <h1 className="text-xl font-bold">{t(`error.${problem}.title`)}</h1>
      <p className="text-muted-foreground">{t(`error.${problem}.whatToDo`)}</p>
      <Button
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
