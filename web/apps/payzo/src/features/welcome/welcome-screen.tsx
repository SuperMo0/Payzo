import { useTranslation } from "react-i18next"
import { useGetWelcome } from "@/shared/api/generated/payzo"
import { ErrorState } from "@/shared/ui/error-state"
import { Welcome } from "./welcome"

export function WelcomeScreen() {
  const { t } = useTranslation()
  const welcome = useGetWelcome()

  if (welcome.data) return <Welcome message={welcome.data.message} />

  // Stays up during a retry, so the button and the keyboard focus don't jump away.
  if (welcome.errorUpdateCount > 0) {
    return (
      <ErrorState
        retrying={welcome.isFetching}
        onRetry={() => void welcome.refetch()}
      />
    )
  }

  return (
    <p role="status" className="text-muted-foreground">
      {t("loading")}
    </p>
  )
}
