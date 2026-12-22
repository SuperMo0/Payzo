import { useTranslation } from "react-i18next"
import { Button } from "./button"

type ErrorStateProps = {
  onRetry: () => void
  retrying?: boolean
}

/** Says that Payzo can't be reached, and what to do about it. */
export function ErrorState({ onRetry, retrying = false }: ErrorStateProps) {
  const { t } = useTranslation()
  return (
    <div role="alert" className="flex flex-col items-center gap-3 text-center">
      <h1 className="text-xl font-bold">{t("unreachable.title")}</h1>
      <p className="text-muted-foreground">{t("unreachable.whatToDo")}</p>
      <Button
        className="mt-3"
        disabled={retrying}
        focusableWhenDisabled
        onClick={onRetry}
      >
        {t(retrying ? "unreachable.retrying" : "unreachable.retry")}
      </Button>
    </div>
  )
}
