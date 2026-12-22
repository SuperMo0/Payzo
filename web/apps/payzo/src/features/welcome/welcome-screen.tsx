import { useTranslation } from "react-i18next"
import { useGetWelcome } from "@/shared/api/generated/payzo"
import { useLastError } from "@/shared/api/use-last-error"
import { ErrorState } from "@/shared/ui/error-state"
import { Welcome } from "./welcome"

export function WelcomeScreen() {
  const { t } = useTranslation()
  const welcome = useGetWelcome()
  const error = useLastError(welcome)

  if (welcome.data) return <Welcome message={welcome.data.message} />

  if (error) {
    return (
      <ErrorState
        error={error}
        retrying={welcome.isFetching}
        onRetry={() => void welcome.refetch()}
      />
    )
  }

  return <p className="text-muted-foreground">{t("loading")}</p>
}
